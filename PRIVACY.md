# Privacy

IronLock is a local focus locker based on [po-azarakhsh/IronLocker](https://github.com/po-azarakhsh/IronLocker). It does not create an account, send telemetry, or upload information from this computer.

## Updates

IronLock contacts GitHub only when you click **Check for updates** or **Update IronLock** in Settings. That check reads the latest release version and, if you install, downloads the installer and its hash file. No profile, usage, or lock data is sent.

## What stays on the computer

- Lock profiles, schedules, daily limits and lock history in `%ProgramData%\IronLock`
- Focus and Break timer sessions that you start in `%LocalAppData%\IronLock\activity.db`
- Optional usage totals, only after you turn them on
- Theme and first-run preference files in `%LocalAppData%\IronLock`

## Optional usage totals

Usage recording is off by default. If you turn it on, IronLock stores daily totals by app name and website domain. It does not store full URLs, page titles, query strings or window titles. You can pause recording or clear the totals at any time. Nothing is uploaded.

## What a lock must observe

While a lock or daily limit is active, the service inspects running processes that belong to the signed-in user so it can close matching apps. The tray may read the current browser address bar to close a blocked tab or to count a daily limit. Those checks stay on the computer.

## Uninstall

Uninstall from Windows Installed apps. That stops the service and restores IronLock-managed hosts and browser policy entries. Timer and optional usage files remain until you delete `%LocalAppData%\IronLock`.
