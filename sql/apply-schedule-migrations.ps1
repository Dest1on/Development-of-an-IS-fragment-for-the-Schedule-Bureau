[CmdletBinding()]
param([string] $PostgresBin = 'C:\Program Files\PostgreSQL\18\bin')

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$database = 'schedule_bureau_course_dev'
$project = Split-Path -Parent $PSScriptRoot
$sqlTests = Join-Path $project 'tests\sql'
$logRoot = Join-Path $project 'backups'
$psql = Join-Path $PostgresBin 'psql.exe'
$client = @('-h','127.0.0.1','-p','5432','-U','postgres','-w','-d',$database)
$psqlOptions = @('-X','-qAt','-v','ON_ERROR_STOP=1') + $client
$utf8 = [Text.UTF8Encoding]::new($false)
$previous = @{}
foreach ($name in 'PGPASSWORD','PGCONNECT_TIMEOUT','PGOPTIONS','PGCLIENTENCODING','PGSERVICE','PGHOSTADDR','PGAPPNAME') {
    $previous[$name] = [Environment]::GetEnvironmentVariable($name,'Process')
}

function Invoke-Query([string] $Query) {
    $value = & $psql @psqlOptions -c $Query
    if ($LASTEXITCODE -ne 0) { throw "PostgreSQL query failed with exit code $LASTEXITCODE." }
    return ($value -join [Environment]::NewLine).Trim()
}

function Invoke-SqlFiles([string[]] $Files) {
    $scriptArgs = @()
    foreach ($file in $Files) { $scriptArgs += @('-f',$file) }
    & $psql @psqlOptions -1 @scriptArgs
    if ($LASTEXITCODE -ne 0) { throw "SQL script failed with exit code $LASTEXITCODE." }
}

function Save-Result {
    [IO.File]::WriteAllText((Join-Path $run 'validation.json'),($status | ConvertTo-Json -Depth 5),$utf8)
}

function Start-TestPsql([string] $Name, [string] $File, [string[]] $Variables, [string] $Log) {
    $env:PGAPPNAME = $Name
    try {
        $arguments = $psqlOptions + $Variables + @('-f',('"' + (Join-Path $sqlTests $File) + '"'))
        $outFile = Join-Path $run ($Log+'.out')
        $errFile = Join-Path $run ($Log+'.err')
        $process = Start-Process -FilePath $psql -ArgumentList $arguments -WindowStyle Hidden -PassThru -RedirectStandardOutput $outFile -RedirectStandardError $errFile
        $null = $process.Handle
        return $process
    } finally {
        Remove-Item Env:PGAPPNAME -ErrorAction SilentlyContinue
    }
}

function Wait-ForQuery([string] $Query, [string] $Failure) {
    $deadline = [DateTime]::UtcNow.AddSeconds(6)
    do {
        if ((Invoke-Query $Query) -eq 't') { return }
        Start-Sleep -Milliseconds 180
    } while ([DateTime]::UtcNow -lt $deadline)
    throw $Failure
}

$secret = Read-Host 'Password for local PostgreSQL role postgres' -AsSecureString
try {
    $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secret)
    try { $env:PGPASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer) }
    $env:PGCONNECT_TIMEOUT = '5'
    $env:PGCLIENTENCODING = 'UTF8'
    $env:PGOPTIONS = '-c default_transaction_read_only=on -c statement_timeout=60000 -c lock_timeout=12000'
    Remove-Item Env:PGSERVICE,Env:PGHOSTADDR,Env:PGAPPNAME -ErrorAction SilentlyContinue

    if ((Invoke-Query "SELECT current_database()='$database' AND (SELECT rolsuper FROM pg_catalog.pg_roles WHERE rolname=current_user);") -ne 't') {
        throw 'Migration requires the development database and its existing local administrator.'
    }
    if ('/backups/' -notin (Get-Content -LiteralPath (Join-Path $project '.gitignore'))) { throw 'Backup directory is not ignored.' }
    if ((Get-Item -LiteralPath $logRoot).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw 'Backup directory must stay inside the project.'
    }
    $run = (New-Item -ItemType Directory -Path (Join-Path $logRoot ('schedule-migration-'+(Get-Date -Format 'yyyyMMdd-HHmmss')+'-'+[guid]::NewGuid().ToString('N').Substring(0,6)))).FullName
    Write-Host "Evidence directory: $run"
    $archive = Join-Path $run 'schedule_bureau_course_dev.before.dump'
    & (Join-Path $PostgresBin 'pg_dump.exe') @client -Fc -f $archive
    if ($LASTEXITCODE -ne 0) { throw 'Development backup failed.' }
    $toc = (& (Join-Path $PostgresBin 'pg_restore.exe') --list $archive) -join [Environment]::NewLine
    if ($LASTEXITCODE -ne 0 -or $toc -notmatch 'Format: CUSTOM' -or $toc -notmatch 'dbname: schedule_bureau_course_dev') {
        throw 'Could not verify the development backup archive.'
    }
    $status = [ordered]@{ database=$database; backup_sha256=(Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash;
        backup_bytes=(Get-Item -LiteralPath $archive).Length; versions=''; regression=$false; concurrent=@(); cleaned=$false }
    Save-Result

    $schemaExists = Invoke-Query "SELECT to_regclass('app.schema_migrations') IS NOT NULL;"
    $env:PGOPTIONS = '-c default_transaction_read_only=off -c statement_timeout=60000 -c lock_timeout=12000'
    $regression = Join-Path $sqlTests 'schedule-regression.sql'
    if ($schemaExists -eq 'f') {
        Invoke-SqlFiles @((Join-Path $PSScriptRoot 'migrations\001_schedule_prerequisites.sql'),
            (Join-Path $PSScriptRoot 'migrations\002_schedule_operations.sql'),$regression)
    } elseif ((Invoke-Query "SELECT string_agg(version::text,',' ORDER BY version) FROM app.schema_migrations;") -in '1,2','1,2,3,4') {
        Invoke-SqlFiles @($regression)
    } else { throw 'Unexpected migration history. Nothing was applied.' }
    $status['versions'] = Invoke-Query "SELECT string_agg(version::text,',' ORDER BY version) FROM app.schema_migrations;"
    $status['regression'] = $true
    Save-Result

    Invoke-SqlFiles @((Join-Path $sqlTests 'schedule-fixtures.sql'))
    try {
        $scenarios = @(
            @{ kind='room'; day='2099-09-14'; room=-8901; group=-8902; teacher=-8902 },
            @{ kind='group'; day='2099-09-15'; room=-8902; group=-8901; teacher=-8902 },
            @{ kind='teacher'; day='2099-09-16'; room=-8902; group=-8902; teacher=-8901 }
        )
        foreach ($case in $scenarios) {
            $writerName = 'sb_writer_' + $case.kind
            $contenderName = 'sb_contender_' + $case.kind
            $writer = $null
            $contender = $null
            try {
                $writer = Start-TestPsql $writerName 'schedule-concurrent-writer.sql' @('-v',"test_day=$($case.day)") ("writer-"+$case.kind)
                Wait-ForQuery "SELECT EXISTS (SELECT FROM pg_stat_activity WHERE datname=current_database() AND application_name='$writerName' AND wait_event='PgSleep');" 'Writer did not obtain the gate.'
                $variables = @('-v',"test_day=$($case.day)",'-v',"test_room=$($case.room)",'-v',"test_group=$($case.group)",'-v',"test_teacher=$($case.teacher)")
                $contender = Start-TestPsql $contenderName 'schedule-concurrent-contender.sql' $variables ("contender-"+$case.kind)
                $lockQuery = "SELECT EXISTS (SELECT FROM pg_stat_activity c JOIN pg_stat_activity w ON w.pid=ANY(pg_blocking_pids(c.pid)) WHERE c.datname=current_database() AND c.application_name='$contenderName' AND w.application_name='$writerName');"
                Wait-ForQuery $lockQuery 'No simultaneous lock wait was observed.'
                if (-not $writer.WaitForExit(20000) -or -not $contender.WaitForExit(20000)) { throw 'Concurrent test timed out.' }
                $stderr = Get-Content -Raw -LiteralPath (Join-Path $run ('contender-'+$case.kind+'.err')) -Encoding UTF8
                $writerOutput = Get-Content -Raw -LiteralPath (Join-Path $run ('writer-'+$case.kind+'.out')) -Encoding UTF8
                if ($writerOutput -notmatch '(?m)^WRITER_COMMITTED\r?$' -or $stderr -notmatch '23P01') {
                    throw "Unexpected concurrent outcome $($case.kind). Writer exit: $($writer.ExitCode). Contender exit: $($contender.ExitCode). See $run."
                }
                $count = & $psql @psqlOptions -v "test_day=$($case.day)" -f (Join-Path $sqlTests 'schedule-concurrent-count.sql')
                if ($LASTEXITCODE -ne 0 -or $count -ne '1') { throw "Concurrent test did not leave exactly one lesson: $($case.kind)." }
                $status['concurrent'] += @{resource=$case.kind; blocked=$true; second_sqlstate='23P01'; committed_lessons=1}
                Save-Result
                Write-Host "Confirmed concurrent conflict: $($case.kind)"
            } finally {
                foreach ($process in $writer,$contender) {
                    if ($null -ne $process) {
                        if (-not $process.HasExited) { $process.Kill(); $process.WaitForExit() }
                        $process.Dispose()
                    }
                }
            }
        }
    } finally {
        Invoke-SqlFiles @((Join-Path $sqlTests 'schedule-cleanup.sql'))
        $clean = & $psql @psqlOptions -f (Join-Path $sqlTests 'schedule-check-cleanup.sql')
        $status['cleaned'] = $LASTEXITCODE -eq 0 -and $clean -eq 't'
        Save-Result
        if (-not $status['cleaned']) { throw 'Test fixtures were not removed.' }
    }
    if ($status['concurrent'].Count -ne 3) { throw 'Incomplete concurrency evidence.' }
    Write-Host 'Migration and regression verification completed.'
} finally {
    foreach ($name in $previous.Keys) { [Environment]::SetEnvironmentVariable($name,$previous[$name],'Process') }
    if ($null -ne $secret) { $secret.Dispose() }
}
