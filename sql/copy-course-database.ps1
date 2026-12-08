[CmdletBinding()]
param(
    [string] $PostgresBin = 'C:\Program Files\PostgreSQL\18\bin',
    [string] $Role = 'postgres',
    [switch] $RunDiagnostics
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$sourceDatabase = 'schedule_bureau_lr4'
$targetDatabase = 'schedule_bureau_course_dev'
$projectPath = Split-Path -Parent $PSScriptRoot
$utf8 = [Text.UTF8Encoding]::new($false)
$connection = @('--host=127.0.0.1', '--port=5432', "--username=$Role", '--no-password')

function Quote-ProcessArgument([string] $Value) {
    $escaped = [regex]::Replace($Value, '(\\*)"', '$1$1\"')
    $escaped = [regex]::Replace($escaped, '(\\+)$', '$1$1')
    return '"' + $escaped + '"'
}

function Invoke-PgClient {
    param([string] $Tool, [string[]] $Arguments, [switch] $WriteConnection)

    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = Join-Path $PostgresBin "$Tool.exe"
    $start.Arguments = ($Arguments | ForEach-Object { Quote-ProcessArgument $_ }) -join ' '
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.StandardOutputEncoding = $utf8
    $start.StandardErrorEncoding = $utf8
    foreach ($key in 'PGSERVICE','PGHOSTADDR','PGDATABASE') {
        $start.EnvironmentVariables.Remove($key)
    }
    $start.EnvironmentVariables['PGCONNECT_TIMEOUT'] = '5'
    $start.EnvironmentVariables['PGCLIENTENCODING'] = 'UTF8'
    $start.EnvironmentVariables['PGOPTIONS'] = '-c default_transaction_read_only=on'
    if ($WriteConnection) {
        $start.EnvironmentVariables['PGOPTIONS'] = '-c default_transaction_read_only=off'
    }

    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $start
    $passwordPointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secret)
    try {
        $start.EnvironmentVariables['PGPASSWORD'] =
            [Runtime.InteropServices.Marshal]::PtrToStringBSTR($passwordPointer)
        $null = $process.Start()
    } finally {
        $start.EnvironmentVariables.Remove('PGPASSWORD')
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($passwordPointer)
    }
    try {
        $output = $process.StandardOutput.ReadToEndAsync()
        $errors = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        $stderr = $errors.GetAwaiter().GetResult()
        if ($process.ExitCode -ne 0) {
            throw "$Tool exited with code $($process.ExitCode). $stderr"
        }
        if ($stderr.Trim()) { Write-Warning $stderr.Trim() }
        return $output.GetAwaiter().GetResult()
    } finally {
        $process.Dispose()
    }
}

function Invoke-DatabaseScript([string] $Database, [string] $ScriptName, [switch] $WriteConnection) {
    if ($WriteConnection -and $Database -notin @('postgres', $targetDatabase)) {
        throw "Writable connection refused for $Database."
    }
    $arguments = $connection + @('-X','-qAt','--set=ON_ERROR_STOP=1',"--dbname=$Database",
        '--file', (Join-Path $PSScriptRoot $ScriptName))
    Invoke-PgClient -Tool psql -Arguments $arguments -WriteConnection:$WriteConnection
}

function Get-DatabaseSnapshot([string] $Database) {
    Invoke-DatabaseScript $Database 'validate-course-snapshot.sql'
}

function Get-SchemaDump([string] $Database) {
    Invoke-PgClient -Tool pg_dump -Arguments ($connection + @("--dbname=$Database",
        '--schema-only','--format=plain','--restrict-key=ScheduleBureauSchemaValidation'))
}

function Write-Evidence([string] $Name, [string] $Contents) {
    [IO.File]::WriteAllText((Join-Path $runFolder $Name), $Contents, $utf8)
}

foreach ($name in 'psql','pg_dump','pg_restore') {
    if (-not (Test-Path -LiteralPath (Join-Path $PostgresBin "$name.exe") -PathType Leaf)) {
        throw "PostgreSQL utility not found: $name.exe."
    }
}
if ($RunDiagnostics -and -not (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'diagnose-course-database.sql'))) {
    throw 'Diagnostic SQL was not found.'
}

$secret = Read-Host "Password for local PostgreSQL role $Role" -AsSecureString
try {
    $preflight = "BEGIN READ ONLY; SELECT EXISTS(SELECT FROM pg_catalog.pg_database WHERE datname='schedule_bureau_course_dev'), EXISTS(SELECT FROM pg_catalog.pg_database WHERE datname='schedule_bureau_lr4'), EXISTS(SELECT FROM pg_catalog.pg_roles WHERE rolname=current_user AND rolsuper); ROLLBACK;"
    $status = (Invoke-PgClient -Tool psql -Arguments ($connection + @('-X','-qAt','--set=ON_ERROR_STOP=1',
        '--dbname=postgres','--command',$preflight))).Trim() -split '\|'
    if ($status.Count -ne 3) { throw 'Unexpected database preflight response.' }
    if ($status[0] -eq 't') {
        Write-Host "Target $targetDatabase already exists. Stopped without changes or backup."
        return
    }
    if ($status[1] -ne 't') { throw "Source database $sourceDatabase does not exist." }
    if ($status[2] -ne 't') { throw 'Use an existing PostgreSQL superuser to preserve owners and grants.' }

    $backups = Join-Path $projectPath 'backups'
    $ignore = Join-Path $projectPath '.gitignore'
    if ('/backups/' -notin (Get-Content -LiteralPath $ignore)) { throw 'Local backups are not excluded by .gitignore.' }
    $backupFolder = New-Item -ItemType Directory -Path $backups -Force
    if ($backupFolder.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Backups must stay inside the project.' }
    $runName = 'course-copy-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0,8)
    $runFolder = (New-Item -ItemType Directory -Path (Join-Path $backups $runName)).FullName
    $archive = Join-Path $runFolder "$sourceDatabase.dump"
    Write-Host "Evidence folder: $runFolder"

    Write-Host 'Reading source database (read-only)...'
    $sourceSnapshot = Get-DatabaseSnapshot $sourceDatabase
    $sourceSchema = Get-SchemaDump $sourceDatabase
    $records = @($sourceSnapshot.Trim() -split '\r?\n' | ForEach-Object { ConvertFrom-Json -InputObject $_ })
    $tables = @($records | Where-Object kind -eq 'table')
    $rowCount = ($tables | Measure-Object -Property rows -Sum).Sum
    Write-Evidence 'source-snapshot.jsonl' $sourceSnapshot
    Write-Evidence 'source-schema.sql' $sourceSchema
    if ($tables.Count -ne 18 -or $rowCount -ne 636) {
        throw "Source differs from the approved audit ($($tables.Count) tables, $rowCount rows). No database was created."
    }

    Write-Host 'Creating and checking the custom archive...'
    $null = Invoke-PgClient -Tool pg_dump -Arguments ($connection + @("--dbname=$sourceDatabase",
        '--format=custom','--file',$archive))
    $toc = Invoke-PgClient -Tool pg_restore -Arguments @('--list',$archive)
    if ($toc -notmatch 'Format: CUSTOM' -or $toc -notmatch 'TABLE DATA') { throw 'Invalid custom archive inventory.' }
    Write-Evidence 'archive-toc.txt' $toc
    $archiveHash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash
    Write-Evidence 'archive-sha256.txt' ($archiveHash + [Environment]::NewLine)

    Write-Host 'Creating the development database...'
    $null = Invoke-DatabaseScript 'postgres' 'create-course-development.sql' -WriteConnection
    Write-Host 'Restoring owners, data and object grants into the development database...'
    $null = Invoke-PgClient -Tool pg_restore -Arguments ($connection + @("--dbname=$targetDatabase",
        '--exit-on-error','--single-transaction',$archive)) -WriteConnection

    Write-Host 'Comparing the databases...'
    $targetSnapshot = Get-DatabaseSnapshot $targetDatabase
    $targetSchema = Get-SchemaDump $targetDatabase
    Write-Evidence 'target-snapshot.jsonl' $targetSnapshot
    Write-Evidence 'target-schema.sql' $targetSchema
    $sourceAfter = Get-DatabaseSnapshot $sourceDatabase
    $sourceSchemaAfter = Get-SchemaDump $sourceDatabase
    Write-Evidence 'source-snapshot-after.jsonl' $sourceAfter
    $proof = [ordered]@{
        source = $sourceDatabase; target = $targetDatabase; tables = $tables.Count; rows = $rowCount
        archive_sha256 = $archiveHash; archive_bytes = (Get-Item -LiteralPath $archive).Length
        schema_equal = $sourceSchema -ceq $targetSchema
        data_and_database_grants_equal = $sourceSnapshot -ceq $targetSnapshot
        source_stable = $sourceSnapshot -ceq $sourceAfter -and $sourceSchema -ceq $sourceSchemaAfter
    }
    Write-Evidence 'validation.json' ($proof | ConvertTo-Json)
    if (-not ($proof.schema_equal -and $proof.data_and_database_grants_equal -and $proof.source_stable)) {
        throw 'Validation found a difference. Inspection evidence is saved. The target was preserved.'
    }
    Write-Host "Copy verified: $($tables.Count) tables, $rowCount rows."

    if ($RunDiagnostics) {
        Write-Host 'Running rollback-only diagnostics on the development database...'
        $diagnostics = Invoke-DatabaseScript $targetDatabase 'diagnose-course-database.sql' -WriteConnection
        Write-Evidence 'diagnostics.jsonl' $diagnostics
        $postTestSnapshot = Get-DatabaseSnapshot $targetDatabase
        $postTestSchema = Get-SchemaDump $targetDatabase
        $proof.rollback_verified = $targetSnapshot -ceq $postTestSnapshot -and $targetSchema -ceq $postTestSchema
        Write-Evidence 'validation.json' ($proof | ConvertTo-Json)
        if (-not $proof.rollback_verified) { throw 'Post-test comparison found a difference in the copy.' }
        Write-Host 'Diagnostic transaction rollback verified.'
    }
} finally {
    if ($null -ne $secret) { $secret.Dispose() }
}
