[CmdletBinding()]
param()

$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$exe=Join-Path $root 'src/ScheduleBureau.App/bin/Release/net10.0-windows10.0.19041.0/ScheduleBureau.App.exe'
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) {
    & (Join-Path $PSScriptRoot 'build-schedule-bureau.ps1') -Configuration Release
}
$start=[Diagnostics.ProcessStartInfo]::new()
$start.FileName=$exe
$start.UseShellExecute=$false
$localDotnet=Join-Path $root '.dotnet'
if (Test-Path -LiteralPath (Join-Path $localDotnet 'dotnet.exe')) {
    $start.EnvironmentVariables['DOTNET_ROOT_X64']=$localDotnet
    $start.EnvironmentVariables['DOTNET_ROOT']=$localDotnet
}

$secret=Read-Host 'Connection password for schedule_bureau_client' -AsSecureString
$pointer=[Runtime.InteropServices.Marshal]::SecureStringToBSTR($secret)
try {
    $start.EnvironmentVariables['SCHEDULEBUREAU_CLIENT_SECRET']=[Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer)
    [Diagnostics.Process]::Start($start).Dispose()
} finally {
    $start.EnvironmentVariables.Remove('SCHEDULEBUREAU_CLIENT_SECRET')
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer)
    $secret.Dispose()
}
