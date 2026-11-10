#Requires -RunAsAdministrator
[CmdletBinding(DefaultParameterSetName = 'Install')]
param(
    [Parameter(ParameterSetName = 'Install')]
    [string] $DataDirectory,
    [Parameter(ParameterSetName = 'Install')]
    [string] $ListenUrls,
    [Parameter(ParameterSetName = 'Install')]
    [string] $PackageDirectory,
    [Parameter(ParameterSetName = 'Install')]
    [string] $LauncherPath,
    [Parameter(Mandatory, ParameterSetName = 'Start')]
    [switch] $StartOnly
)

$ErrorActionPreference = 'Stop'
$serviceName = 'CastMeNow'
$serviceAccount = "NT SERVICE\$serviceName"
$installRoot = Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'Cast Me Now\Controller'
$timeout = [TimeSpan]::FromSeconds(30)
$launcherName = 'CastMeNow.Launcher.exe'
$pauseFileName = 'controller-paused'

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
    if ($controller.Status -notin 'Stopped', 'StopPending') {
        Stop-Service -InputObject $controller -NoWait
    }
    $controller.WaitForStatus('Stopped', $timeout)
}

function Get-InstalledFolder($Controller) {
    if (!$Controller) { throw 'Install Cast Me Now with the Windows setup executable first.' }
    if ($Controller.StartName -ine $serviceAccount -or $Controller.PathName -notmatch '^"([^"]+)"$') {
        throw "The service name $serviceName is already in use by a different installation."
    }
    $exe = $Matches[1]
    $folder = Split-Path -LiteralPath $exe
    if ((Split-Path -LiteralPath $folder) -ine $installRoot -or
        (Split-Path -Leaf $exe) -ine 'CastMeNow.exe') {
        throw 'The registered controller is outside the expected installation folder.'
    }
    $folder
}

function Get-ListenerSettings([string] $Urls) {
    $editorUrl = $null
    $bindings = foreach ($binding in $Urls.Split(';')) {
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
    [pscustomobject]@{ EditorUrl = $editorUrl; Urls = $bindings -join ';' }
}

function Start-ControllerService([string] $EditorUrl) {
    if ((Get-Service -Name $serviceName).Status -ne 'Running') { Start-Service -Name $serviceName }
    $editorPort = ([Uri]$EditorUrl).Port
    $deadline = [DateTime]::UtcNow.Add($timeout)
    do {
        try {
            $processId = (Get-ControllerService).ProcessId
            if ($processId -and (Get-NetTCPConnection -OwningProcess $processId -LocalPort $editorPort -State Listen -ErrorAction SilentlyContinue)) {
                $response = Invoke-WebRequest "${EditorUrl}api/player/loop" -UseBasicParsing -TimeoutSec 2
                if ($response.StatusCode -eq 200) { return }
            }
        } catch {
            # The service can report Running before Kestrel starts listening.
        }
        Start-Sleep -Milliseconds 500
    } until ([DateTime]::UtcNow -ge $deadline)
    throw 'The service did not serve the player loop. Check the Windows Application event log.'
}

function Write-ControllerStarted([string] $EditorUrl) {
    Write-Output "Cast Me Now Controller is running at $EditorUrl"
    Write-Output "CASTMENOW_EDITOR_URL=$EditorUrl"
}

function Resume-Controller {
    $installedFolder = Get-InstalledFolder (Get-ControllerService)
    $settings = Get-Content -LiteralPath (Join-Path $installedFolder 'appsettings.json') -Raw | ConvertFrom-Json
    $listeners = Get-ListenerSettings $settings.urls
    $pauseFile = Join-Path $settings.CASTMENOW_DATA_DIR $pauseFileName
    $wasPaused = Test-Path -LiteralPath $pauseFile -PathType Leaf
    if ($wasPaused) {
        Stop-ControllerService
        Remove-Item -LiteralPath $pauseFile
    }
    try {
        Start-ControllerService $listeners.EditorUrl
    } catch {
        if ($wasPaused) {
            [IO.File]::WriteAllText($pauseFile, '')
            Stop-ControllerService
        }
        throw
    }
    Write-ControllerStarted $listeners.EditorUrl
}

function Install-Controller {
    $packagePath = if ($PackageDirectory) { $PackageDirectory } else { $PSScriptRoot }
    $package = (Get-Item -LiteralPath $packagePath).FullName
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
    $launcher = $null
    if ($LauncherPath) {
        $launcherFile = Get-Item -LiteralPath $LauncherPath
        if ($launcherFile.PSIsContainer -or $launcherFile.Name -ine $launcherName) {
            throw 'Choose the Cast Me Now launcher executable.'
        }
        $launcher = $launcherFile.FullName
    }
    if ($existing) {
        $previousFolder = Get-InstalledFolder $existing
        if ($existing.StartMode -eq 'Disabled') {
            throw 'Enable the Cast Me Now Controller service in Windows Services before upgrading.'
        }
        $previousSettings = Get-Content -LiteralPath (Join-Path $previousFolder 'appsettings.json') -Raw | ConvertFrom-Json
        if (!$dataPath) { $dataPath = $previousSettings.CASTMENOW_DATA_DIR }
        if (!$urls) { $urls = $previousSettings.urls }
        $previousLauncher = Join-Path $previousFolder $launcherName
        if (!$launcher -and (Test-Path -LiteralPath $previousLauncher -PathType Leaf)) { $launcher = $previousLauncher }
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
    $pauseFile = Join-Path $dataPath $pauseFileName
    if (!$LauncherPath -and (Test-Path -LiteralPath $pauseFile -PathType Leaf)) {
        throw 'Cast Me Now was shut down from the editor. Open Cast Me Now from Start before installing this package.'
    }
    $listeners = Get-ListenerSettings $urls
    $editorUrl = $listeners.EditorUrl

    $release = Join-Path $installRoot ([guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $release, $dataPath -Force | Out-Null
    Get-ChildItem -LiteralPath $package -Force | Where-Object Name -notin 'App_Data', $launcherName, 'launcher-settings.json' | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $release -Recurse
    }
    @{
        CASTMENOW_DATA_DIR = $dataPath
        CASTMENOW_MANAGED_SHUTDOWN = [bool]$launcher
        urls = $listeners.Urls
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $release 'appsettings.json') -Encoding UTF8

    $programs = [Environment]::GetFolderPath('CommonPrograms')
    $browserShortcut = Join-Path $programs 'Open Cast Me Now.url'
    if ($launcher) {
        $installedLauncher = Join-Path $release $launcherName
        $installedScript = Join-Path $release 'Install-ControllerService.ps1'
        Copy-Item -LiteralPath $launcher -Destination $installedLauncher
        if (!(Test-Path -LiteralPath $installedScript -PathType Leaf)) {
            throw 'The package is missing the installed controller startup script.'
        }
        @{ editorUrl = $editorUrl } | ConvertTo-Json |
            Set-Content -LiteralPath (Join-Path $release 'launcher-settings.json') -Encoding UTF8
    }

    $binaryPath = '"{0}"' -f (Join-Path $release 'CastMeNow.exe')
    $registered = $false
    $clearedPause = $false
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
        if (Test-Path -LiteralPath $pauseFile -PathType Leaf) {
            if (!$LauncherPath) {
                throw 'Cast Me Now was shut down from the editor. Open Cast Me Now from Start before upgrading.'
            }
            Remove-Item -LiteralPath $pauseFile
            $clearedPause = $true
        }
        Start-ControllerService $editorUrl
        Set-Service -Name $serviceName -StartupType Automatic
        if ($launcher) {
            $shell = New-Object -ComObject WScript.Shell
            $shortcut = $shell.CreateShortcut((Join-Path $programs 'Cast Me Now.lnk'))
            $shortcut.TargetPath = $installedLauncher
            $shortcut.WorkingDirectory = $release
            $shortcut.Description = 'Start Cast Me Now and open the controller editor'
            $shortcut.Save()
        }
    } catch {
        try {
            if ($clearedPause) { [IO.File]::WriteAllText($pauseFile, '') }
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
            if ($existing.State -eq 'Running' -and !(Test-Path -LiteralPath $pauseFile -PathType Leaf)) {
                Start-Service -Name $serviceName
            }
        } catch {
            Write-Warning "Could not restore the previous service state: $_"
        }
        throw
    }

    & sc.exe failure $serviceName reset= 86400 actions= restart/10000/restart/30000/restart/60000 | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Warning 'Could not set automatic restart on service failure.' }
    if ($launcher) {
        Remove-Item -LiteralPath $browserShortcut -ErrorAction SilentlyContinue
    } else {
        try {
            Set-Content -LiteralPath $browserShortcut -Value "[InternetShortcut]`r`nURL=$editorUrl" -Encoding ASCII
        } catch {
            Write-Warning "Could not create the Start menu shortcut. Open $editorUrl in a browser."
        }
    }
    Write-ControllerStarted $editorUrl
}

$installLock = [Threading.Mutex]::new($false, 'Global\CastMeNow-ControllerInstall')
try {
    try { $locked = $installLock.WaitOne(0) }
    catch [Threading.AbandonedMutexException] { $locked = $true }
    if (!$locked) { throw 'Another Cast Me Now installation or startup is in progress.' }
    try {
        if ($StartOnly) { Resume-Controller }
        else { Install-Controller }
    }
    finally { $installLock.ReleaseMutex() }
} finally {
    $installLock.Dispose()
}
