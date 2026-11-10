#Requires -RunAsAdministrator
[CmdletBinding()]
param(
    [string] $DataDirectory,
    [string] $ListenUrls,
    [string] $PackageDirectory = $PSScriptRoot
)

$ErrorActionPreference = 'Stop'
$serviceName = 'CastMeNow'
$serviceAccount = "NT SERVICE\$serviceName"
$installRoot = Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'Cast Me Now\Controller'
$timeout = [TimeSpan]::FromSeconds(30)

function Get-ControllerService {
    Get-CimInstance -ClassName Win32_Service -Filter "Name = '$serviceName'"
}

function Assert-ServiceResult($Result, [string] $Operation) {
    if ($Result.ReturnValue -ne 0) {
        throw "$Operation failed with Windows service error $($Result.ReturnValue)."
    }
}

function Stop-ControllerService {
    $controller = Get-Service -Name $serviceName
    if ($controller.Status -ne 'Stopped') {
        Stop-Service -InputObject $controller -NoWait
        $controller.WaitForStatus('Stopped', $timeout)
    }
}

function Install-Controller {
    $package = (Get-Item -LiteralPath $PackageDirectory).FullName
    if ($installRoot.StartsWith($package.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase) -or
        $package -ieq $installRoot) {
        throw 'Choose a dedicated package folder.'
    }
    foreach ($path in 'CastMeNow.exe', 'coreclr.dll', 'wwwroot\index.html') {
        if (!(Test-Path -LiteralPath (Join-Path $package $path) -PathType Leaf)) {
            throw 'Choose a self-contained controller package from Publish-ControllerService.ps1.'
        }
    }

    $existing = Get-ControllerService
    $dataPath = $DataDirectory
    $urls = $ListenUrls
    if ($existing) {
        if ($existing.StartName -ine $serviceAccount -or $existing.PathName -notmatch '^"([^"]+)"$') {
            throw "The service name $serviceName is already in use by a different installation."
        }
        $previousExe = $Matches[1]
        if ($existing.StartMode -eq 'Disabled') {
            throw 'Enable the Cast Me Now Controller service in Windows Services before upgrading.'
        }
        $previousFolder = Split-Path -LiteralPath $previousExe
        if ((Split-Path -LiteralPath $previousFolder) -ine $installRoot) {
            throw 'The registered controller is outside the expected installation folder.'
        }
        $previousSettings = Get-Content -LiteralPath (Join-Path $previousFolder 'appsettings.json') -Raw | ConvertFrom-Json
        if (!$dataPath) { $dataPath = $previousSettings.CASTMENOW_DATA_DIR }
        if (!$urls) { $urls = $previousSettings.urls }
    }
    if (!$dataPath) { $dataPath = Join-Path $env:ProgramData 'Cast Me Now\Data' }
    if (!$urls) { $urls = 'http://127.0.0.1:5080' }

    $dataPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($dataPath).TrimEnd('\')
    if ($dataPath -notmatch '^[A-Za-z]:\\.+' -or
        $dataPath.StartsWith("$installRoot\", [StringComparison]::OrdinalIgnoreCase) -or
        $installRoot.StartsWith("$dataPath\", [StringComparison]::OrdinalIgnoreCase) -or
        $dataPath -ieq $installRoot) {
        throw 'Choose a folder on a local drive outside the controller installation folder.'
    }

    $editorUrl = $null
    $bindings = foreach ($binding in $urls.Split(';')) {
        $uri = $null
        if (![Uri]::TryCreate($binding.Trim(), [UriKind]::Absolute, [ref] $uri) -or
            $uri.Scheme -ne 'http' -or $uri.PathAndQuery -ne '/' -or $uri.Fragment -or $uri.UserInfo -or
            (!$uri.IsLoopback -and $uri.HostNameType -notin 'IPv4', 'IPv6') -or $uri.Port -eq 0) {
            throw 'Use HTTP listener origins with local IP addresses or localhost, separated by semicolons.'
        }
        if (!$editorUrl -and ($uri.IsLoopback -or $uri.Host -eq '0.0.0.0')) {
            $editorUrl = if ($uri.Host -eq '0.0.0.0') { "http://127.0.0.1:$($uri.Port)/" } else { $uri.AbsoluteUri }
        }
        $uri.GetLeftPart([UriPartial]::Authority)
    }
    if (!$editorUrl) { throw 'Include a loopback listener or 0.0.0.0 for the editor shortcut.' }
    $editorPort = ([Uri]$editorUrl).Port

    $release = Join-Path $installRoot ([guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $release, $dataPath -Force | Out-Null
    Get-ChildItem -LiteralPath $package -Force | Where-Object Name -ne 'App_Data' | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $release -Recurse
    }
    @{
        CASTMENOW_DATA_DIR = $dataPath
        urls = $bindings -join ';'
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $release 'appsettings.json') -Encoding UTF8

    $binaryPath = '"{0}"' -f (Join-Path $release 'CastMeNow.exe')
    $registered = $false
    try {
        if ($existing) {
            Stop-ControllerService
            $result = Invoke-CimMethod -InputObject $existing -MethodName Change -Arguments @{ PathName = $binaryPath }
        } else {
            $result = Invoke-CimMethod -ClassName Win32_Service -MethodName Create -Arguments @{
                Name = $serviceName
                DisplayName = 'Cast Me Now Controller'
                PathName = $binaryPath
                ServiceType = [byte]16
                ErrorControl = [byte]1
                StartMode = 'Manual'
                StartName = $serviceAccount
            }
        }
        Assert-ServiceResult $result 'Registering the controller'
        $registered = $true

        & icacls.exe $dataPath /grant:r "${serviceAccount}:(OI)(CI)M" | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Could not grant the service access to the controller data.' }
        if (![Diagnostics.EventLog]::SourceExists($serviceName)) {
            [Diagnostics.EventLog]::CreateEventSource($serviceName, 'Application')
        }
        Start-Service -Name $serviceName
        $deadline = [DateTime]::UtcNow.Add($timeout)
        $healthy = $false
        do {
            try {
                $processId = (Get-ControllerService).ProcessId
                if ($processId -and (Get-NetTCPConnection -OwningProcess $processId -LocalPort $editorPort -State Listen -ErrorAction SilentlyContinue)) {
                    $response = Invoke-WebRequest "${editorUrl}api/player/loop" -UseBasicParsing -TimeoutSec 2
                    $healthy = $response.StatusCode -eq 200
                }
            } catch {
                $healthy = $false
            }
            if (!$healthy) { Start-Sleep -Milliseconds 500 }
        } until ($healthy -or [DateTime]::UtcNow -ge $deadline)
        if (!$healthy) { throw 'The service did not serve the player loop. Check the Windows Application event log.' }

        Set-Service -Name $serviceName -StartupType Automatic
    } catch {
        try {
            if ($registered) {
                Stop-ControllerService
                $current = Get-ControllerService
                if ($existing) {
                    $result = Invoke-CimMethod -InputObject $current -MethodName Change -Arguments @{
                        PathName = $existing.PathName
                    }
                } else {
                    $result = Invoke-CimMethod -InputObject $current -MethodName Delete
                }
                Assert-ServiceResult $result 'Restoring the service registration'
            }
            if ($existing.State -eq 'Running') { Start-Service -Name $serviceName }
        } catch {
            Write-Warning "Could not restore the previous service state: $_"
        }
        throw
    }

    & sc.exe failure $serviceName reset= 86400 actions= restart/10000/restart/30000/restart/60000 | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Warning 'Could not set automatic restart on service failure.' }
    try {
        $shortcut = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'Open Cast Me Now.url'
        Set-Content -LiteralPath $shortcut -Value "[InternetShortcut]`r`nURL=$editorUrl" -Encoding ASCII
    } catch {
        Write-Warning "Could not create the Start menu shortcut. Open $editorUrl in a browser."
    }
    Write-Output "Cast Me Now Controller is running at $editorUrl"
}

$installLock = [Threading.Mutex]::new($false, 'Global\CastMeNow-ControllerInstall')
try {
    try { $locked = $installLock.WaitOne(0) }
    catch [Threading.AbandonedMutexException] { $locked = $true }
    if (!$locked) { throw 'Another controller installation is in progress.' }
    try { Install-Controller }
    finally { $installLock.ReleaseMutex() }
} finally {
    $installLock.Dispose()
}
