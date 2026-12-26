# Privacy

IronLock is a local focus locker. It does not create an account, send telemetry, or upload information from this computer.

## What stays on the computer

- Lock profiles, schedules, daily limits and lock history in `%ProgramData%\IronLock`
- Focus and Break timer sessions that you start in `%LocalAppData%\IronLock\activity.db`
- Theme and first-run preference files in `%LocalAppData%\IronLock`

## What IronLock does not keep

- No log of the apps you open
- No log of the websites you visit
- No page titles, full URLs, screenshots or keystrokes
- No advertising or analytics identifiers

## What a lock must observe

While a lock or daily limit is active, the service inspects running processes that belong to the signed-in user so it can close matching apps. The tray may read the current browser address bar to close a blocked tab or to count a daily limit. Those checks stay on the computer and are not stored as a usage history.

## Uninstall

Uninstall from Windows Installed apps. That stops the service and restores IronLock-managed hosts and browser policy entries. Timer files remain until you delete `%LocalAppData%\IronLock`.
