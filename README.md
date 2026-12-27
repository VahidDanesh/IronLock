# IronLock

IronLock is a Windows focus locker. It can block chosen apps and websites for a set time so you can stay on task.

This project is based on [po-azarakhsh/IronLocker](https://github.com/po-azarakhsh/IronLocker). Credit for the original app goes to that project.

![IronLock dashboard](docs/images/dashboard.png)

![IronLock profiles](docs/images/profiles.png)

![IronLock schedule](docs/images/schedule.png)

## Install

1. Download [IronLock-Setup-x64.exe](https://github.com/VahidDanesh/IronLock/releases/latest/download/IronLock-Setup-x64.exe) from the [latest release](https://github.com/VahidDanesh/IronLock/releases/latest).
2. Run the installer on your Windows desktop. Choose **Full protection** and approve the administrator prompt, or choose **This account only** if you cannot use administrator rights. Full protection installs for the PC and replaces a this-account copy. Updates keep the same install type.
3. Open **IronLock** from the Start menu. Full protection shows **Full protection**. This-account protection shows **This account**. Keep the tray running for this-account installs.

The installer includes the .NET runtime. It is unsigned, so Windows may show a warning. Compare the file hash with [SHA256SUMS.txt](https://github.com/VahidDanesh/IronLock/releases/latest) if you want to verify the download.

You can also run `.\scripts\Install-IronLock.ps1`. It downloads the latest installer, checks the hash, and starts setup.

## First lock

1. Open **Profiles**. **Focus**, **Gaming & Entertainment**, and **Strict Study Allowlist** start with the social media presets on. **Shopping** is available and starts off.
2. Turn a preset off, or add more apps and websites, if you want a different set. Turn **Shopping** on to block main shopping sites and apps.
3. Save your work. A lock can close matching apps without asking.
4. On the dashboard, choose a short time and click **Start lock**. In the confirmation window, tap a length and keep **Standard** selected. **More options** can end the lock at a clock time such as 3:18 PM, allow an emergency unlock, or allow short breaks.
5. Standard locks can be ended after a confirmation. Hard lock cannot be cancelled. Freeze cannot be cancelled, lasts up to 24 hours, and allows one 5-minute break each week.

Full protection changes this PC’s hosts file and browser policies while a lock is active. Use that mode on a personal computer. This-account protection closes blocked tabs while the tray is running.

## Everyday use

- **Profiles** holds the apps and websites a lock should block. The first five social presets stay visible. Drag a preset to reorder it. The rest, including **Shopping**, are under **More presets**.
- **Timer** tracks Focus and Break sessions that you start.
- **Schedule** can lock a profile on a weekly timetable. Times show like 9:00 AM. A daily cap counts time while that profile’s apps or websites are in front. Tap a length, or type minutes per day. The remaining-time bar shows how much of that cap is left. Social apps that are on in the profile count toward the cap. At the limit, the profile locks until midnight.
- **Usage** is optional and off by default. If you turn it on, IronLock stores only app names and website domains on this computer.
- **Settings** can switch **Classic**, **Classic light**, **Dark**, **Light**, **Ocean**, or **Custom**. Custom lets you pick a dark or light base and an accent color. Settings can also check GitHub for a newer IronLock release when you click **Check for updates**. The installer hash is verified before Setup starts. Full protection updates ask for administrator approval and stay on the machine install. This-account updates do not.
- Leave the tray running for tab checks, reminders, daily caps, and the countdown.

![IronLock timer](docs/images/Timer.png)

![IronLock analytics](docs/images/Analytics.png)

![IronLock usage](docs/images/Usage.png)

Nothing is uploaded. The only network use is an update check you start in Settings. Details are in [PRIVACY.md](PRIVACY.md).

## Uninstall

Use **Windows Settings → Apps → IronLock → Uninstall**. Full protection asks for administrator approval. Cleanup removes study-mode browser blocks and the IronLock hosts section, including after a This account reinstall. Restart browsers if a site still looks blocked.

## Build from source

Install the .NET 8 SDK, then run:

```powershell
.\build.ps1 -SkipInstaller
.\artifacts\publish\IronLock.App.exe --local-dev
```

`--local-dev` is a safe simulation. It does not block apps or websites.
