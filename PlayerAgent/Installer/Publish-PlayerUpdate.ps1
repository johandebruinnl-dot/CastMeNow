[CmdletBinding(DefaultParameterSetName = 'MSI')]
param(
    [Parameter(Mandatory, ParameterSetName = 'MSI')]
    [string] $MsiPath,
    [Parameter(Mandatory, ParameterSetName = 'ZIP')]
    [string] $ZipPath
)

$ErrorActionPreference = 'Stop'

function Get-MsiProperty($Database, [string] $Name) {
    $query = 'SELECT {0}Value{0} FROM {0}Property{0} WHERE {0}Property{0} = ''{1}''' -f [char]96, $Name
    $view = $Database.GetType().InvokeMember('OpenView', 'InvokeMethod', $null, $Database, @($query))
    try {
        $view.GetType().InvokeMember('Execute', 'InvokeMethod', $null, $view, $null) | Out-Null
        $record = $view.GetType().InvokeMember('Fetch', 'InvokeMethod', $null, $view, $null)
        if ($record) {
            return $record.GetType().InvokeMember('StringData', 'GetProperty', $null, $record, @(1))
        }
    }
    finally { $view.GetType().InvokeMember('Close', 'InvokeMethod', $null, $view, $null) | Out-Null }
}

$canonicalVersion = '(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)'
if ($PSCmdlet.ParameterSetName -eq 'MSI') {
    $package = Get-Item -LiteralPath $MsiPath
    if ($package.PSIsContainer -or $package.Extension -ine '.msi') { throw 'Choose a Windows player MSI.' }
    $windowsInstaller = New-Object -ComObject WindowsInstaller.Installer
    $database = $windowsInstaller.GetType().InvokeMember('OpenDatabase', 'InvokeMethod', $null, $windowsInstaller, @($package.FullName, 0))
    $version = Get-MsiProperty $database 'ProductVersion'
    if ((Get-MsiProperty $database 'ProductName') -ne 'Cast Me Now Player Agent' -or
        [guid](Get-MsiProperty $database 'UpgradeCode') -ne [guid]'C675EE36-E18D-4A12-B9F7-C606AD858F33' -or
        $version -cnotmatch "^$canonicalVersion$") {
        throw 'The MSI does not belong to the production Windows player upgrade line.'
    }
    $purpose = 'CastMeNow Windows MSI update v1'
    $packageName = 'update-windows-x64.msi'
    $manifestName = 'update-windows-x64.json'
}
else {
    $package = Get-Item -LiteralPath $ZipPath
    if ($package.PSIsContainer -or $package.Name -cnotmatch "^CastMeNow\.PlayerAgent-win-x64-(?<release>$canonicalVersion)\.zip$") {
        throw 'Choose a versioned Cast Me Now Windows player ZIP.'
    }
    $version = $Matches.release
    $archive = [IO.Compression.ZipFile]::OpenRead($package.FullName)
    try {
        $entries = @($archive.Entries | ForEach-Object FullName | Sort-Object)
        if ($entries.Count -ne 2 -or $entries[0] -cne 'CastMeNow.PlayerAgent.exe' -or $entries[1] -cne 'README.md') {
            throw 'The Windows ZIP must contain the portable player executable and README at the root.'
        }
    }
    finally { $archive.Dispose() }
    $purpose = 'CastMeNow Windows ZIP update v1'
    $packageName = 'CastMeNow.PlayerAgent-win-x64.zip'
    $manifestName = 'update-windows-zip.json'
}

$signingDirectory = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'CastMeNow\ReleaseSigning'
$protectedKey = Join-Path $signingDirectory 'player-key.dpapi'
$publicKey = Join-Path $PSScriptRoot 'update-public-key.pem'
$distribution = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\dist'))
$packageOutput = Join-Path $distribution $packageName
$manifestOutput = Join-Path $distribution $manifestName
$tempName = [guid]::NewGuid().ToString('N')
$tempPackage = Join-Path $distribution "$tempName.package.tmp"
$tempManifest = Join-Path $distribution "$tempName.json.tmp"

$rsa = [Security.Cryptography.RSA]::Create()
try {
    $keyBytes = [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($protectedKey), $null, 'CurrentUser')
    try {
        [int] $bytesRead = 0
        $rsa.ImportPkcs8PrivateKey($keyBytes, [ref] $bytesRead)
    }
    finally { [Array]::Clear($keyBytes, 0, $keyBytes.Length) }
    $embeddedKey = [IO.File]::ReadAllText($publicKey).Replace("`r`n", "`n").Trim()
    if ($rsa.ExportSubjectPublicKeyInfoPem().Trim() -cne $embeddedKey) {
        throw 'The signing key does not match the public key embedded in the player.'
    }

    New-Item -ItemType Directory -Path $distribution -Force | Out-Null
    [IO.File]::Copy($package.FullName, $tempPackage)
    $length = (Get-Item -LiteralPath $tempPackage).Length
    $sha256 = (Get-FileHash -LiteralPath $tempPackage -Algorithm SHA256).Hash.ToLowerInvariant()
    if (Test-Path -LiteralPath $manifestOutput) {
        $previous = Get-Content -LiteralPath $manifestOutput -Raw | ConvertFrom-Json
        if ([version]$previous.version -gt [version]$version -or
            ($previous.version -eq $version -and $previous.sha256 -cne $sha256)) {
            throw 'Publish a new version for a changed package. An existing release cannot be replaced or downgraded.'
        }
    }
    $bytes = [Text.Encoding]::UTF8.GetBytes([string]::Join([char]10, @(
        $purpose, $version, $length.ToString([Globalization.CultureInfo]::InvariantCulture), $sha256, ''
    )))
    $signature = $rsa.SignData($bytes, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $manifest = [ordered]@{
        version = $version
        length = $length
        sha256 = $sha256
        signature = [Convert]::ToBase64String($signature)
    }
    [IO.File]::WriteAllText($tempManifest, ($manifest | ConvertTo-Json))
    [IO.File]::Move($tempPackage, $packageOutput, $true)
    [IO.File]::Move($tempManifest, $manifestOutput, $true)
    Write-Output "Signed Windows player $version ($($PSCmdlet.ParameterSetName)) for distribution."
}
finally {
    $rsa.Dispose()
    if (Test-Path -LiteralPath $tempPackage -PathType Leaf) { [IO.File]::Delete($tempPackage) }
    if (Test-Path -LiteralPath $tempManifest -PathType Leaf) { [IO.File]::Delete($tempManifest) }
}
