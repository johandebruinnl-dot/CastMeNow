# My TV pairing

Give a smart TV browser its own Cast Me Now player record, so the screen can use the same name, country, and postcode each time it opens the player.

## Pair a TV

1. Open the controller's `/mytv` address in the TV browser. **Registered players → Open My TV** shows the link to use. An unpaired browser displays a four-digit code.
2. On the Windows controller, choose **Registered players → Pair TV**, enter the code, and select **Approve TV**. A code can be used once and expires after five minutes. My TV displays a new code if the current one expires.
3. The TV starts the published loop within a few seconds and appears under **Registered players**. Select it to see the connecting IP and playback status. Set its friendly name, country, and postcode, then choose **Save player settings**.
4. Bookmark `/mytv` or add it to the TV Home screen. The next visit resumes the same player with its saved language, weather, and traffic settings.

## Remember the connection

The controller issues a separate random credential after pairing and saves it in a persistent browser cookie for playlist, local feed, and playback check-ins. The connecting IP can change while the saved settings stay with the same player. Use the same controller hostname or IP when reopening the shortcut. Clearing cookies or switching from an IP address to a DNS name can require a new pairing.

## First test on the Hisense

- Open `/mytv`, enter the displayed code on Windows, and confirm the TV starts the loop as a distinct registered player with the correct connecting IP.
- Set the name, country, and postcode. Confirm the TV shows the expected language, weather, and traffic.
- Power the TV off and back on, then reopen its Home shortcut. Confirm the same player entry and settings are reused. Check automatic reopening separately.
- Test two pending TVs and an expired code to confirm approval applies only to the intended screen.
