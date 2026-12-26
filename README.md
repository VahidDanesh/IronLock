# IronLock

A Windows 10/11 x64 focus timer with a WPF desktop client and a local Windows service. All interface text is in English.

[![Download for Windows x64](docs/images/download-windows.svg)](https://github.com/VahidDanesh/IronLock/releases/latest/download/IronLock-Setup-x64.exe)

[Release notes and SHA-256 checksum](https://github.com/VahidDanesh/IronLock/releases/latest) · [Installation guide](#install-and-use) · [Build from source](#build-and-verify) · [Privacy](PRIVACY.md)

The installer includes the .NET runtime. It is unsigned and needs administrator approval to install the local service. Windows may show a warning.

IronLock does not collect, upload or sell information from this computer. It has no account and no telemetry. The Focus profile starts empty so you choose what to block. Optional usage totals stay off until you turn them on.

![IronLock dashboard in simulation](docs/images/dashboard.png)

## Try it safely

On Windows x64, install the .NET 8 or 9 SDK. From the project directory, build the app and launch the simulation in PowerShell.

```powershell
.\build.ps1 -SkipInstaller
.\artifacts\publish\IronLock.App.exe --local-dev
```

Keep both executables in the same folder. **Simulation** appears in the sidebar. The client starts a separate process with a private pipe and an in-memory SQLite database. Timers, lock commands, schedules and passes work in this mode. It skips machine policies, process enforcement, active tab observation and foreground tracking. Exit the tray to clear simulation data. The theme preference is local to the user.

## Install and use

1. From this repository, run the install helper. It downloads the latest installer, checks the SHA-256 hash, and starts setup:

```powershell
.\scripts\Install-IronLock.ps1
```

Or [download the Windows installer](https://github.com/VahidDanesh/IronLock/releases/latest/download/IronLock-Setup-x64.exe) and run `IronLock-Setup-x64.exe` from your signed-in Windows desktop. Approve the administrator prompt. Normal use runs under the desktop account. Because this repository is private, GitHub must already be signed in on this PC for the helper or download link.
2. Open **IronLock** from the Start menu. Check for **Service active**. For an initial trial, use a short Standard lock with a disposable test app and a domain such as `example.org`.
3. Review **Profiles** before starting. The **Focus** profile starts empty. Add apps and websites, or turn on a preset such as Telegram. Dashboard switches save immediately. In the profile editor use **Save profile**. Enter domains or path prefixes without queries or fragments. Select **Exceptions** for allowed paths or strict study mode.
4. **Save your work.** A live lock can terminate matching apps without prompting. Website rules use machine-wide settings that can affect other accounts. IronLock is intended for one desktop user per computer.
5. Set **Custom duration** on the dashboard and click **Engage lock**. The dialog starts on Standard, which can be ended after a confirmation. Heavy accepts additions and extensions. Its optional emergency challenge must be chosen in advance. Frozen requires typing `LOCK`, allows no pass, and is limited to 24 hours including extensions.
6. To reserve urgent access, enable **Usage allowance** before starting a Standard or Heavy lock. Choose 5–120 minutes and up to three uses. The default is a continuous single pass. A split bank preserves unused time on early re-lock if another use remains. **Extend lock by time used** preserves the remaining focus time during a pass.
7. During a lock, use **Use pass** and select the apps or sites you need. Group buttons such as **Select Telegram** add matching apps and domains to your current selection. Review the selected items and any warnings before activating. Overlapping locks remain independent. Hover over the floating countdown for the released items or use **Re-lock now** to end the pass early.
8. Use **Schedule** for weekly windows or daily foreground caps. Leave the tray running for active-tab checks, optional usage totals, notifications and the floating countdown. Closing the main window hides it. Exiting the tray leaves service-managed locks in force.
9. Open **Usage** or **Settings** if you want local app and website totals. Recording stays off until you turn it on. Only names and domains are stored, and you can pause or clear them.

If a page stays blocked after a pass, check that the address in the browser matches the one you selected. IronLock checks the local hosts file and browser policy lists for the selected addresses for up to four seconds. This check stays on the computer and makes no requests to the sites. Reload the page once the pass is active. Browsers can keep a cached policy until you restart them.

## Timer

**Timer** has two count-up clocks. **Start focus** starts a fresh session and ends any running break. **Stop focus** saves that session and immediately starts a break. **Start break** also switches directly from work to a break. **Stop break** leaves both clocks stopped. Each clock returns to `00:00:00` as soon as its session ends. The session log and cumulative totals retain the full duration. The log shows local start and stop times, dates and elapsed time. A running timer continues through closing the app, sleep and restarts. On the same boot the timer uses uptime when available. After a reboot it measures from the saved timestamp, including the time powered off.

In **Timer → Category**, click **+ New**, enter a topic such as *Nonlinear Dynamics* and choose **Create & select**. Changing topics during Focus closes the previous log entry and starts the next at the same instant. The Focus clock and reminder continue uninterrupted. A break stays with the topic it started under. Selecting a category during a break sets the next Focus topic. The pencil renames a category throughout your reports. Earlier sessions appear under **Uncategorized**.

The category picker shows today's and all-time Focus for your selection. In **History**, each color in a Focus bar represents a category. Hover over a day for exact times. Under **By category**, click a topic to see its daily chart and separate Focus and Break totals for the period and all time. **Analytics** includes the same breakdown for the last seven days. Productivity uses total Focus across all topics.

![Daily Focus and Break by category in simulation](docs/images/Timer-categories.png)

**Focus reminder** displays a short desktop notification every 30 minutes of continuous Focus by default. Enter any positive whole number of minutes and press **Save** or **Enter**. English, Persian and Arabic digits work. The switch turns reminders off and back on without losing the saved interval. **Next in** counts down to the next multiple of the interval from the beginning of the current session. Changing the interval does not restart the timer.

Reminders work on other tabs and while IronLock is in the Windows tray. Breaks reset the reminder clock. Notifications leave the timers and locks running. Exiting the tray stops notifications until you reopen IronLock. Missed notifications are not replayed on startup.

![Desktop reminder after 30 minutes of continuous Focus](docs/images/Focus-reminder.png)

The **Today** and **All time** figures on each card include the current session. In **History**, choose **Chart** for a side-by-side comparison or **Table** for exact daily durations. The arrows move through 7-day or 30-day periods. Sessions spanning local midnight contribute time to each day. The **Session log** shows each entry's category, start, stop and duration.

The **Today** row shows today's Focus time, actual lock time and **Productivity rate**. The rate is daily Focus divided by daily lock time. For example, 45 minutes of Focus during an hour of lock time gives 75%. Changing the history dates leaves this row on today.

The amber line in **Timer** and **Analytics** shows a rate only for dates when Focus and a lock ran together. The 7-day and 30-day rates divide the sum of daily Focus times by the sum of daily lock times on those dates. A day with only a lock, only Focus, or completely separate sessions contributes to neither sum. **Days in rate** shows the number of included dates. Hover over the percentage to see the totals used. The history table keeps every day's raw durations.

The desktop stores confirmed overlap dates in the timer database. For older dates it checks timer timestamps, retained lock events and actual lock seconds. If the records cannot establish overlap, the date is skipped. A dash and a gap in the line indicate that no rate is available. The same applies while the service is offline.

Lock time comes from the service. Overlapping locks count once, and time when all locks are on a pass is excluded. Focus also counts outside locks, so the rate can exceed 100%. Taking a break never pauses enforcement, spends a pass or changes the daily limits.

![Timer and log in simulation](docs/images/Timer.png)

![Daily timer totals and session log in simulation](docs/images/Timer-table.png)

![Weekly productivity rate in Analytics in simulation](docs/images/Analytics.png)

## Usage

Usage totals are optional and off by default. Turn them on in **Usage** or **Settings** if you want to see where time went. IronLock then stores daily totals by app name and website domain on this computer only. Full addresses, page titles and queries are not saved. Pause or clear the totals at any time.

Daily limits look at the current foreground window only while a limit is active, and they store the minutes used for that limit.

Timer records, category names and daily totals are stored in `%LocalAppData%\IronLock\activity.db` under the desktop account and survive reinstalling. To remove the personal timer log, exit the tray and remove only `activity.db` and any accompanying `activity.db-wal` and `activity.db-shm` files in this folder. The service uses its own database under ProgramData.

## Choosing a lock duration

Type a number of minutes, hours and minutes (`h:mm`), or hours, minutes and seconds (`h:mm:ss`). The timer previews the result as you type. English, Persian and Arabic digits are supported. Use **Add time → Extend** during a lock to add a custom interval. The preset buttons are shortcuts.

| Input | Duration |
| --- | --- |
| `37` or `۳۷` | 37 minutes |
| `0.5` or `۰٫۵` | 30 seconds |
| `1:15` | 1 hour and 15 minutes |
| `0:02:07` | 2 minutes and 7 seconds |

Fractional minutes round to the nearest second. The timer stores 1 to 2,147,483,647 seconds. Standard and Heavy have no seven-day limit. Check the preview carefully before starting a Heavy lock. **Until** selects a local end time instead of an interval.

## What enforcement covers

| Area | Behavior and limits |
| --- | --- |
| Time | The service advances sessions with monotonic uptime and keeps SQLite checkpoints every 15 seconds plus command and transition saves. Sleep counts when reported by Windows uptime. A new boot resumes the last saved remaining duration and forfeits a running pass. Powered-off time is excluded. Weekly triggers and daily resets depend on the local calendar. |
| Websites | Chromium policy uses host and path prefixes. Firefox uses WebsiteFilter match patterns. The service targets Chrome, Edge, Brave, Vivaldi, Opera and Firefox. Policy availability, refresh timing, profile type and browser version vary. A browser restart can be necessary. VPN, DoH, private browsing, PWAs and every browser configuration have not been certified. |
| Existing policies | IronLock journals the original list and the numbered registry slots it adds. It removes only its own unchanged entries. A conflict between IronLock exceptions and outside block policies causes the affected policy pair to be skipped and a warning to appear. Existing enterprise exceptions might take precedence. |
| Hosts | Only full domains and selected common subdomains enter the marked section. Paths such as `youtube.com/shorts` stay out of hosts. Hosts coverage is limited to explicit names and applications that honor the Windows resolver. A file with damaged markers is left alone and reported. Starting with service 1.0.1, the service temporarily clears a read-only attribute during replacement and restores it immediately afterward, including on failure. |
| Browser tabs | The tray checks an accessible foreground address bar. It invokes a selected tab's own Close control only when it can locate another tab. It leaves the last tab, ambiguous controls and focused address bars alone. Some browser versions and languages may expose different accessibility controls. Already loaded single-page apps can remain visible. |
| Desktop apps | Matching supports filename, path, PE metadata and SHA-256 when available. Use **Browse .exe** for an explicit fingerprint. Presets attempt to enrich matches from running applications and common install folders. The service skips privileged processes, other accounts, Windows paths, known browsers and protected tools. Children are checked independently to protect unrelated work. Matching by product can affect multiple executables in the same application suite. Store and browser-hosted apps may lack an accessible standalone executable. |
| Daily caps | The tray sends matching profile IDs to the service. Time is counted only while it can observe a matching foreground window. A cap triggers a Heavy lock sized to the time until local midnight. Foreground reports can be interrupted or missed. |
| Analytics | The dashboard counts observed process deflections and successful tab closures. Policy and DNS failures are not individually visible. Lock time includes idle time. The service keeps the last 250 local history entries and daily totals. |
| Administration | A local administrator can modify or remove the service. The challenge and cooldown add friction for normal use. They provide no protection against a hostile administrator or a modified OS. |

The policy format follows [Chrome's URL filter syntax](https://support.google.com/chrome/a/answer/9942583?hl=en), [Microsoft's Edge URLBlocklist documentation](https://learn.microsoft.com/en-us/deployedge/microsoft-edge-browser-policies/urlblocklist) and [Mozilla's WebsiteFilter documentation](https://mozilla.github.io/policy-templates/#websitefilter).

## Recovery and removal

Use Windows **Installed apps → IronLock → Uninstall** with administrator rights. The uninstaller warns about a Frozen lock, stops the service, restores managed policy entries and the fenced hosts section, clears active rules, schedules and caps, then removes the service. It preserves profiles, history and the original account binding for reinstalls. Restart browsers after policy changes if necessary.

If removal fails, keep the installed service executable and `%ProgramData%\IronLock\state.db` together with the existing installation. The database contains the ownership journal. Make a backup of hosts before repairing damaged markers. An administrator can retry restoration from an elevated PowerShell window using the installed helper.

```powershell
$service = Join-Path $env:ProgramFiles 'IronLock\IronLock.Service.exe'
& $service --stop
if ($LASTEXITCODE -eq 0) { & $service --cleanup }
```

Then retry uninstall. Avoid deleting unrelated browser policies or replacing the entire hosts file.

## Build and verify

Use a recent .NET 8 or .NET 9 SDK on Windows x64 with NuGet access, and Inno Setup 6.3+ or 7. The target is .NET 8. The test project allows a newer installed runtime. The published binaries include their own runtime.

```powershell
.\build.ps1
# For a desktop release with an unchanged, previously published and installed service
.\build.ps1 -DesktopOnly
# Or publish without an installer
.\build.ps1 -SkipInstaller
# Run only the unit tests
dotnet test IronLock.sln -c Release
```

The script builds and tests the solution, publishes single-file ReadyToRun binaries, runs the published WPF and pipe simulation, renders previews, and compiles the installer. Pass `-Compiler` to select an ISCC executable. A noninteractive build machine can pass `-SkipSmoke` and run the self-test later on an interactive desktop.

Setup checks the installed service binary and readiness before updating the desktop. An identical healthy service stays running. The setup argument `/DesktopOnly=1` aborts installation if this check fails. Updating to a different service binary briefly interrupts desktop app enforcement.

Version 1.1.1 adds `WhatsApp.Root.exe` to the WhatsApp preset alongside `WhatsApp.exe` and `WhatsAppNative.exe`. The service updates saved profiles containing the complete previous preset once, leaving custom fingerprints, partial selections and existing lock snapshots intact. Profiles already at the 500-rule limit need a free slot first. To cover an existing lock, use **Profiles → Installed & Store apps** to add `WhatsApp.Root.exe` to that session.

| Path | Contents |
| --- | --- |
| `artifacts\IronLock-Setup-x64.exe` | Windows installer |
| `artifacts\publish\` | IronLock.App.exe and IronLock.Service.exe |
| `artifacts\preview\` | WPF renderings from the self-test |
| `src\IronLock.Shared` | Contracts, time engine, domain filters and process rules |
| `src\IronLock.Tracking` | Timer transitions and per-user SQLite storage |
| `src\IronLock.Service` | LocalSystem host, pipe ACLs, SQLite state and Windows adapters |
| `src\IronLock.App` | WPF views, theme resources, tray and native desktop helpers |
| `tests\IronLock.Shared.Tests` | xUnit coverage for state transitions and pure logic |

## Remaining live verification

Service 1.0.1 was tested with an existing Standard WhatsApp lock on Windows. The update preserved the session, timer, original hosts content and read-only attribute. Browser policy entries and Windows name resolution were checked. The add/remove cycle and failed replacement were tested on temporary files. Use a disposable Windows VM with a snapshot for the remaining checks.

- Verify crash recovery and denial of pipe access from another Windows account.
- Capture original browser lists and hosts bytes. Test a ten-minute Heavy lock with a five-minute targeted pass, including a renamed test executable. Check that unrelated apps, YouTube lectures and other tabs remain available.
- Check browser policy pages, normal and private windows, VPN, DoH, path-only rules, strict study mode, conflicting enterprise rules and already-open tabs on each supported browser.
- Verify daily limits with real foreground windows, tray exit, sleep, reboot, policy refresh latency and automatic re-lock after pass expiry.
- Confirm restoration at natural expiry and uninstall, including cases with existing policy entries, an edited hosts file and an active Frozen lock.
