[CmdletBinding()]
param(
    [string] $DotNet = 'dotnet',
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
$controllerProject = Join-Path $PSScriptRoot '..\CastMeNow.csproj'
$version = ([xml](Get-Content -LiteralPath $controllerProject -Raw)).Project.PropertyGroup.Version
if (!$OutputDirectory) {
    $OutputDirectory = Join-Path $PSScriptRoot "..\releases\controller-v$version-setup-win-x64"
}

$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if (Test-Path -LiteralPath $output) {
    throw "Choose a new output directory. The path already exists: $output"
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$tempDirectory = Get-Item -LiteralPath ([IO.Path]::GetTempPath())
$staging = Join-Path $tempDirectory.FullName ('CastMeNow-SetupBuild-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $staging | Out-Null
try {
    $controller = Join-Path $staging 'controller'
    $launcher = Join-Path $staging 'launcher'
    $screenSaver = Join-Path $staging 'screensaver'
    $package = Join-Path $staging 'controller.zip'
    $bundle = @(
        '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
        '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:EnableCompressionInSingleFile=true', "-p:Version=$version"
    )

    & $DotNet publish (Join-Path $PSScriptRoot '..\ScreenSaver\CastMeNow.ScreenSaver.csproj') @bundle -o $screenSaver
    if ($LASTEXITCODE -ne 0) { throw 'Cast Me Now screen saver publish failed.' }
    $screenSaverTemplate = Join-Path $screenSaver 'CastMeNow.ScreenSaver.scr'
    & (Join-Path $PSScriptRoot '..\ControllerService\Publish-ControllerService.ps1') -DotNet $DotNet -OutputDirectory $controller -OmitInstallScript -ScreenSaverTemplate $screenSaverTemplate
    & $DotNet publish (Join-Path $PSScriptRoot 'Launcher\CastMeNow.Launcher.csproj') @bundle -p:PublishTrimmed=true -o $launcher
    if ($LASTEXITCODE -ne 0) { throw 'Cast Me Now launcher publish failed.' }
    Copy-Item -LiteralPath (Join-Path $launcher 'CastMeNow.Launcher.exe') -Destination $controller
    [IO.Compression.ZipFile]::CreateFromDirectory($controller, $package, [IO.Compression.CompressionLevel]::Optimal, $false)

    & $DotNet publish (Join-Path $PSScriptRoot 'Setup\CastMeNow.Setup.csproj') @bundle "-p:ControllerPackage=$package" -o $output
    if ($LASTEXITCODE -ne 0) { throw 'Cast Me Now Setup publish failed.' }
    Write-Output "Windows setup executable: $(Join-Path $output 'CastMeNow.Setup.exe')"
} finally {
    $temporaryBuild = Get-Item -LiteralPath $staging
    if ($temporaryBuild.FullName -ieq $staging -and $temporaryBuild.Parent.FullName -ieq $tempDirectory.FullName -and
        -not ($temporaryBuild.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $temporaryBuild.FullName -Recurse -Force
    }
}
