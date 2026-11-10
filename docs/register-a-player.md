# Register a Cast Me Now player

Open Cast Me Now on the controller and check **Settings → Controller address**. Use an address the display can reach, such as `http://192.168.1.20:5080` or `https://castmenow.example.com`. The TV or Raspberry Pi must be able to reach that address over the network. To check, open `<controller-address>/player/setup/` from the display’s browser. Windows Setup has a **Controller listeners** field for network access. See the [Windows setup guide](windows-controller-service.md#install-or-upgrade) for listener and firewall settings.

## Pair a smart TV

1. On the controller, go to **Registered Players → Pair TV**. Type the full **My TV** URL shown in the dialog into the TV browser. The URL ends in `/mytv`.
2. The TV shows a four-digit code. Enter it into **Pair TV** on the controller and select **Approve TV**. Use the current code if the TV has refreshed it.
3. Confirm the TV appears in **Registered Players** and starts the published loop. Rename it or set its group, country, and postcode there. Bookmark the same My TV address on the TV so its browser can reuse the pairing.

## Register a Raspberry Pi running Debian

Use a Raspberry Pi with a 64-bit Debian desktop and Chromium. On Raspberry Pi OS, select the **64-bit desktop** image in Raspberry Pi Imager. On an existing Debian desktop, `dpkg --print-architecture` should return `arm64`. [Raspberry Pi installation guide](https://www.raspberrypi.com/documentation/computers/getting-started.html) · [Debian on Raspberry Pi](https://wiki.debian.org/RaspberryPi)

1. Connect the display and sign in to the desktop account that will run the player. If Chromium is missing, install it with `sudo apt install chromium`.
2. Open `<controller-address>/player/setup/` on the Pi and download **Linux ARM64 for Raspberry Pi (TAR.GZ)**. Open a terminal in the download folder and run the following commands, substituting your controller address in the last line.

   ```sh
   mkdir -p "$HOME/castmenow-player"
   tar -xzf CastMeNow.PlayerAgent-linux-arm64.tar.gz -C "$HOME/castmenow-player"
   chmod +x "$HOME/castmenow-player/CastMeNow.PlayerAgent"
   "$HOME/castmenow-player/CastMeNow.PlayerAgent" --controller http://192.168.1.20:5080
   ```

3. The agent registers the Pi automatically and opens Chromium in kiosk mode. On the controller, check for the Pi’s hostname and an online status in **Registered Players**. Run the agent under the same account each time so it reuses its registration and cache.
4. To send it a specific loop, open a project and select the Pi or its group in the **Publish** destination menu. Check the display once the agent has downloaded the loop.

For browser-only playback on the Pi, use Chromium and follow the TV pairing steps above. The agent option provides offline playback after the first complete download.
