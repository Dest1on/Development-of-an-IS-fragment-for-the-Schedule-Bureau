[CmdletBinding()]
param([ValidateSet('Debug','Release','Diagnostics')][string] $Configuration = 'Release')

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dotnet = Join-Path $root '.dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet -PathType Leaf)) {
    $dotnet = (Get-Command dotnet -ErrorAction Stop).Source
}
$environment = @{
    DOTNET_CLI_HOME = (Join-Path $root '.dotnet\workspace-cache')
    NUGET_PACKAGES = (Join-Path $root '.dotnet\workspace-cache\packages')
    NUGET_HTTP_CACHE_PATH = (Join-Path $root '.dotnet\workspace-cache\http-cache')
    TEMP = (Join-Path $root '.dotnet\workspace-cache')
    TMP = (Join-Path $root '.dotnet\workspace-cache')
    DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
    MSBUILDDISABLENODEREUSE = '1'
}
$previous = @{}
foreach ($key in $environment.Keys) {
    $previous[$key] = [Environment]::GetEnvironmentVariable($key,'Process')
    [Environment]::SetEnvironmentVariable($key,$environment[$key],'Process')
}
try {
    $solution = Join-Path $root 'ScheduleBureau.sln'
    & $dotnet build $solution -c $Configuration --disable-build-servers -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) { throw "Build failed for $Configuration." }
    $target = 'net10.0-windows10.0.19041.0'
    $module = Join-Path $root "src\ScheduleBureau.Reference\bin\$Configuration\$target\ScheduleBureau.Reference.dll"
    $app = Join-Path $root "src\ScheduleBureau.App\bin\$Configuration\$target"
    $destination = Join-Path $app 'Modules'
    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    Copy-Item -LiteralPath $module -Destination $destination -Force
    $analytics = Join-Path $root "src\ScheduleBureau.Analytics\bin\$Configuration\$target\ScheduleBureau.Analytics.dll"
    Copy-Item -LiteralPath $analytics -Destination $destination -Force
    $schedule = Join-Path $root "src\ScheduleBureau.Schedule\bin\$Configuration\$target\ScheduleBureau.Schedule.dll"
    Copy-Item -LiteralPath $schedule -Destination $destination -Force
    $documents = Join-Path $root "src\ScheduleBureau.Documents\bin\$Configuration\$target\ScheduleBureau.Documents.dll"
    Copy-Item -LiteralPath $documents -Destination $destination -Force
    $support = Join-Path $root "src\ScheduleBureau.Support\bin\$Configuration\$target\ScheduleBureau.Support.dll"
    Copy-Item -LiteralPath $support -Destination $destination -Force
    Write-Host (Join-Path $app 'ScheduleBureau.App.exe')
} finally {
    foreach ($key in $previous.Keys) { [Environment]::SetEnvironmentVariable($key,$previous[$key],'Process') }
}
