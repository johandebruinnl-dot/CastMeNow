# Planned integrations

## Template library and project picker

- [x] Add a Templates tab in Projects with browsable previews and one-click addition to the current project.
- [x] Seed the repository with existing birthdays, special events, weather, traffic, and combined weather-and-traffic templates. Keep templates separate from saved customer projects.
- [x] Define template metadata, categories, defaults, required data sources, compatibility, and a way to add more templates later.

Implemented in controller source 1.9.5. The shared native catalog currently has twelve layouts, including room calendars. New calendar playback requires Player Agent source 1.3.11; these source changes have not replaced the installed 1.9.4 release or its packages.

## Future OpenUI options

These are research candidates, not production integrations. Keep the current native Cast.meNOW! renderer for this release. Repository: [thesysdev/openui](https://github.com/thesysdev/openui) (MIT license).

- [ ] Evaluate KPI cards, charts, progress indicators and tables for operational dashboards with approved real data sources.
- [ ] Evaluate cards, grids, image galleries and carousels for signage; add unattended timing where a component only supports manual navigation.
- [ ] Evaluate buttons, tabs, selectors, forms and filters for touchscreen information kiosks.
- [ ] Evaluate maps, timers, flashcards and celebration components for regional information, countdowns, training, birthdays and events.
- [ ] Inspect calendar/date-selection components as building blocks for an agenda or room display; do not assume they provide Microsoft 365 or Google Calendar authentication or feeds.
- [ ] Pin the selected package version, retain its license, review bundle size and sandboxing, and verify offline playback, data freshness, keyboard/touch use and player compatibility before adoption.

## Microsoft 365 room-calendar template

- [x] Research Microsoft Graph access to an Exchange room mailbox calendar and compare delegated access with tenant-scoped application access. The implemented first version uses a delegated account with existing shared-calendar permissions.
- [x] Implement read-only authorization, protected token renewal/storage and source configuration.
- [x] Implement the reusable room/availability/upcoming-meetings template with timezone, recurring-event, privacy, refresh and connection-state handling.
- [ ] Connect and verify the owner's Microsoft app registration, consent, shared room access and account requirements in the target tenant. No real tenant connection was made during fixture testing.
- [ ] Evaluate tenant-scoped application access if an unattended deployment cannot use the implemented delegated connection.

Microsoft Graph supports calendar views and application access. Exchange application RBAC can scope an application's access to selected mailboxes. These are the initial options to evaluate for unattended room-calendar playback. [Calendar views](https://learn.microsoft.com/en-us/graph/api/user-list-calendarview), [Exchange application RBAC](https://learn.microsoft.com/en-us/exchange/permissions-exo/application-rbac).

## Google Calendar room-calendar template

- [x] Investigate personal Google Calendar and Google Workspace room/resource calendars using the Calendar API, rather than Gmail mailbox access.
- [x] Implement user-authorized OAuth with the read-only Calendar events scope, protected refresh tokens and local disconnect handling.
- [x] Reuse the room/availability/upcoming-meetings template with recurring instances, timezones, all-day exclusive ends, private-event redaction, expiry and disconnected states.
- [ ] Connect and verify the owner's Google OAuth application, allowed users/consent status and target calendar sharing. No real Google account was connected during fixture testing.
- [ ] Evaluate service-account/domain-wide delegation only if a later Workspace deployment requires it.

Initial references: [Calendar events API](https://developers.google.com/workspace/calendar/api/v3/reference/events/list), [Calendar sharing](https://developers.google.com/workspace/calendar/api/concepts/sharing), [Google Workspace rooms and resources](https://developers.google.com/workspace/calendar/api/concepts/domain), [Calendar authorization scopes](https://developers.google.com/workspace/calendar/api/auth).
