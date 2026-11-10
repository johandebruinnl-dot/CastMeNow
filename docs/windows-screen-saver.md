# Windows screen saver

To make an offline screen saver from a project, open it in the controller and choose **Export project → Export to Windows screen saver**. The `.scr` contains the draft’s slide order, videos, and images. It plays with the Microsoft Edge WebView2 runtime on Windows x64. Weather and traffic show their setup slides because the file runs independently of the controller.

To preview it, right-click the exported file in File Explorer and choose **Test**. To use it as your screen saver, right-click it and choose **Install**, then set the wait time in Windows Screen Saver Settings.

## Controller-connected screen saver

The Cast Me Now screen saver plays the published loop in a muted, full-screen browser view on the primary monitor. Additional monitors go black. It uses the controller's `/player/` page and needs network access to the same endpoints as a browser player. If it cannot open the player, it displays a waiting message and retries.

## Build the Windows x64 pilot

From the repository root, run this with the .NET 10 SDK.

```powershell
dotnet publish ScreenSaver/CastMeNow.ScreenSaver.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o releases/screensaver-v1.0.0-win-x64
```

The output is `CastMeNow.ScreenSaver.scr`. The .NET runtime is bundled. The workstation needs the [Microsoft Edge WebView2 Evergreen Runtime](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution).

## Configure the controller address

Enter the address in the screen saver's **Settings** dialog. Include the scheme and port as needed, for example `http://castmenow.example.com:5080`. The screen saver adds `/player/` automatically. Set the same address you use to reach the controller from that workstation.

For a managed workstation, distribute `ControllerUrl` as a `REG_SZ` value under `HKEY_LOCAL_MACHINE\SOFTWARE\Policies\CastMeNow\ScreenSaver`. This value takes precedence over the per-user setting and makes the address read-only in the dialog.

## Pilot through Group Policy

1. Copy the `.scr` to an administrator-managed local folder on one Windows x64 pilot workstation, such as `C:\Program Files\Cast Me Now\CastMeNow.ScreenSaver.scr`. Confirm the organization allows the pilot executable to run and sign it if required by deployment policy.
2. Under **User Configuration → Administrative Templates → Control Panel → Personalization**, enable **Enable screen saver** and set **Force specific screen saver** to the full local `.scr` path. Set **Screen saver timeout** and **Password protect the screen saver** according to the pilot policy. Windows handles sign-in on resume. [Microsoft screen saver policy settings](https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-admx-controlpaneldisplay)
3. In Windows **Screen Saver Settings**, check the embedded preview and the full-screen preview. Let the PC idle until Windows starts the screen saver. Verify that it shows the current loop, exits on keyboard and mouse input, and requires sign-in as configured.
4. Repeat with the controller unreachable at startup. Restore access while the screen saver runs and verify that playback starts. Confirm that it plays a newly published loop on the next player refresh.
