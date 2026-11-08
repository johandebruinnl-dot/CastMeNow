# Windows screen saver plan

Package a Cast Me Now Windows screen saver as a `.scr` executable. When Windows starts it after the configured idle period, it opens the published loop fullscreen using the controller DNS address. The workstation needs firewall access to the player endpoints.

Pilot on one managed workstation. Deploy the file locally through the approved software deployment method, then use Group Policy to select it and set the idle timeout and sign-in-on-resume behavior. Confirm the supported Windows versions, runtime dependencies, and signing requirements during the pilot. [Microsoft screen saver policy settings](https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-admx-controlpaneldisplay)

Verify that the preview works, the loop starts on idle, input exits cleanly, and Windows enforces the managed lock policy. Test playback when the controller is reachable and the behavior when it is unavailable before wider deployment.
