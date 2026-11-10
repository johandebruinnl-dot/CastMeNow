# Cast Me Now for Windows

Run **CastMeNow.Setup.exe** on a Windows x64 host. The single executable installs the controller and its bundled .NET runtime, creates and starts the Windows service directly, and opens the browser editor. Windows Services lists it as **Cast Me Now Controller**. The service name is `CastMeNow`.

## Install or upgrade

1. If you are moving from a manually launched controller, stop it and back up its data folder. Put user-scoped weather and traffic settings in the data folder’s `feed-settings.json` so the service can read them before sign-in.
2. Double-click **CastMeNow.Setup.exe**. Choose English or Nederlands as the default player language. Enter the controller’s IP address or fully qualified domain name. Setup saves it under **Settings → Controller address**. A fresh install uses `%ProgramData%\Cast Me Now\Data` by default. An upgrade can reuse the existing address, language, data folder, and listener settings.
3. For TVs or players on the network, enter `http://0.0.0.0:5080` in **Controller listeners** and allow inbound access from the approved networks in Windows Firewall. The default listener is local. A plain IP address or hostname uses the controller listener’s port. Enter a full URL to specify an HTTPS address or a different advertised port.
4. Choose **Install and start**, then approve the Windows administrator prompt. After setup, choose **Cast Me Now** from Start whenever you want to open the editor.

The installer uses the dedicated `NT SERVICE\CastMeNow` account and grants it Modify permission on the data directory. It checks the local player endpoint before setting the service to Automatic. View startup failures in **Event Viewer → Windows Logs → Application**.

## Shut down and resume

Closing the editor leaves the controller running. To stop serving the loop, open **Settings → Controller service → Shut down controller** on the Windows host and confirm. The controller stays stopped through a Windows reboot. Players with an offline cache may continue showing the last published loop.

To resume, choose **Cast Me Now** from Start and approve the Windows administrator prompt. The installed launcher starts the controller and opens the editor. Automatic startup resumes on subsequent Windows boots.

## Build the Windows x64 app

Run from the repository with the .NET 10 SDK. Pass `-DotNet` with the full path to `dotnet.exe` if you use a portable SDK.

```powershell
.\ControllerSetup\Publish-ControllerSetup.ps1
```

The `releases` folder contains the resulting **CastMeNow.Setup.exe**. Include the player installers under `PlayerAgent/dist` before publishing if the controller will host those downloads.

## PowerShell installation

For a script-based installation, run `.\ControllerService\Publish-ControllerService.ps1` and use the resulting `Install-ControllerService.ps1` from an administrator PowerShell window. Pass `-DataDirectory` to reuse data and `-ListenUrls` to configure listeners. For example, `http://0.0.0.0:5080` accepts connections from any IPv4 interface. A fixed LAN listener should be paired with a loopback listener, such as `http://127.0.0.1:5080;http://192.168.1.20:5080`.

A fresh script-only install uses **Open Cast Me Now** as a browser shortcut and Windows Services to start or stop the controller. Run the Windows setup executable to add the restart launcher and editor shutdown button.

## Pilot checks

- Reboot and request the published loop from a player before signing in. Repeat with the network initially disconnected and reconnect it after startup.
- Open and close the editor and confirm playback continues.
- Shut down from the editor, confirm the player endpoint is unavailable, and reboot. Confirm it stays unavailable. Choose **Cast Me Now** from Start and verify the editor and published loop return.

[Microsoft guide to hosting ASP.NET Core as a Windows service](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/windows-service?view=aspnetcore-10.0)
