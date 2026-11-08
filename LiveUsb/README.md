# Build the Cast Me Now live USB image

The build adds the Cast Me Now player and Chromium to Debian Live Xfce for x86-64 PCs. GRUB starts the live system after five seconds. The Xfce session waits for the configured controller and starts the player in fullscreen.

Use a Debian 13 x86-64 build machine or disposable VM with a .NET 10 SDK and at least 30 GiB free in the output directory. The image build uses a private mount namespace and root privileges to install the Debian packages into the extracted filesystem. It writes an ISO file. Use Rufus in **DD Image mode** separately to write it to the intended USB stick.

Install the remastering tools on the Debian build machine:

```sh
sudo apt-get install xorriso squashfs-tools e2fsprogs util-linux
```

Download the **Debian 13 Live Xfce amd64** ISO and its signed checksum list. Verify the signature and the ISO before building. The tested base was Debian 13.7. [Debian Live downloads](https://www.debian.org/CD/live/) · [Debian image verification](https://www.debian.org/CD/verify)

From the repository root, publish and archive the Linux player. The archive contains only the executable.

```sh
dotnet publish PlayerAgent/PlayerAgent.csproj -c Release -r linux-x64 \
    --self-contained true -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None \
    -o PlayerAgent/dist/live-linux-x64
tar -czf PlayerAgent/dist/live-agent.tar.gz -C PlayerAgent/dist/live-linux-x64 CastMeNow.PlayerAgent
sha256sum PlayerAgent/dist/live-agent.tar.gz
```

Build with the Debian ISO's verified SHA-512, the trusted agent archive's SHA-256, and the controller's reachable LAN origin. Replace the example values with your own. The output file must be new.

```sh
sudo bash LiveUsb/build.sh \
    /path/to/debian-live-xfce.iso VERIFIED_ISO_SHA512 \
    PlayerAgent/dist/live-agent.tar.gz VERIFIED_AGENT_SHA256 \
    http://controller.example:5080 /path/to/cast-me-now-live.iso
```

The build prints the final ISO's SHA-256. Chromium and its dependencies come from the Debian package repositories at build time, so builds made at different times may have different hashes.

## Player identity

The image includes a 64 MiB ext4 settings partition. At boot the mount service selects that partition on the removable USB that supplied the running live image. The launcher creates `settings/cast.ini` on first boot and reuses its player ID on subsequent boots. The controller stores the friendly name, location, and other settings against that ID. The media cache lives in the Debian live session. A complete DD rewrite replaces the settings partition, and copying a used stick also copies its player ID. Start from a fresh image for each new player.
