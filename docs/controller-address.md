# Controller DNS address plan

Add a controller-wide **Controller address** setting for a fully qualified DNS name or a LAN IP. Use that address for the editor and the links shown to players and installers. For example, the current port could be used at `http://castmenow.example.com:5080/`.

The network team creates the DNS record and points it to the Windows host. Cast Me Now listens on its configured local network interface and port. Keep the listener configuration separate from the address clients use. [Kestrel endpoint configuration](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/kestrel/endpoints?view=aspnetcore-10.0)

The signage network will use a separate VLAN. Firewall rules will determine which sites and client networks can reach the controller. Editor access currently requires the Windows controller host. Security and management will decide whether to allow editor access from other office PCs and what authentication or transport requirements to apply before expanding that access.

Test the configured address from the Windows host and an approved player network. Confirm that player links use the saved address and that each network gets the intended level of access.
