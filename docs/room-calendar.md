# Room calendars

The Room calendar template displays availability and upcoming reservations from Microsoft 365 or Google Calendar. Calendar connections belong to the controller; projects store only the selected source ID. A room mailbox does not need its own interactive sign-in. Connect an account that already has permission to read the room's calendar.

## Configure a connection

Open the controller on its Windows host and go to **Settings → Calendar connections**. Register an OAuth web application with the chosen provider, then enter its client ID, client secret and exact callback address. Use the callback address shown in the controller; the address registered with the provider must match it exactly. HTTP callbacks are allowed only on loopback addresses. A normal installation can use `http://localhost:5080`; retain a custom port when one is configured.

Save the configuration and choose **Connect**. Complete the provider's sign-in and consent in the browser. Account and tenant policies can require administrator consent. Cast.meNOW! does not grant mailbox permissions or change tenant policies.

### Microsoft 365

Register a web application in Microsoft Entra ID. Use delegated, read-only `Calendars.Read.Shared` access with `offline_access` so the signed-in account can read a room calendar shared with it and renew the connection. Enter the tenant ID, application client ID and client secret. The room must already be shared with the signed-in account. Use the room mailbox's email address as the calendar identifier, or `me` for the connected account's default calendar. Teams sign-in is not required.

References: [Microsoft authorization-code flow](https://learn.microsoft.com/en-us/entra/identity-platform/v2-oauth2-auth-code-flow), [shared calendar access](https://learn.microsoft.com/en-us/exchange/sharing/manage-calendar-delegate-access), [calendar views](https://learn.microsoft.com/en-us/graph/api/user-list-calendarview).

### Google Calendar

Enable the Google Calendar API in a Google Cloud project and create an OAuth web client. Configure its consent screen and allowed users according to the project's publishing status. Use the read-only Calendar events scope, not Gmail access. The connected Google account must already have permission to read the chosen calendar. For a Workspace meeting room, use its resource calendar ID; for a personal calendar, use its calendar ID or `primary`.

References: [Google web-server authorization](https://developers.google.com/identity/protocols/oauth2/web-server), [calendar sharing](https://developers.google.com/workspace/calendar/api/concepts/sharing), [rooms and resources](https://developers.google.com/workspace/calendar/api/concepts/domain), [events API](https://developers.google.com/workspace/calendar/api/v3/reference/events/list).

## Add a calendar source and slide

Add a source with the provider, room name, calendar identifier and display timezone. Meeting titles are hidden by default. Private reservations remain redacted even when titles are enabled. Attendees, organizers and meeting descriptions are not sent to players.

In **Projects → Templates**, choose **Room calendar**, add it to the project and select the source in its slide settings. Preview the source before publishing. The slide uses the configured timezone, handles recurring event instances and all-day bookings, and shows connection or expiry states when current information is unavailable.

Calendar data is live. Installed players do not save agenda responses for offline playback. PDF, PowerPoint, MP4 and Windows screen-saver exports show a connection notice instead of meeting information. Older players receive an update message for this slide.

## Credentials and moving the controller

OAuth credentials and tokens are stored encrypted on the Windows controller, protected by Windows DPAPI through ASP.NET Data Protection. They are never included in a project, player loop or agenda response. Calendar source definitions share this encrypted store. The standard controller backup does not export that store or its encryption keys: after moving to a fresh Windows account or machine, recreate the connections and room sources, then select the new sources in your slides. Keep the existing data folder, key folder and service account during an in-place upgrade. A protected store that cannot be opened is kept intact; recover the original Windows account and key folder before changing it.

**Disconnect** removes the locally saved authorization. The account owner can also revoke the application's access through Microsoft or Google. External administrator consent, account access and real-provider connectivity must be verified for the target tenant before deployment.
