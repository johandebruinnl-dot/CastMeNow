# Planned integrations

## Template library and project picker

- [ ] Add a Templates tab in Projects with browsable previews and one-click addition to the current project.
- [ ] Seed the repository with existing birthdays, special events, weather, traffic, and combined weather-and-traffic templates. Keep templates separate from saved customer projects.
- [ ] Define template metadata, categories, defaults, required data sources, compatibility, and a way to add more templates later.

## Future OpenUI options

These are research candidates, not production integrations. Keep the current native Cast.meNOW! renderer for this release. Repository: [thesysdev/openui](https://github.com/thesysdev/openui) (MIT license).

- [ ] Evaluate KPI cards, charts, progress indicators and tables for operational dashboards with approved real data sources.
- [ ] Evaluate cards, grids, image galleries and carousels for signage; add unattended timing where a component only supports manual navigation.
- [ ] Evaluate buttons, tabs, selectors, forms and filters for touchscreen information kiosks.
- [ ] Evaluate maps, timers, flashcards and celebration components for regional information, countdowns, training, birthdays and events.
- [ ] Inspect calendar/date-selection components as building blocks for an agenda or room display; do not assume they provide Microsoft 365 or Google Calendar authentication or feeds.
- [ ] Pin the selected package version, retain its license, review bundle size and sandboxing, and verify offline playback, data freshness, keyboard/touch use and player compatibility before adoption.

## Microsoft 365 room-calendar template

- [ ] Research Microsoft Graph access to an Exchange room mailbox calendar and compare a delegated Microsoft 365 account with tenant-approved application access scoped to the required rooms.
- [ ] Confirm tenant consent, mailbox permissions, authentication renewal, and any account or licensing requirements for the chosen approach.
- [ ] Design a reusable template showing the room, current availability, and upcoming meetings, with timezone, recurring-event, privacy, refresh, and connection-state handling.

Microsoft Graph supports calendar views and application access. Exchange application RBAC can scope an application's access to selected mailboxes. These are the initial options to evaluate for unattended room-calendar playback. [Calendar views](https://learn.microsoft.com/en-us/graph/api/user-list-calendarview), [Exchange application RBAC](https://learn.microsoft.com/en-us/exchange/permissions-exo/application-rbac).

## Google Calendar room-calendar template

- [ ] Investigate personal Google Calendar and Google Workspace room/resource calendars using the Calendar API, rather than Gmail mailbox access.
- [ ] Compare user-authorized OAuth with a calendar shared to an application identity; assess administrator-approved domain-wide delegation only where the Workspace setup requires it.
- [ ] Use the minimum read-only permissions and confirm calendar sharing, admin restrictions, token renewal, revocation and securely stored credentials.
- [ ] Reuse the room/availability/upcoming-meetings template design with recurring events, timezones, private-event redaction, refresh, expiry and disconnected states.

Initial references: [Calendar events API](https://developers.google.com/workspace/calendar/api/v3/reference/events/list), [Calendar sharing](https://developers.google.com/workspace/calendar/api/concepts/sharing), [Google Workspace rooms and resources](https://developers.google.com/workspace/calendar/api/concepts/domain), [Calendar authorization scopes](https://developers.google.com/workspace/calendar/api/auth).
