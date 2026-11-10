# Controller address

1. Create a DNS record that points to the Windows controller’s LAN IP. Configure the controller to listen on that LAN interface and keep a loopback listener for local setup. [Kestrel endpoint configuration](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/kestrel/endpoints?view=aspnetcore-10.0)
2. On the Windows host, open the editor using its loopback address and go to **Settings**. Enter a fully qualified DNS name, LAN IP, or full HTTP(S) address under **Controller address** and save. A bare name or IP uses the scheme and port of the editor you have open. For example, `castmenow.example.com` entered from `http://127.0.0.1:5080/` becomes `http://castmenow.example.com:5080`.
3. Choose **Open editor at saved address** to verify the new address from the Windows host. Player, My TV, setup, and download links use the saved address. The player setup page also shows the address and the matching Windows MSI command.

The address is saved in `controller-settings.json` in the controller data directory. Clear the field to return to links based on the current browser address. Use the local loopback editor to correct a DNS or port configuration. Existing agents continue to use the address saved in their own setup. A My TV browser that switches to another origin may need to pair again.

Firewall rules determine which player networks can reach the controller. The editor remains available on the Windows controller host. When testing from a player network, open the saved address and verify that setup and playback are available there.
