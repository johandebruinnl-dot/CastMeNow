[CmdletBinding()]
param(
    [string] $Dotnet = 'dotnet',
    [string] $Wix = 'wix',
    [string] $Version,
    [string] $OutputPath,
    [string] $ControllerOrigin,
    [string] $UpdatePublicKeyFile,
    [switch] $TestBuild
)

$ErrorActionPreference = 'Stop'
$playerProject = Join-Path $PSScriptRoot '..\PlayerAgent.csproj'
if (-not $Version) {
    $Version = ([xml](Get-Content -LiteralPath $playerProject -Raw)).Project.PropertyGroup.Version
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw 'Provide a three-part MSI version.' }
if ($ControllerOrigin) {
    $origin = $null
    if (-not [Uri]::TryCreate($ControllerOrigin, [UriKind]::Absolute, [ref]$origin) -or
        $origin.Scheme -notin 'http','https' -or $origin.AbsolutePath -ne '/' -or
        $origin.UserInfo -or $origin.Query -or $origin.Fragment) {
        throw 'ControllerOrigin must be an HTTP or HTTPS origin without a path, credentials, query, or fragment.'
    }
    $ControllerOrigin = $origin.GetLeftPart([UriPartial]::Authority)
}
if ($UpdatePublicKeyFile -and -not $TestBuild) { throw 'A custom update key is only allowed for an isolated test build.' }
if (-not $UpdatePublicKeyFile) {
    $UpdatePublicKeyFile = Join-Path $PSScriptRoot 'update-public-key.pem'
}
$UpdatePublicKeyFile = (Resolve-Path -LiteralPath $UpdatePublicKeyFile).Path
if (-not (Test-Path -LiteralPath $UpdatePublicKeyFile -PathType Leaf)) { throw 'The update public key must be a file.' }
if ((Get-Content -LiteralPath $UpdatePublicKeyFile -Raw) -notmatch '\A\s*-----BEGIN PUBLIC KEY-----\s+[A-Za-z0-9+/=\s]+-----END PUBLIC KEY-----\s*\z') {
    throw 'The embedded update key must be a public-only PEM.'
}
if (-not $OutputPath) {
    if ($TestBuild) { throw 'Specify an isolated OutputPath for a test build.' }
    $OutputPath = Join-Path $PSScriptRoot "..\dist\CastMeNow.PlayerAgent-win-x64-$Version.msi"
}
$OutputPath = [IO.Path]::GetFullPath($OutputPath)
New-Item -ItemType Directory -Path (Split-Path -Parent $OutputPath) -Force | Out-Null

$tempParent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$stage = Join-Path $tempParent "CastMeNowMsi-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $stage | Out-Null
try {
    $payload = Join-Path $stage 'payload'
    $testConstants = @()
    if ($TestBuild) { $testConstants += '-p:DefineConstants=INSTALLER_TEST' }
    & $Dotnet publish $playerProject -c Release -r win-x64 --self-contained true -o $payload `
        "-p:Version=$Version" "-p:UpdatePublicKeyFile=$UpdatePublicKeyFile" `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None @testConstants
    if ($LASTEXITCODE -ne 0) { throw 'The Windows player publish failed.' }

    $lifecycle = Join-Path $stage 'CastMeNow.PlayerLauncher.exe'
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $compilerOptions = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/reference:System.Management.dll', "/out:$lifecycle")
    if ($TestBuild) { $compilerOptions += '/define:INSTALLER_TEST' }
    & $compiler @compilerOptions (Join-Path $PSScriptRoot 'AgentLifecycle.cs')
    if ($LASTEXITCODE -ne 0) { throw 'The Windows lifecycle helper build failed.' }

    $package = @{
        ProductName = 'Cast Me Now Player Agent'
        CabCompression = 'medium'
        DefaultControllerUrl = $ControllerOrigin
        UpgradeCode = 'C675EE36-E18D-4A12-B9F7-C606AD858F33'
        ProgramDirectory = 'Cast Me Now'
        PlayerRegistryKey = 'Software\CastMeNow\PlayerAgent'
        RunName = 'CastMeNowPlayerAgent'
        PlayerFilesGuid = '98C059CE-39B9-42B2-81C6-6965D7E18B2A'
        ControllerGuid = 'DE08267C-FB27-4DC3-80CB-69E71B3A1A2A'
        StartupGuid = '29F56415-8448-46F2-9DD0-C0147CD6A237'
    }
    if ($TestBuild) {
        $package.ProductName += ' Installer Test'
        $package.CabCompression = 'none'
        $package.UpgradeCode = '4C5B21FB-DF42-4310-A4A3-FAAF70DB890C'
        $package.ProgramDirectory = 'Cast Me Now Installer Test'
        $package.PlayerRegistryKey = 'Software\CastMeNowInstallerTest\PlayerAgent'
        $package.RunName += 'InstallerTest'
        $package.PlayerFilesGuid = '98962740-0AAB-4A85-9B75-0F230FBA50B9'
        $package.ControllerGuid = 'D377BBDC-82E7-454C-90F9-BBBE2756EFB2'
        $package.StartupGuid = '8A525A5F-6693-41C1-9629-D4B4709FBF04'
    }
    $package.PlayerVersion = $Version
    $package.AgentPath = Join-Path $payload 'CastMeNow.PlayerAgent.exe'
    $package.LifecyclePath = $lifecycle
    $defines = foreach ($entry in $package.GetEnumerator()) { '-d'; "$($entry.Key)=$($entry.Value)" }
    & $Wix build -arch x64 @defines -intermediateFolder (Join-Path $stage 'wix') `
        -out $OutputPath (Join-Path $PSScriptRoot 'PlayerAgent.wxs')
    if ($LASTEXITCODE -ne 0) { throw 'The Windows Installer package build failed.' }
    Write-Output $OutputPath
}
finally {
    $stageItem = Get-Item -LiteralPath $stage -ErrorAction SilentlyContinue
    if ($stageItem -and $stageItem.Parent.FullName.TrimEnd('\') -eq $tempParent.TrimEnd('\') -and
        $stageItem.Name -match '^CastMeNowMsi-[a-f0-9]{32}$' -and
        -not ($stageItem.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $stageItem.FullName -Recurse -Force
    }
}
