# Calendar integration regression checks

Run with the .NET 10 SDK from the repository root:

```text
dotnet run --project tests/CalendarIntegration.Tests/CalendarIntegration.Tests.csproj
```

The console harness exits unsuccessfully on a failed check. It uses synthetic calendar events, an in-memory HTTP provider and temporary protected state; it never signs in to a real account or contacts Microsoft or Google. Checks cover OAuth browser correlation, one-use state, PKCE, expiry, concurrent refresh, secret redaction, event privacy, Google all-day exclusive ends across daylight-saving changes, Microsoft expanded event windows, cancelled/free/tentative events, incomplete or untrusted pagination, malformed feeds, source deletion, disconnect and protected-state reload. Windows runs also verify the production DPAPI key protection and credential reload.

The test project links the actual calendar implementation and is excluded from the controller's shipped files. Temporary test state contains fixture credentials only.
