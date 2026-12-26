# IronLock

IronLock is a Windows focus locker. It can block chosen apps and websites for a set time so you can stay on task.

This private repository is based on [po-azarakhsh/IronLocker](https://github.com/po-azarakhsh/IronLocker). Credit for the original app goes to that project.

![IronLock dashboard](docs/images/dashboard.png)

## Install

1. Download [IronLock-Setup-x64.exe](https://github.com/VahidDanesh/IronLock/releases/latest/download/IronLock-Setup-x64.exe) from the private release page. You need access to this repository.
2. Run the installer on your Windows desktop and approve the administrator prompt.
3. Open **IronLock** from the Start menu and check for **Service active**.

The installer includes the .NET runtime. It is unsigned, so Windows may show a warning. Compare the file hash with [SHA256SUMS.txt](https://github.com/VahidDanesh/IronLock/releases/latest) if you want to verify the download.

You can also run `.\scripts\Install-IronLock.ps1` from this repository. It downloads the latest installer, checks the hash, and starts setup.

## First lock

1. Open **Profiles**. The **Focus** profile starts empty.
2. Add the apps and websites you want to block, or turn on a preset such as Telegram.
3. Save your work. A lock can close matching apps without asking.
4. On the dashboard, choose a short time, click **Engage lock**, and keep **Standard** selected.
5. Standard locks can be ended after a confirmation. Heavy and Frozen are stricter.

Website blocking changes this PC’s hosts file and browser policies while a lock is active. Use IronLock on a personal computer.

## Everyday use

- **Timer** tracks Focus and Break sessions that you start.
- **Schedule** can start locks on a weekly timetable or after a daily limit.
- **Usage** is optional and off by default. If you turn it on, IronLock stores only app names and website domains on this computer.
- Leave the tray running for tab checks, reminders, and the countdown.

Nothing is uploaded. Details are in [PRIVACY.md](PRIVACY.md).

## Uninstall

Use **Windows Settings → Apps → IronLock → Uninstall** and approve the administrator prompt. Restart browsers if a site still looks blocked.

## Build from source

Install the .NET 8 SDK, then run:

```powershell
.\build.ps1 -SkipInstaller
.\artifacts\publish\IronLock.App.exe --local-dev
```

`--local-dev` is a safe simulation. It does not block apps or websites.
