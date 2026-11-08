# Cast Me Now Player Agent MSI

Use the Windows x64 MSI on Windows 10 or 11. Run it as the Windows account that runs the player. The installer uses that account's local app data and starts playback in that account's desktop session.

## Install from the controller

Open the Windows MSI downloaded from the controller under the account that runs the player. The package has a controller address for its first launch. Existing players use their saved controller address.

## Install or upgrade silently

Run from the folder containing the downloaded MSI. Replace the controller origin with the address shown on your player setup page.

```powershell
msiexec.exe /i ".\CastMeNow.PlayerAgent-win-x64-1.2.1.msi" /qn /norestart CONTROLLERURL="http://192.168.2.3:5080" /L*v ".\CastMeNow-install.log"
```

On an upgrade, omit `CONTROLLERURL` to reuse the saved setting or the controller origin from the existing default cache. Supply the property on a fresh PC or when changing controllers. Use the same command with the new MSI file name for future releases.

The installer stops a same-user player holding the default cache before switching binaries. Its device identity, cached loop, and saved controller stay in the user profile. The player starts after installation and at sign-in. A ZIP launch configured with a custom cache directory needs a manual migration to the default cache. Use `STARTPLAYER=0` to defer the first launch or `AUTOSTART=0` to omit startup at sign-in.

To remove the MSI installation quietly, use `msiexec.exe /x "<package.msi>" /qn /norestart`. The user profile cache and controller setting are retained.

## Automatic updates

Install 1.2.1 once on a player to enable automatic updates. An MSI-installed player checks its configured controller for a newer signed release. It verifies the package size and SHA-256 against the signed manifest, then runs Windows Installer silently. The Windows player restarts under the same account and uses its existing controller and cache.

## Build

On an x64 Windows machine with the .NET 10 SDK, WiX 6, and the Windows .NET Framework compiler, run:

```powershell
.\PlayerAgent\Installer\Build-PlayerMsi.ps1
```

The build reads the version from the player project and places the MSI in `PlayerAgent\dist`. Pass `-ControllerOrigin http://192.168.2.3:5080` to embed the address for a fresh player. Explicit, saved, and cached controller addresses take precedence. For a portable SDK, pass its executable path with `-Dotnet`. Keep the upgrade code, component identities, and update signing key stable across releases. Use `-TestBuild -UpdatePublicKeyFile <path>` with an explicit output path for a separate test package and trust root.
