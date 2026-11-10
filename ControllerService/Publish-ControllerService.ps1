[CmdletBinding()]
param(
    [string] $DotNet = 'dotnet',
    [string] $OutputDirectory,
    [string] $ScreenSaverTemplate,
    [switch] $OmitInstallScript
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '..\CastMeNow.csproj'
if (!$OutputDirectory) {
    $version = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version
    $OutputDirectory = Join-Path $PSScriptRoot "..\releases\controller-v$version-service-win-x64"
}

$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if (Test-Path -LiteralPath $output) {
    throw "Choose a new output directory. The path already exists: $output"
}

$publishOptions = @()
if ($ScreenSaverTemplate) {
    $publishOptions += "-p:ScreenSaverTemplate=$ScreenSaverTemplate"
}
& $DotNet publish $project -c Release -r win-x64 --self-contained true -o $output @publishOptions
if ($LASTEXITCODE -ne 0) { throw 'Controller publish failed.' }
if (!$OmitInstallScript) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Install-ControllerService.ps1') -Destination $output
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\docs\windows-controller-service.md') -Destination (Join-Path $output 'README.md')
Write-Output "Controller service package: $output"
