# Cast Me Now

Cast Me Now hosts a controller on Windows and distributes one shared loop to browser players and installed Windows or Linux agents. Keep a separate project for each cycle and choose which saved project to publish.

## Run on Windows

From the project folder, run this with the .NET 10 SDK. If the SDK is portable, use the full path to its `dotnet.exe`.

```powershell
dotnet run --no-launch-profile
```

1. Open [the controller](http://127.0.0.1:5080/). Select an existing project or choose **New** under **Projects**.
2. Use **Add media** to preview a file and choose where it goes in the loop. Photos can be PNG, JPEG, GIF, or WebP up to 5 MiB. MP4 clips up to 100 MiB play to the end.
3. Use **Add announcement** for text slides. Select any item to see its **Slide preview** and settings, including the optional image background for announcements. Use **Move up** and **Move down** to adjust the order.
4. Choose **Save project** to keep your edits or **Publish to all devices** to make the project the active loop. **Open TV player** shows the published loop. Players check for a new version about every five seconds.

## Open the player on the mini PC

Connect the mini PC and Windows host to the same trusted network. Stop the local-only run and start the controller with both loopback and the Windows host’s LAN address. Replace `192.168.2.3` with the Windows host’s current LAN address if it differs.

```powershell
dotnet run --no-launch-profile -- --urls 'http://127.0.0.1:5080;http://192.168.2.3:5080'
```

Open [Player Setup](http://192.168.2.3:5080/player/setup/) on the mini PC. Windows offers the [player MSI](PlayerAgent/Installer/README.md) and a portable ZIP. For the ZIP or Linux archive, follow the [player agent guide](PlayerAgent/README.md) with the controller address shown on the setup page. The player downloads the complete loop before switching and can load its saved loop after restarting offline.

Once an agent checks in, select it under **Registered players** to set its friendly name, country, postal code, and notes. The controller shows check-in status, the reported display size, and the version the agent has loaded. All players in this pilot receive the same published loop.

The display details show the player's connection IP, its reported display name, and its active resolution when the operating system supplies them. Older agents can still show a browser-based estimate. Use **Rotation** to turn the player picture 90° clockwise on a portrait-mounted display. The setting takes effect independently of publishing a new loop.

The controller editor opens on the Windows host. The player endpoints serve the published loop on the trusted network. A Windows firewall policy or isolated guest Wi-Fi can prevent a second device from connecting.

Saved projects, published state, uploaded media, and device settings are stored under `App_Data`. The browser-only player needs the controller to be reachable when it opens. The installed agent stores its own downloaded media and device identity.

The `releases` folder holds versioned controller builds. Each published build runs from its own folder and can use the shared controller data via the `CASTMENOW_DATA_DIR` setting.

## Local traffic and weather

Choose **Add Traffic & Weather** in a project to put the two slides at the end. Set the country and postal code for each player under **Registered players**. Agents that support local slides refresh their location when those settings change.

The controller resolves postcodes locally using the [GeoNames postal code files](https://download.geonames.org/export/zip/). Place `BE.zip`, `FR.zip`, and `NL_full.csv.zip` in the controller data folder under `PostalCodes`.

Set these configuration values on the Windows controller host before starting the controller. The controller also reads `feed-settings.json` from its data directory. Environment settings take precedence.

| Setting | Purpose |
|---|---|
| `LocalizedFeeds__MetNorway__Contact` | Operator email or HTTPS contact page for [MET Norway Locationforecast](https://api.met.no/weatherapi/locationforecast/2.0/documentation). |
| `LocalizedFeeds__Ndw__Enabled` | Set to `true` for no-key Dutch traffic incidents from [NDW open data](https://opendata.ndw.nu/). |
| `LocalizedFeeds__TomTom__Enabled` | Set to `true` after confirming [TomTom terms](https://docs.tomtom.com/legal/terms-and-conditions) for the intended display use. |
| `LocalizedFeeds__TomTom__ApiKey` | API key for the enabled TomTom account. |

Slides show the resolved location and mark unavailable feeds as unavailable. Forecasts carry MET Norway attribution. Traffic results are fetched for display and kept out of downloaded playlist files.

For Dutch road numbers and approximate kilometer markers, place the DBF tables from the [NDW VILD downloads](https://opendata.ndw.nu/) in the data directory under `Vild`. Keep the table version in each filename, such as `VILD6.14.A.dbf`. The controller only uses a table when its version matches the incident reference.
