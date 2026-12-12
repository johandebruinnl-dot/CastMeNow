# Cast.meNOW! 1.9.5 review build

This review build adds the Projects template library and room calendars, with Player Agent 1.3.11. It has not replaced the installed controller 1.9.4, player 1.3.10 or existing marketing deployments.

## Templates

Projects now has **Loop editor** and **Templates** tabs. The library offers search, categories, layout previews and an explicit **Add to project** action. It includes existing announcements, birthdays, special events, employee introductions, weather, traffic, combined weather/traffic and webpage layouts, plus the room-calendar template. Browsing does not modify a saved project. The existing Add template chooser shares the same catalog and draft factory.

## Room calendars

Settings supports Microsoft 365 and Google Calendar application configuration, delegated read-only sign-in and multiple named room sources. Projects reference a source ID; provider credentials and tokens remain encrypted on the Windows controller. Meeting titles are hidden by default, private reservations are redacted, and attendees/descriptions are not sent to players.

The shared room display handles availability boundaries, overlapping reservations, all-day events, source timezones, freshness and connection failures. Calendar data is live and is not written into the native playback cache. Offline exports show a connection notice. Browser and paired-TV support is explicit; installed players need source version 1.3.11, with update notices for older clients.

See [room-calendar.md](room-calendar.md) for registration, permissions, callback addresses, data protection and connection steps. Live provider sign-in still requires the owner's app registrations, account access and any tenant approval. Synthetic fixture validation cannot substitute for that tenant-specific check.

## Validation

Controller and Player Agent builds pass with no warnings or errors. The retained calendar integration harness covers 51 OAuth, privacy, encryption, refresh, pagination and event-time checks. Isolated browser checks cover the actual template/source save and publish workflow, older-player behavior, scoped publications, disconnected states, preview cleanup, desktop/mobile layouts and Eltra styling. Actual PDF, PowerPoint and MP4 exports show the connection notice without any meeting values. The renderer and native-cache checks cover meeting boundaries, expiry, private titles, offline behavior and persistence without agenda values. A separate actual API smoke check covers local-operator restrictions, callback correlation, credential redaction and publication scope.

Run the backend regression checks with `dotnet run --project tests/CalendarIntegration.Tests/CalendarIntegration.Tests.csproj`. They use synthetic accounts and a mock HTTP transport, not real provider credentials.
