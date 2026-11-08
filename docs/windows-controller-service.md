# Windows controller service plan

Package the Cast Me Now controller as a Windows executable with its runtime and web assets. Install it as an automatically started Windows service so playback is available after the host boots, before anyone signs in. Provide an **Open Cast Me Now** shortcut for the browser editor. Authorized administrators can start, stop, or restart the controller through Windows Services. [Microsoft guide to hosting ASP.NET Core as a Windows service](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/windows-service?view=aspnetcore-10.0)

Use a dedicated service identity with access to the configured controller data folder. Preserve published playlists, projects, media, player settings, and controller network configuration during installation and upgrades. Stop the existing controller before bringing up the service against the same data and port.

Test installation on a Windows pilot host, start and stop through Windows Services, and verify that an authorized player can fetch the published loop after a reboot without a user signing in. Verify recovery from a delayed network connection and that closing the editor leaves the service running.
