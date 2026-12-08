[CmdletBinding(DefaultParameterSetName='Verify')]
param(
    [Parameter(ParameterSetName='Verify')][switch] $LocalCheck,
    [Parameter(ParameterSetName='Verify')][switch] $CaptureGuide,
    [Parameter(ParameterSetName='Verify')][switch] $CheckExcel,
    [Parameter(Mandatory,ParameterSetName='Provision')][switch] $Provision,
    [Parameter(Mandatory,ParameterSetName='Provision')][string] $Login,
    [Parameter(Mandatory,ParameterSetName='Provision')][string] $DisplayName,
    [Parameter(Mandatory,ParameterSetName='Provision')][ValidateSet('administrator','inspector','methodist','teacher')][string] $Role,
    [Parameter(ParameterSetName='Provision')][int] $Faculty,
    [Parameter(ParameterSetName='Provision')][int] $Teacher
)

$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$dotnet=Join-Path $root '.dotnet/dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet -PathType Leaf)) {
    $dotnet=(Get-Command dotnet -ErrorAction Stop).Source
}
$project=Join-Path $root 'tests/ScheduleBureau.AuthVerification/ScheduleBureau.AuthVerification.csproj'
$target='net10.0-windows10.0.19041.0'
$output=Join-Path (Split-Path -Parent $project) "bin/Release/$target"
$assembly=Join-Path $output 'ScheduleBureau.AuthVerification.dll'
$settings=@{
    DOTNET_CLI_HOME=(Join-Path $root '.dotnet/workspace-cache')
    NUGET_PACKAGES=(Join-Path $root '.dotnet/workspace-cache/packages')
    NUGET_HTTP_CACHE_PATH=(Join-Path $root '.dotnet/workspace-cache/http-cache')
    TEMP=(Join-Path $root '.dotnet/workspace-cache')
    TMP=(Join-Path $root '.dotnet/workspace-cache')
    DOTNET_CLI_TELEMETRY_OPTOUT='1'
    DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
    DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='false'
    MSBUILDDISABLENODEREUSE='1'
}
$keys=@($settings.Keys)+@('SB_VERIFY_ADMIN','SB_VERIFY_CLIENT','SB_PROVISION_PASSWORD')
$previous=@{}
foreach ($key in $keys) { $previous[$key]=[Environment]::GetEnvironmentVariable($key,'Process') }

function Read-Secret([string] $Key,[string] $Prompt) {
    $secret=Read-Host $Prompt -AsSecureString
    $pointer=[Runtime.InteropServices.Marshal]::SecureStringToBSTR($secret)
    try { [Environment]::SetEnvironmentVariable($Key,[Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer),'Process') }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer); $secret.Dispose() }
}

try {
    foreach ($key in $settings.Keys) { [Environment]::SetEnvironmentVariable($key,$settings[$key],'Process') }
    & (Join-Path $PSScriptRoot 'build-schedule-bureau.ps1') -Configuration Release
    & $dotnet build $project -c Release --disable-build-servers -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) { throw 'Verification project build failed.' }
    if ($Provision) {
        $facultyId=if ($PSBoundParameters.ContainsKey('Faculty')) { "$Faculty" } else { '-' }
        $teacherId=if ($PSBoundParameters.ContainsKey('Teacher')) { "$Teacher" } else { '-' }
        Read-Secret 'SB_VERIFY_ADMIN' 'Local PostgreSQL administrator password'
        do {
            Read-Secret 'SB_PROVISION_PASSWORD' 'Initial application password (12+ characters, up to 72 UTF-8 bytes)'
            & $dotnet $assembly '--provision' $Login $DisplayName $Role $facultyId $teacherId
        } while ($LASTEXITCODE -eq 4)
        if ($LASTEXITCODE -ne 0) { throw 'Application profile could not be created.' }
        return
    }
    $sourceModules=Join-Path $root "src/ScheduleBureau.App/bin/Release/$target/Modules"
    $modules=Join-Path $output 'Modules'
    New-Item -ItemType Directory -Path $modules -Force | Out-Null
    foreach ($module in 'ScheduleBureau.Reference.dll','ScheduleBureau.Analytics.dll','ScheduleBureau.Schedule.dll','ScheduleBureau.Documents.dll',
        'ScheduleBureau.Support.dll') {
        Copy-Item -LiteralPath (Join-Path $sourceModules $module) -Destination $modules -Force
    }
    if ($LocalCheck) {
        & $dotnet $assembly '--local-check'
        if ($LASTEXITCODE -ne 0) { throw 'Local WinForms verification failed.' }
        return
    }
    if ($CaptureGuide) {
        & $dotnet $assembly '--guide-screens' (Join-Path $root 'src/ScheduleBureau.Support/GuideImages')
        if ($LASTEXITCODE -ne 0) { throw 'User guide screenshot capture failed.' }
        return
    }
    if ($CheckExcel) {
        & $dotnet $assembly '--excel-check'
        if ($LASTEXITCODE -ne 0) { throw 'Excel automation verification failed.' }
        return
    }
    Read-Secret 'SB_VERIFY_ADMIN' 'Local PostgreSQL administrator password'
    Read-Secret 'SB_VERIFY_CLIENT' 'Connection password for schedule_bureau_client'
    $result=& $dotnet $assembly
    if ($LASTEXITCODE -ne 0) { throw 'WinForms authentication verification failed.' }
    $verification=$result | ConvertFrom-Json
    if (-not $verification.success) { throw 'WinForms evidence is incomplete.' }
    $run=Join-Path $root ('backups/auth-winforms-'+(Get-Date -Format 'yyyyMMdd-HHmmss')+'-'+[guid]::NewGuid().ToString('N').Substring(0,6)+'.json')
    $result | Set-Content -LiteralPath $run -Encoding UTF8
    Write-Host "WinForms verification passed. Evidence: $run"
} finally {
    foreach ($key in $previous.Keys) { [Environment]::SetEnvironmentVariable($key,$previous[$key],'Process') }
}
