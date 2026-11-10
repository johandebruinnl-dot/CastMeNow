# Scheduled Linux player updates

The player can check its configured controller for a newer Linux x64 agent once or twice per day. The schedule is part of the agent’s startup settings. It uses the Linux download from that controller, so enable it on a private network you trust.

The example below assumes the system service is `castmenow-player.service`, it runs as `castme`, and `/etc/default/castmenow-player` sets `CONTROLLER_URL`. Keep a complete working installation at `/opt/castmenow/player/` for the launcher to use when no update has started successfully. The installed agent must support scheduled updates.

```sh
sudo install -D -m 0755 castmenow-player-launch /opt/castmenow/bin/castmenow-player-launch
sudo install -D -m 0644 castmenow-player.service.d/10-current-release.conf /etc/systemd/system/castmenow-player.service.d/10-current-release.conf
sudo systemctl daemon-reload
sudo systemctl restart castmenow-player.service
```

The example checks at 07:00 and 17:00 in `Europe/Berlin`. Edit `--linux-update-times` to choose one or two `HH:mm` times. Set `--linux-update-time-zone` to the desired IANA time zone, or omit it to use the system time zone.

The player stages the newer executable in its own home directory, then exits so the service can start the new version. The launcher retains the previous executable until the new version starts. The controller address, player identity, and playback cache use their existing locations.
