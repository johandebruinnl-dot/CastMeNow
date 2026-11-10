# Windows controller service

Cast Me Now Controller runs before sign-in and keeps serving the published loop when the editor closes. Windows Services lists it as **Cast Me Now Controller**. Its service name is `CastMeNow`.

## Build the Windows x64 package

Run from the repository with the .NET 10 SDK. Pass `-DotNet` with the full path to `dotnet.exe` if you use a portable SDK.

```powershell
.\ControllerService\Publish-ControllerService.ps1
```

The resulting folder under `releases` includes the executable, runtime, web files, and installer. Include the player installers under `PlayerAgent/dist` before publishing if the controller will host those downloads.

## Install on the pilot host

1. Stop the manually launched controller and back up its data directory. Keep user-scoped weather and traffic settings in the data directory's `feed-settings.json` so the service can read them before sign-in.
2. In an administrator PowerShell window, change to the published folder and run the installer. Use your existing data directory to keep projects, the published loop, uploads, and players. Omitting `-DataDirectory` on a fresh install uses `%ProgramData%\Cast Me Now\Data`.

   ```powershell
   .\Install-ControllerService.ps1 -DataDirectory 'D:\CastmeNOW\App_Data'
   ```

   The default listener is `http://127.0.0.1:5080`. To include LAN playback, pass `-ListenUrls 'http://0.0.0.0:5080'` and allow inbound access from the approved player networks in Windows Firewall. This binding is available even when the network interface obtains its IP after startup. To bind only a fixed LAN interface, pass a semicolon-separated list such as `'http://127.0.0.1:5080;http://192.168.1.20:5080'`.

3. Open **Open Cast Me Now** from Start on the controller host. If your network has a DNS record for the host, save it under **Controller address** in the editor.

The installer uses the dedicated `NT SERVICE\CastMeNow` account and grants it Modify permission on the data directory. It checks the local player endpoint before setting the service to Automatic. View startup failures in **Event Viewer → Windows Logs → Application**.

## Upgrade or stop

Run the installer from a newly published package. By default it reuses the previous data directory and listener settings. It stages the new executable in Program Files, stops the service, and starts the new version. If startup or its health check fails, it restores the previous executable and service state.

Use **Windows Services** to start, stop, or restart the controller. The older executable folders under `%ProgramFiles%\Cast Me Now\Controller` can be archived after verifying an upgrade. The current executable path is shown in the service properties.

## Pilot checks

- After installing, start and stop the controller through Windows Services and check that the player endpoint follows the service status.
- Reboot and request the published loop from a player before signing in. Repeat with the network initially disconnected and reconnect it after startup.
- Open and close the Start menu editor shortcut and confirm playback continues.

[Microsoft guide to hosting ASP.NET Core as a Windows service](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/windows-service?view=aspnetcore-10.0)
