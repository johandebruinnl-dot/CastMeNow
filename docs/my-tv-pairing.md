# My TV pairing plan

Give a smart TV browser its own Cast Me Now player record, so the screen can use the same name, country, and postcode each time it opens the player.

## Pair a TV

1. Open `/mytv` in the TV browser. An unpaired browser displays a four-digit code and instructions to enter it on the Windows controller.
2. In **Registered players**, choose **Pair TV** and enter the code. Keep approval on the existing local operator interface. Give each pending request a unique code that expires after a few minutes and can be used once. Limit code entry attempts and how often the TV checks for approval.
3. After approval, create a registered browser player and start the published loop. Show its current connecting IP and playback status in the controller. Let the operator set its friendly name, country, and postcode through the existing player settings.
4. Bookmark `/mytv` or add it to the TV Home screen. On later visits, reconnect using the identity saved in that browser and apply the stored language, weather, and traffic settings.

## Remember the connection

The controller issues a separate random credential after pairing and maps it to the player record. Store the credential in a persistent cookie on the controller's origin. Use it for playlist, local feed, and playback requests. The connecting IP is useful for troubleshooting and can change independently of the saved identity. A browser that loses its saved credential can pair again. Use the same controller address when reopening the shortcut. A later move from an IP address to a DNS name may require pairing once at the new address.

## First test on the Hisense

- Open `/mytv`, enter the displayed code on Windows, and confirm the TV starts the loop as a distinct registered player with the correct connecting IP.
- Set the name, country, and postcode. Confirm the TV shows the expected language, weather, and traffic.
- Power the TV off and back on, then reopen its Home shortcut. Confirm the same player entry and settings are reused. Check automatic reopening separately.
- Test two pending TVs and an expired code to confirm approval applies only to the intended screen.
