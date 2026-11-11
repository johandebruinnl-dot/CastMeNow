# Cast Me Now player agent

The agent runs on an existing Windows or Linux desktop. Connect the display, set it as the primary display if the machine has several, and run the agent in the signed-in graphical session. The controller and player need to reach each other over the trusted LAN or company VPN for the first download.

On Windows, download the portable EXE or extract the Windows x64 ZIP. Run this in PowerShell from the folder containing the executable:

```powershell
.\CastMeNow.PlayerAgent.exe --controller http://192.168.2.3:5080
```

On Linux, extract the bundle that matches your machine. Use Linux ARM64 on a Raspberry Pi with 64-bit Debian. Install Chromium or Chrome if it is missing and run this from the extracted folder:

```sh
chmod +x CastMeNow.PlayerAgent
./CastMeNow.PlayerAgent --controller http://192.168.2.3:5080
```

Replace the address with the Windows controller's LAN address. The agent registers the machine and opens a full-screen browser on the display. It uses Edge on Windows and Chromium or Chrome on Linux. Use `--browser <path>` to choose a Chromium-based browser and `--no-browser` to skip automatic launch. The local player page is `http://127.0.0.1:5081/player/`. Change the local port with `--port <number>`.

The controller can show the computer name, operating system, last playback version, and browser-reported screen and viewport dimensions. Browser dimensions are CSS pixels, with the display scale reported separately. The agent also reports the primary monitor's OS-reported name and active signal size in pixels when available. On Linux this uses the current X11 mode timing on an EDID-backed RandR output. A Wayland session can still report the EDID name when the kernel exposes exactly one enabled, connected output. The browser measurements remain available when the OS data is unavailable.

Set each device to landscape or 90° clockwise in the controller. The agent saves that setting locally and rotates the playback canvas without downloading the current loop again or changing the operating system’s display settings. Photos and videos keep their original proportions. Announcements, photos, and MP4 clips follow the published order. Clips play through with sound muted.

Local traffic and weather slides use the country and postal code saved for the registered device. The player refreshes location information when that setting changes and stops showing data when it expires. Downloaded announcements, photos, and videos keep playing during a controller outage.

The agent holds the last fully downloaded playlist on disk. Once the first download finishes, the loop can start and keep playing during a controller outage. The default cache is in the signed-in user's application data folder. Use `--data-dir <path>` for an explicit location. Keep that folder to keep the device registration and offline copy. Stop the agent with Ctrl+C in its terminal and close its browser window.

On a managed Linux x64 player, set `--linux-update-times 07:00,17:00 --linux-update-time-zone Europe/Berlin` to check the configured controller for a newer agent at those times. Use one time for one daily check. Run the agent as an ordinary user on a trusted private network. The launcher starts the updated executable after the service restarts, with the same settings and cache. See [the Linux service setup](Linux/README.md).

On Windows, `--installed` starts the agent with the controller address saved for the signed-in user. It can also recover the address from an existing cached playlist, so a portable player with the default data folder can keep its registration and downloaded media when upgraded. An explicit `--controller` argument takes precedence.

The Windows portable ZIP checks its configured controller for newer signed ZIP releases. Keep the extracted executable in a folder your Windows account can write to. Updates replace the executable and restart it with the same arguments, cache, and device identity. To replace an older portable player manually, stop it first and launch the new executable with the same controller and cache settings.

## Build bundles

From the project root with the .NET 10 SDK:

```powershell
dotnet publish .\PlayerAgent\PlayerAgent.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnablePortableUpdates=true -p:DebugType=None -o .\PlayerAgent\dist\win-x64
dotnet publish .\PlayerAgent\PlayerAgent.csproj -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o .\PlayerAgent\dist\linux-x64
dotnet publish .\PlayerAgent\PlayerAgent.csproj -c Release -r linux-arm64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o .\PlayerAgent\dist\linux-arm64
```

For Windows, archive only `CastMeNow.PlayerAgent.exe` and this README at the root of `CastMeNow.PlayerAgent-win-x64-<version>.zip`. Stage the ZIP and the identical standalone executable, named `CastMeNow.PlayerAgent-win-x64-<version>.exe`, in `PlayerAgent/dist` for manual downloads. Use `PlayerAgent\Installer\Publish-PlayerUpdate.ps1 -ZipPath <path>` when releasing a signed automatic update.

For each Linux build, archive `CastMeNow.PlayerAgent`, this README, and `LICENSE` at the root of `PlayerAgent/dist/CastMeNow.PlayerAgent-linux-<architecture>-<version>.tar.gz`. Preserve the executable permission and use the same version in the controller’s manual download configuration. The controller’s scheduled update route selects its own release version.
