# Cast.meNOW! 1.9.4

Controller 1.9.4 and manual player agent 1.3.10 add the combined Weather & traffic template and a MeNOW-branded Windows installer.

## Changes

- Add **Weather & traffic** through **Add template**, set its duration, and select a configured registered player to preview that player's live feeds before publishing.
- The combined display uses the existing weather and traffic services, player location, Dutch or English labels, three forecast-day buttons, source attribution and expiry checks. Forecast selection survives refreshes.
- Older players receive an update message for this template. Browser, paired TV and installed players advertise their support explicitly.
- PDF, PowerPoint, MP4 and screen-saver exports show a connection notice for the combined template instead of capturing stale live readings.
- The installer uses the approved Cast.meNOW! logo and family palette. Its fields scroll on smaller displays while status and actions remain visible. Existing upgrade defaults and optional settings remain available.

## Existing 1.9.3 capabilities

MeNOW remains the controller's default appearance; Eltra is a switchable appearance. Webpage slides rotate HTTP(S) addresses or imported, self-contained HTML. External sites must allow framing; online pages require connectivity. Imported HTML is sandboxed and may be cached by installed players.

## Validation

Controller and native-player builds, backend compatibility and cache checks passed. Browser checks covered template creation, live preview device/language changes, forecast selection, expiry cleanup, save, publish, fullscreen, normal and paired-TV capability requests, and actual PDF/PowerPoint/MP4 output. The shared display was checked at landscape, portrait and narrow sizes. Installer layout was checked offscreen at standard and high DPI with a small VM working area.

## Planned work

The project template repository, further OpenUI component adoption, and Microsoft 365 / Google Calendar room-calendar integrations remain in [TODO.md](../TODO.md). The combined template is a native Cast.meNOW! implementation of the approved concept; this release does not add the OpenUI runtime or calendar connections.
