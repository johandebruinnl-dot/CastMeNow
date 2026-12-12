# Cast Me Now

Cast Me Now hosts a controller on Windows and distributes one shared loop to browser players and installed Windows or Linux agents. Keep a separate project for each cycle and choose which saved project to publish.

The controller source is version 1.9.5, with Player Agent 1.3.11 for room-calendar playback. This is a review build; deployment and live calendar connection setup are separate steps. Automatic update feeds have their own release process.

## Run on Windows

Run `CastMeNow.Setup.exe` to install the controller on Windows x64 and open the editor. After installation, choose **Cast Me Now** from Start. To stop it deliberately, use **Settings → Controller service → Shut down controller** in the editor. Open **Cast Me Now** from Start again to resume. See the [Windows installation guide](docs/windows-controller-service.md) for setup and upgrades.

To run from source, use the .NET 10 SDK from the project folder. If the SDK is portable, use the full path to its `dotnet.exe`.

```powershell
dotnet run --no-launch-profile
```

1. Open [the controller](http://127.0.0.1:5080/). Select an existing project or choose **New** under **Projects**.
2. Use **Add media** to preview a file and choose where it goes in the loop. Photos can be PNG, JPEG, GIF, or WebP up to 5 MiB. MP4 clips up to 100 MiB play to the end.
3. Use **Add template** and choose a layout. The branded layouts include the company logos and homepage imagery. In **Slide settings**, edit the copy, timing, image, and text placement and size. Use **Move up** and **Move down** to adjust the order.
4. Choose **Save project** to keep your edits or **Publish to all devices** to make the project the active loop. **Open TV player** shows the published loop. Players check for a new version about every five seconds.

Choose a group or a single player in the publish destination menu to send the project to those displays. Create groups and assign each player to a group under **Registered Players**. If a player has both a group and an individual publication, it shows the most recent one. Publishing to **All devices** resets the individual and group publications.

On a Birthday slide, enter names and recurring dates as month and day. The player shows the current month using its local date. Choose the highlight color, text size, table position, brand, and optional image. On the birthday itself, the player highlights the name and plays a short confetti and balloon animation.

**Eltra Welcome** adds an editable opener to the start of the project. The default background is a muted motion loop with Eltra's circuit artwork.

Press Enter in the announcement title to add a line break. **Hide the Announcement label** hides the label and its accent rule for that slide.

Choose **Event** to add a date, time, location, and description. **New Employee** places a portrait beside the story. Choose the portrait side and crop, and turn on scrolling for stories that extend beyond the screen. The player gives a scrolling story time to finish before moving on.

Set the Event details or employee story to 90–175% of the default size. Installed players need agent 1.3.1 for these size controls.

In **Slide settings**, open the color picker beside the text size to choose a palette color or a custom color. Date, time, and location share a color on Event slides. Birthday list color applies to the names and dates. **Use default** restores the template’s color for that field. Browser and paired-TV players load the colors from the controller. Installed Windows and Linux players need Player Agent 1.3.7 or later to display the colors.

Use **Copy project** and enter a unique name to open an independently editable copy of the selected saved project, including its slide settings and entire media library. Save any draft changes before copying if you want them included.

Use **Delete project** to remove the selected saved project after confirming. Publish a different project before deleting the one currently on air.

In **Registered Players**, select a retired device and choose **Remove player**. This also unpairs a TV. An installed agent can register again if it reconnects.

Use **Export project** to save the current draft as a widescreen PDF, PowerPoint, MP4, or Windows screen saver. Edge and Chrome can open a Save As dialog when you use the local controller address. MP4 export requires a browser with H.264 encoding support. It plays one pass through the slides, including muted video and animations. PDF and PowerPoint use still frames. Traffic and weather show informational slides because their live data depends on the player’s location.

Under **Settings → Controller appearance**, choose the default **MeNOW family** branding or the original **Eltra** controller appearance. The browser remembers the choice. Eltra also offers the daylight/dark switch next to **Open TV player**.

Open the **Templates** tab within Projects to browse the template library, search or filter layouts, and preview them before adding one to the current project. **Add to project** creates a new draft slide; save or publish when ready. The existing **Add template** dialog uses the same catalog. Birthdays, special events, employee introductions, announcements, weather, traffic, webpages and room calendars are included.

The **Room calendar** template shows availability and upcoming reservations from Microsoft 365 or Google Calendar. Configure a read-only account connection and room sources under **Settings → Calendar connections**, then choose the source in the slide settings. Meeting titles are hidden by default; private reservations remain redacted. Calendar data is never saved for offline playback or captured in exports. Installed players require agent 1.3.11. The connection needs your provider application registration and account permissions before live use; see the [room calendar guide](docs/room-calendar.md).

Choose **Add webpage** to rotate an HTTP(S) website or intranet address in the loop. Each page fills the player stage for 2–60 seconds. The website must permit embedded display. **Choose local HTML** imports a self-contained UTF-8 `.html` or `.htm` file up to 5 MiB. Include images, styles, and scripts in the file for offline playback. Native webpage playback requires agent 1.3.9. PDF, PowerPoint, MP4, and screen saver exports show page references.

Refresh a browser player after upgrading the controller to load the new layouts. Installed players need agent 1.3.0 for the Event and New Employee layouts, or 1.2.5 for animated birthdays and custom text placement. Earlier versions receive slides they don't support as text announcements.

## Open the player on the mini PC

Connect the mini PC and Windows host to the same trusted network. Stop the local-only run and start the controller with both loopback and the Windows host’s LAN address. Replace the example address `192.168.1.20` with the Windows host’s LAN address.

```powershell
dotnet run --no-launch-profile -- --urls 'http://127.0.0.1:5080;http://192.168.1.20:5080'
```

Open `/player/setup/` at the controller’s LAN address on the mini PC. Windows offers the [player MSI](PlayerAgent/Installer/README.md) and a portable ZIP. For the ZIP or Linux archive, follow the [player agent guide](PlayerAgent/README.md) with the controller address shown on the setup page. Agents installed on a regular desktop download the complete loop before switching and can load their saved loop after restarting offline.

Once an agent checks in, select it under **Registered players** to set its friendly name, country, postal code, and notes. The controller shows check-in status, the reported display size, and the version the agent has loaded. All players in this pilot receive the same published loop.

The display details show the player's connection IP, its reported display name, and its active resolution when the operating system supplies them. Older agents can still show a browser-based estimate. Use **Rotation** to turn the player picture 90° clockwise on a portrait-mounted display. The setting takes effect independently of publishing a new loop.

The controller editor opens on the Windows host. The player endpoints serve the published loop on the trusted network. A Windows firewall policy or isolated guest Wi-Fi can prevent a second device from connecting.

Saved projects, published state, uploaded media, and device settings are stored under `App_Data`. The browser-only player needs the controller to be reachable when it opens. The installed agent stores its own downloaded media and device identity.

The repository contains the source and setup guides. Versioned controller builds and live USB images are generated separately under `releases/`. Each controller build runs from its own folder and can use the shared controller data via `CASTMENOW_DATA_DIR`.

## Boot the GMKtec NucBox G5 from USB

Use the Debian 13.7 Live x64 image with player agent 1.2.3. The image uses a configured controller LAN address and port. Start the controller at that address and connect the G5 to the trusted network by Ethernet. See the [live USB build guide](LiveUsb/README.md) to build an image for another controller address.

1. In Rufus, select the USB stick and the live image. Check the selected drive before clicking **Start** because writing the image erases it. Choose **Write in DD Image mode** when prompted and wait for Rufus to finish. DD mode writes the settings partition along with the boot image.
2. Insert the stick in the G5. Press **F7** at startup to open the one-time boot menu and select the USB’s **UEFI** entry. The five-second GRUB countdown starts Debian Live, and Cast Me Now opens full-screen when it reaches the controller.
3. Select the new entry under **Registered players** on the Windows controller. Set the friendly name, country, and postal code once for that stick.

The first boot from a freshly written stick creates a device ID in `cast.ini` on its writable settings partition. The controller keeps the player’s settings under that ID, so the same stick registers as the same player after reboot. The media cache lasts for the current live session. After a reboot the player needs to reach the controller and download the loop again.

Publishing a project updates the loop on the running player automatically. To update the live USB’s player software, write a new live image. A full rewrite also resets the settings partition, so the next boot creates a new ID and needs the one-time player setup again.

## Local traffic and weather

Choose **Add Traffic & Weather** in a project to put the two slides at the end. Set the country and postal code for each player under **Registered players**. Supported agents pick up player setting changes without republishing the loop.

Choose **Add template → Weather & traffic** for the combined dashboard. It shows live weather, nearby traffic incidents, and three selectable forecast days using each player's location. **Preview player** selects the live location shown in the editor. Rain is shown in millimeters, and traffic delay minutes appear when supplied by the feed. Native playback requires agent 1.3.10. Exports show a connection notice for the live dashboard.

Players with **Country** set to **Netherlands (NL)** show Dutch player text, weather labels and formats, and NDW traffic descriptions. Other country settings use English. The optional TomTom feed requests Dutch for Netherlands players and may fall back to English for a report without a translation. Authored announcements and uploaded media display as supplied.

The controller resolves postcodes locally using the [GeoNames postal code files](https://download.geonames.org/export/zip/). Place `BE.zip`, `FR.zip`, and `NL_full.csv.zip` in the controller data folder under `PostalCodes`.

Set these configuration values on the Windows controller host before starting the controller. The controller also reads `feed-settings.json` from its data directory. Environment settings take precedence.

| Setting | Purpose |
|---|---|
| `LocalizedFeeds__MetNorway__Contact` | Operator email or HTTPS contact page for [MET Norway Locationforecast](https://api.met.no/weatherapi/locationforecast/2.0/documentation). |
| `LocalizedFeeds__Ndw__Enabled` | Set to `true` for no-key Dutch traffic incidents from [NDW open data](https://opendata.ndw.nu/). |
| `LocalizedFeeds__TomTom__Enabled` | Set to `true` after confirming [TomTom terms](https://docs.tomtom.com/legal/terms-and-conditions) for the intended display use. |
| `LocalizedFeeds__TomTom__ApiKey` | API key for the enabled TomTom account. |

The weather slide shows the current temperature and a large condition icon, followed by up to six hours of forecast and a five-day outlook when available. Current and hourly temperatures drop decimal digits. Forecasts carry MET Norway attribution.

An amber warning triangle marks each reported traffic incident. The player measures feed freshness from the controller’s time and the elapsed time since its request. Both slides show the resolved location and indicate when data is unavailable. Traffic results are fetched for display separately from downloaded playlists.

Traffic and Weather use subdued backgrounds of Rotterdam's Erasmus Bridge and the Dutch polders. Installed agents need version 1.3.8 or later to show these backgrounds.

For Dutch road numbers, named exits or junctions, and approximate kilometer markers, place the DBF tables from the [NDW VILD downloads](https://opendata.ndw.nu/) in the data directory under `Vild`. Keep the table version in each filename, such as `VILD6.14.A.dbf`. The controller shows details when they can be resolved from a table that matches the incident reference.

For an NDW incident supplied only as a line of coordinates, the controller can match the line to a road section in the free [PDOK National Roads Database](https://api.pdok.nl/rws/nationaal-wegenbestand-wegen/ogc/v1). Matched road labels say **geschat** (estimated). A kilometer range requires hectometer points that bracket the incident on the matched carriageway. When the road match is ambiguous or PDOK is unavailable, the slide shows the distance from the player's configured location.

## Pilot setup guides

- [My TV activation](docs/my-tv-pairing.md)
- [Controller DNS address](docs/controller-address.md)
- [Windows controller service](docs/windows-controller-service.md)
- [Windows screen saver](docs/windows-screen-saver.md)
- [Microsoft 365 and Google room calendars](docs/room-calendar.md)
- [Register a smart TV or a Debian Raspberry Pi](docs/register-a-player.md)

## License

Cast Me Now’s original code and documentation are available under the [MIT License](LICENSE). Bundled dependencies retain their own licenses. Eltra and Van Wees logos, imagery, and branded media under `wwwroot/player/brands` are subject to their respective owners’ terms.
