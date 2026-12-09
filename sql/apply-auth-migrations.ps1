[CmdletBinding()]
param([string] $PostgresBin='C:\Program Files\PostgreSQL\18\bin', [switch] $EnableClient)

$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$database='schedule_bureau_course_dev'
$psql=Join-Path $PostgresBin 'psql.exe'
$connection=@('-h','127.0.0.1','-p','5432','-U','postgres','-w','-d',$database)
$psqlArgs=@('-X','-qAt','-P','pager=off','-v','ON_ERROR_STOP=1')+$connection
$previous=@{}
$previousOutputEncoding=[Console]::OutputEncoding
$migrations=@('003_application_identity.sql','004_menu_and_authorization.sql','005_analytics.sql',
    '006_faculty_crud.sql','007_faculty_directories.sql','008_normalize_faculty_titles.sql','009_resource_catalogs.sql',
    '010_study_plans.sql','011_schedule_workspace.sql','012_assignments_and_documents.sql',
    '013_final_directories_and_calendar.sql','014_subgroups.sql','015_user_audit.sql',
    '016_analytics_details.sql','017_schedule_data_corrections.sql')
foreach ($key in 'PGPASSWORD','PGOPTIONS','PGSERVICE','PGHOSTADDR','PGCLIENTENCODING','PGCONNECT_TIMEOUT') {
    $previous[$key]=[Environment]::GetEnvironmentVariable($key,'Process')
}
function Read-Query([string] $Query) {
    $value=& $psql @psqlArgs -c $Query
    if ($LASTEXITCODE -ne 0) { throw "PostgreSQL preflight failed ($LASTEXITCODE)." }
    return "$value".Trim()
}

$secret=Read-Host 'Password for local PostgreSQL administrator' -AsSecureString
try {
    $pointer=[Runtime.InteropServices.Marshal]::SecureStringToBSTR($secret)
    try { $env:PGPASSWORD=[Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer); $secret.Dispose() }
    Remove-Item Env:PGSERVICE,Env:PGHOSTADDR -ErrorAction SilentlyContinue
    $env:PGCLIENTENCODING='UTF8'
    [Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
    $env:PGCONNECT_TIMEOUT='5'
    $env:PGOPTIONS='-c default_transaction_read_only=on -c statement_timeout=120000 -c lock_timeout=10000 -c lc_messages=C -c log_parameter_max_length=0 -c log_parameter_max_length_on_error=0'
    if ((Read-Query "SELECT current_database()='$database' AND (SELECT rolsuper FROM pg_roles WHERE rolname=current_user);") -ne 't') {
        throw 'Wrong database or insufficient administration privileges.'
    }
    $versions=Read-Query "SELECT string_agg(version::text,',' ORDER BY version) FROM app.schema_migrations;"
    $currentVersion=($versions -split ',')[-1] -as [int]
    if ($currentVersion -lt 2 -or $currentVersion -eq 3 -or $currentVersion -gt ($migrations.Count+2) -or
        $versions -ne ((1..$currentVersion) -join ',')) {
        throw "Unexpected migration history: $versions."
    }
    $backups=Get-Item -LiteralPath (Join-Path $root 'backups')
    if (($backups.Attributes -band [IO.FileAttributes]::ReparsePoint) -or '/backups/' -notin (Get-Content -LiteralPath (Join-Path $root '.gitignore'))) {
        throw 'Expected an ignored workspace backup directory.'
    }
    $run=(New-Item -ItemType Directory -Path (Join-Path $backups.FullName ('auth-migration-'+(Get-Date -Format 'yyyyMMdd-HHmmss')+'-'+[guid]::NewGuid().ToString('N').Substring(0,6)))).FullName
    $archive=Join-Path $run "$database.before.dump"
    & (Join-Path $PostgresBin 'pg_dump.exe') @connection -Fc -f $archive
    if ($LASTEXITCODE -ne 0) { throw 'Database backup failed.' }
    $toc=(& (Join-Path $PostgresBin 'pg_restore.exe') --list $archive) -join [Environment]::NewLine
    if ($LASTEXITCODE -ne 0 -or $toc -notmatch 'Format: CUSTOM' -or $toc -notmatch "dbname: $database") {
        throw 'Backup archive verification failed.'
    }
    Write-Host "Local backup and verification folder: $run"
    $env:PGOPTIONS=$env:PGOPTIONS.Replace('read_only=on','read_only=off')
    $files=@($migrations | Select-Object -Skip ($currentVersion-2) | ForEach-Object { Join-Path $PSScriptRoot "migrations/$_" })
    $files+=@((Join-Path $root 'tests/sql/auth-regression.sql'),(Join-Path $root 'tests/sql/schedule-regression.sql'),
        (Join-Path $root 'tests/sql/faculty-crud-regression.sql'),
        (Join-Path $root 'tests/sql/faculty-directories-regression.sql'),
        (Join-Path $root 'tests/sql/resource-catalogs-regression.sql'),
        (Join-Path $root 'tests/sql/study-schedule-regression.sql'),
        (Join-Path $root 'tests/sql/documents-regression.sql'),
        (Join-Path $root 'tests/sql/final-requirements-regression.sql'),
        (Join-Path $root 'tests/sql/audit-analytics-regression.sql'))
    $testArgs=@()
    foreach ($file in $files) { $testArgs+=@('-f',$file) }
    $diagnostic = Join-Path $run 'sql-diagnostics.txt'
    $stopOnError = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        & $psql @psqlArgs -v VERBOSITY=terse -1 @testArgs 2> $diagnostic
        $testExit = $LASTEXITCODE
    } finally { $ErrorActionPreference = $stopOnError }
    if ($testExit -ne 0) {
        if (Test-Path -LiteralPath $diagnostic) { Get-Content -LiteralPath $diagnostic | Select-Object -Last 14 | Write-Host }
        throw "Migration or regression test failed ($testExit). The transaction was rolled back. See $diagnostic"
    }
    $result=[ordered]@{
        database=$database; previous_versions=$versions; versions=(Read-Query "SELECT string_agg(version::text,',' ORDER BY version) FROM app.schema_migrations;")
        archive_sha256=(Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash
        auth_sql=$true; schedule_sql=$true; faculty_crud_sql=$true; faculty_directories_sql=$true; faculty_titles_normalized=$true
        resource_catalogs_sql=$true
        study_schedule_sql=$true
        assignments_documents_sql=$true
        final_requirements_sql=$true; audit_analytics_sql=$true
    }
    $result | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $run 'validation.json') -Encoding UTF8
    Write-Host 'Application migrations and SQL suites completed.'
    if ($EnableClient -and (Read-Query "SELECT rolcanlogin FROM pg_roles WHERE rolname='schedule_bureau_client';") -eq 'f') {
        & $psql @psqlArgs -f (Join-Path $PSScriptRoot 'provision-application-login.sql')
        if ($LASTEXITCODE -ne 0) { throw 'Technical login activation did not complete.' }
        Write-Host 'Technical login enabled.'
    }
} finally {
    [Console]::OutputEncoding=$previousOutputEncoding
    foreach ($key in $previous.Keys) { [Environment]::SetEnvironmentVariable($key,$previous[$key],'Process') }
}
