# OmenFanPlus

OmenFanPlus is a lightweight tray app for HP OMEN laptops: thermal modes, fan control where the BIOS allows it, temperatures and fan speeds, without OMEN Gaming Hub.

It continues **OMEN Hub Lighter Plus** ([P2GR/OmenHubLighterPlus](https://github.com/P2GR/OmenHubLighterPlus)), which extended **OMEN Hub Light** by determ1ne: an opensource and lightweight substitute for a series programs from HP, based on reverse engineering and keeping a similar architecture to HP's programs.

## What's new in 2.4 (December 2026)

Nothing new to click: this version does the same work with less. Sitting in the tray with the popup closed, on the OMEN 15-dc1xxx (i5-9300H, RTX 2060, PawnIO installed) on the charger, 2.3.0 used 1.27 ms of CPU time per second and 2.4.0 uses 0.39 ms. [What a tray tick costs](#what-a-tray-tick-costs) has the breakdown and how it was measured.

- **The CPU temperature is one register read.** LibreHardwareMonitor can only refresh a processor as a whole: every core's temperature, clock and voltage, and the power counters, about 80 ms and 0.5 ms of CPU time per reading. The app shows one number, the package temperature, so on Intel processors with PawnIO it now reads that one register itself, in about 0.1 ms. It starts doing so only after its own reading has matched the library's three times, and goes back to the library whenever a read fails; the log says which is in use.
- **Without PawnIO, the ACPI thermal zone comes from the performance counter itself** (PDH) rather than through WMI: about 0.1 ms of CPU time per reading, where the WMI query took about 5 ms in the app plus 1 to 3 ms in `WmiPrvSE.exe`. The first readings are checked against WMI, which stays the fallback.
- **The GPU is asked once a minute while only the tray tooltip shows its temperature** (it was every 15 s), and again as soon as the pointer is on the tray icon. The library refreshes a GPU as a whole too, about 10 ms of CPU time on the RTX 2060, which was close to half of everything the app did while idle. Auto mode, the custom curve and the popup keep their own intervals.
- **Each tray icon is drawn once.** The icon for a temperature is kept and reused, and the shell is only handed another one when the number changes.
- A CPU reading left over from an earlier update is no longer taken for a current one: when neither the package nor any core answers, the library keeps its last "Core Max", and the app now turns to the ACPI thermal zone instead.

## What's new in 2.3 (November 2026)

- **Runs on .NET 11.** The app is still built for .NET 10 but now starts on the newest .NET installed, so it uses .NET 11 as soon as the .NET 11 Desktop Runtime is on the PC and keeps working where only .NET 10 is. Microsoft supports both until November 2028 (10 is the long-term release, 11 the current one), and the tests run on both. The first line the app logs at startup says which one it is running on.
- **The update check follows the .NET the app runs on.** Fixes for that version are offered, or installed automatically if you turned that on, as before. While it runs on .NET 10 it also tells you, once, that .NET 11 is out and offers it in *Check for updates...*; a move to a new .NET version is never installed unasked.
- **An app update can bring the .NET it needs.** If a later OmenFanPlus release is built for a newer .NET than the PC has, *Check for updates...* asks whether to install that Desktop Runtime first, verified like every other installer, and keeps the installed version if you say no or it fails. The automatic check doesn't install such a release; it tells you instead.

## What's new in 2.2 (October 2026)

- **Temperature in the tray icon.** The icon shows the CPU temperature (hover it for CPU and GPU); tray menu > *Show temperature in tray icon* turns it off.
- **OMEN key cycles fan modes.** Tick tray menu > *OMEN key cycles fan modes* and the key switches Comfort → Default → Performance → Auto (round again), with a short on-screen notice of the mode it picked, instead of opening the popup. On battery it skips Performance, which the firmware refuses there. While it is on, it takes precedence over the remap dialog's options.
- **One mode for the charger, one for battery.** Tray menu > *Charger and battery modes...*: pick a mode (Comfort, Default, Performance or Auto) for each power source and the app switches when you plug in or out, at startup and after sleep. A mode you pick by hand is remembered for the power source you are on at the time (a Performance the firmware refuses on battery isn't); Max, Off and the custom curve last until the next plug or unplug.
- Since 2.1: the app updates itself from GitHub releases (see [Dependency updates](#dependency-updates)), and the installed copy is started through its scheduled task.

## What's new in 2.0 (October 2026)

- **New name:** OmenFanPlus (was OmenHubLighterPlus). Settings, a saved fan curve and the "Run on startup" task carry over from the old version.
- **.NET 10.** All projects moved from .NET 5/6 (both out of support) to .NET 10 LTS (supported until November 2028).
- **No more WinRing0.** The bundled 2020 OpenHardwareMonitor copy installed the WinRing0 kernel driver, which has a known vulnerability (CVE-2020-14979) and is on Microsoft's vulnerable-driver blocklist. Temperatures now come from [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) 0.9.6:
  - **CPU:** the processor's own sensor (Intel, and AMD Ryzen) through the signed [PawnIO](https://pawnio.eu) driver, if it is installed. Otherwise the ACPI thermal zone, which needs no driver. Hover the CPU temperature in the popup to see which source is in use.
  - **GPU:** NVIDIA's NVAPI (AMD: ADL), which run in user mode.
- **Only the modes your laptop supports.** At startup the app asks the BIOS what it supports, using read-only commands, and shows only those buttons. Older OMENs without manual fan control get **Default / Performance / Comfort**; laptops with it also get Off / Max / Custom curve. The third mode is **Quiet** on Victus boards (HP's device list decides) and **Comfort** on OMEN boards. *Comfort* is the name HP's OMEN Command Center used for its Cool profile on these laptops: it lowers CPU and GPU temperatures and starts the fans earlier, so it isn't a quiet mode; Default is usually the quietest (hover a button for details).
- **Auto mode** (every board): the thermal profile follows the hottest of CPU and GPU: Comfort (Quiet on Victus) when cool, Default in between, Performance when hot, with adjustable thresholds and hysteresis (the gear button next to *Auto*). It is the closest thing to a fan curve on laptops whose BIOS has no fan-speed control; see [Auto mode](#auto-mode) below.
- **The saved mode is sent again** at startup, after sleep and when the charger is plugged in or out (the firmware refuses Performance on battery). Before, the button lit up but nothing was sent. Max is re-sent every 90 s, because the firmware hands manual fan levels back to automatic after about 2 minutes; Off is deliberately left to lapse, so the BIOS takes the fans back.
- **Fans go back to the BIOS on exit.** Quitting releases Max, Off or the custom curve, then sets the saved thermal mode.
- **Honest status.** If the BIOS rejects a command, the popup and the tray tooltip say so, and everything is logged to `%LOCALAPPDATA%\OmenFanPlus\OmenFanPlus.log` (tray menu > *Open log folder*).
- **Fan speed in RPM** in the popup: from the fan levels, which are in units of 100 RPM (the old "%" label was wrong), or from BIOS query 0x11 on boards without fan levels, such as the OMEN 15-dc1xxx. The curve editor still uses the original level scale.
- **"Run on startup" fixed.** The task (now `OmenFanPlusStartup`) no longer stops the app when the charger is unplugged, starts it on battery too, runs for your account only, waits 10 s after logon for HP's WMI interface, and runs at normal priority. It only ever starts the copy installed in Program Files; a build run from a `bin` folder never takes it over.
- **Update checks and installs** (tray menu > *Check for updates...*, automatically 2 minutes after the app starts and then every 24 hours): the app tells you when OmenFanPlus itself, the .NET runtime or PawnIO has a newer release and how to install it: the Chocolatey or winget command if you have one of them, and always the download link. It can also install them for you, from the dialog's *Install* answer or, with *Install updates automatically* ticked, on its own; see [Dependency updates](#dependency-updates) for exactly what that does. The automatic check sends only GET requests to `builds.dotnet.microsoft.com`, `api.github.com` and, as a fallback, `github.com`, with an `OmenFanPlus/<version>` User-Agent; turn it off with tray menu > *Check for updates automatically*.

## What this fork changes

- A quick UI for when Omen key is pressed
- Ability to set fans to max or turn them off (on laptops whose BIOS supports manual fan levels)
- **Custom fan curve** — define a temperature→speed curve for both CPU and GPU fans with a live preview editor (same laptops)
- **Auto mode** — switches between Comfort, Default and Performance by temperature (all laptops)
- Ability to remap the OMEN key to any other key (or hotkey)
- Ability to remap the OMEN key to execute programs
- Responds to trackpad lock key and Windows key lock
- Remove Four Zone Keyboard light (Maybe for in the future)
- An option to run on startup
- New enum values for fan control (Quiet mode wasn't working for me in the original version)
- Fan speed text

The popup on an OMEN 15-dc1xxx (no manual fan control, so only the thermal modes and Auto), and the fan-curve editor and remap dialog from the previous version:

![Fan control popup](<README Images/fan_control.png>)
![Fan curve editor](<README Images/fan_curve.png>)
![Remap menu](<README Images/remap.png>)

## Why I need it?

Tuning your computer fast when others are still launching OMEN Gaming Hub, without annoying HP product advertisements.

The goal is to replace or help you removing the following HP Apps:

- OMEN Gaming Hub (Previously "OMEN Command Center")
- HP System Event Utility
- HP Application Enabling Services (Software component driver)
  - HP Analytics services
  - HP App Helper HSA Service
  - HP Diagnostics HSA Service
  - HP Network HSA Service
  - HP System Info HSA Service
- Omen Software and Services (Software component driver)
  - HP Omen HSA Service

Also, you can avoid the "HP System Event Utility" pouring trashes to your `C:\system.sav`, and other components with various stacks of telemetry components.

## Install and update

Requirements: Windows 10/11 x64, the **.NET Desktop Runtime (x64), version 10 or 11,** to run it and a **.NET SDK, version 10 or 11,** to build it (the SDK includes the runtime). Install them in whichever way you like:

| | .NET 11 SDK | .NET 11 Desktop Runtime | PawnIO (optional) |
| --- | --- | --- | --- |
| [Chocolatey](https://chocolatey.org) | `choco upgrade dotnet-11.0-sdk -y` | `choco upgrade dotnet-11.0-desktopruntime -y` | `choco upgrade pawnio -y` |
| winget | `winget install --id Microsoft.DotNet.SDK.11 -e` | `winget install --id Microsoft.DotNet.DesktopRuntime.11 -e` | `winget install --id namazso.PawnIO -e` |
| Download | [dotnet.microsoft.com](https://dotnet.microsoft.com/download/dotnet/11.0): *SDK*, Windows x64 | same page: *Desktop Runtime*, Windows x64 | `PawnIO_setup.exe` from [pawnio.eu](https://pawnio.eu) or [GitHub](https://github.com/namazso/PawnIO.Setup/releases/latest) |

The table lists .NET 11, the current release. .NET 10 works just as well: put `10` where the names say `11`. Some Windows editions (e.g. LTSC) come without winget, and the download links work everywhere.

Get the code (or download the ZIP from the green *Code* button on GitHub):

```
git clone https://github.com/C1nderC0ated/OmenFanPlus.git
```

Then, from an elevated PowerShell in that folder:

```
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1
```

`install.ps1` builds the app and asks any running copy to quit (it hands the fans back to the BIOS first). It stops old OmenHubLighterPlus builds and removes the WinRing0 driver service that builds before 2.0 left behind. Then it installs to `C:\Program Files\OmenFanPlus`, replaces the old `OmenHubLighterPlusStartup` task with `OmenFanPlusStartup`, and starts the installed copy. To update the app later, use tray menu > *Check for updates...* (it offers new [releases](https://github.com/C1nderC0ated/OmenFanPlus/releases)), or `git pull` and run `install.ps1` again. Don't keep using an old OmenHubLighterPlus build from a `bin` folder: builds before 2.0 load WinRing0 again.

**Optional: PawnIO** for the CPU's own temperature sensor (otherwise the ACPI thermal zone is used, which follows the CPU closely on the OMEN 15-dc1xxx). PawnIO is a signed driver that works with Memory Integrity and the vulnerable-driver blocklist turned on; install it with one of the options in the table above and restart OmenFanPlus afterwards. To **update** PawnIO or the .NET runtime later, let the app do it (tray menu > *Check for updates...*, see [Dependency updates](#dependency-updates)) or quit OmenFanPlus first and use the table above: the app keeps the PawnIO driver open (so the driver can't be replaced while it runs), and the runtime installer removes the version the app is running on. Restart Windows if the PawnIO installer asks for it.

## How to use it?

Since OMEN Gaming Hub is a huge project, determ1ne only implemented a small part of it which their notebook (OMEN 15-dc0xxx, i7-8750H with NVIDIA GTX 1060) needed. P2GR, the previous maintainer, added features for their notebook (Victus 16-d0xxx, i7-11800H with NVIDIA RTX 3060). OmenFanPlus 2.0 was developed and tested on an OMEN 15-dc1xxx (i5-9300H, RTX 2060, board 8574, BIOS F.29); see [What works on which laptop](#what-works-on-which-laptop) for what that means for other models.

Currently, the application supports the following features:

- ~~Four Zone Keyboard Light~~ (Maybe in the future)
- Thermal modes through the BIOS (command 0x1A): Default / Performance / Comfort (HP's Cool profile) on OMEN boards, Default / Performance / Quiet on Victus boards
- Fan Max / Off and a **Custom Fan Curve**, only where the BIOS supports manual fan levels (commands 0x2D/0x2E)
- **Auto mode**: the thermal mode follows the temperature (see below)
- **Charger and battery modes**, the **OMEN key cycling through the modes**, and the **CPU temperature in the tray icon** (all in the tray menu)

### What works on which laptop

| BIOS answers | Buttons shown |
| --- | --- |
| 0x2D GetFanLevel works | Comfort (Quiet on Victus), Default, Performance, Off, Max, Custom, Auto |
| 0x2D unsupported (e.g. OMEN 15-dc1xxx, board 8574, BIOS F.29) | Default, Performance, Comfort, Auto |

On the OMEN 15-dc1xxx the BIOS has no max-fan or manual fan command, so the old "Max" button only ever switched to Performance. HP's own platform list agrees (no max-fan support for board 8574). Real manual fan control there would need direct writes to the embedded controller. [OmenCore](https://github.com/theantipopau/omencore) tries that, but its 8574 profile is unverified and the one report from identical hardware (15-dc1077tx, BIOS F.29) saw no working curve or max mode, so this app deliberately doesn't write to the embedded controller.

But if you want, you can easily port what you need, because the fundamental chores are available in a similar form to what HP programed in their applications. Happy hacking!

## Contributing

I was able to find most of what I need by decompiling `HP.Omen.Background.FanControlBg.dll` using [dotPeek](https://www.jetbrains.com/decompiler/) and then going to `HP.Omen.Core.Common.OmenHsaClient`.

Build with `dotnet build OmenFanPlus.sln -c Release`. `dotnet test OmenFanPlus.sln -c Release` runs the xUnit tests in `tests\OmenFanPlus.Tests` (curve maths, capability decisions, the Auto mode's profile selection, the rules for which temperature reading is believed, the tray icon cache, update-check logic, the install-path rule; nothing in them touches the BIOS or a sensor). Like the app, they run on the newest .NET installed; set `DOTNET_ROLL_FORWARD=Minor` to pin them to .NET 10. The release workflow runs them on .NET 10 and on .NET 11. `tests\Test-InstallScript.ps1` checks `install.ps1` without running it: its bytes, that it parses, that the install-folder guard refuses the wrong folders, and that the guard runs before anything else.

Projects: `OmenFanPlus` (the app), `OmenFanPlus.Hp` (HP BIOS WMI access, reverse-engineered from OMEN Gaming Hub) and `OmenFanPlus.Lib` (temperatures). The original repository's OmenDriverPatcher (a C++ tool that patched HP's services) and EventWatcher console tool were removed in 2.0; they are still in the git history on `main`.

### Auto mode

On boards without manual fan control the only lever the BIOS offers is the thermal profile (command 0x1A), and each profile has its own firmware fan curve. *Auto* uses that lever: every 5 s it reads the CPU and GPU temperatures (the same sources as the popup) and picks a profile from the hotter one.

- Below the **Comfort** threshold (default 55 °C): Comfort (Quiet on Victus boards).
- From the Comfort threshold up to the **Performance** threshold (default 80 °C): Default.
- At or above the Performance threshold: Performance.

It steps up as soon as a threshold is reached and steps down only once the temperature has dropped by the **hysteresis** (default 5 °C) below it, holds every change for at least 15 s, and never picks Performance on battery (the firmware refuses it there; when the charger is pulled it steps down at once). The gear button next to *Auto* sets the thresholds and shows what they would pick right now. If no temperature can be read (no PawnIO and no ACPI thermal zone), Auto leaves the profile alone and says so in the status line. Quitting the app while Auto is active sets the last mode you picked by hand, so the laptop isn't left in Performance with nothing to step it back down.

This is not a fan curve: the firmware still decides the fan speed inside each profile. It is the closest thing to one that works without writing to the embedded controller.

### Dependency updates

The app depends on two things it doesn't ship: the .NET Desktop Runtime (version 10 or 11) and, optionally, the PawnIO driver. When a check finds a newer release of either (or of OmenFanPlus itself, see below), you can let the app install it (the *Install* answer in the *Check for updates...* dialog), or tick *Install updates automatically* so the daily check does it. Off by default. What happens then, in order:

1. The installer is downloaded from the publisher only. The download may start at `builds.dotnet.microsoft.com` or `download.visualstudio.microsoft.com` (the runtime) or at `github.com/namazso/PawnIO.Setup/releases/download/…` (PawnIO), and it may end, after redirects, only on those hosts or on GitHub's release CDN (`objects.githubusercontent.com`, `release-assets.githubusercontent.com`). Anything else is refused, and the file goes into a new folder under `C:\Program Files\OmenFanPlus\updates` that only administrators and SYSTEM can write to.
2. Before anything runs, the file's SHA-512 (runtime) or SHA-256 (PawnIO) hash must match the one the publisher lists in the same release metadata the check read, and Windows must find a valid Authenticode signature on it whose certificate belongs to *Microsoft Corporation* or *namazso*. A file that fails either check is deleted and nothing is installed. A release whose hash can't be read (GitHub's API limit forces the check through the release page, which has no digest) is reported but not installed.
3. The app writes a small Windows PowerShell 5.1 script next to the verified files and starts it (the app's own path and process id go on the command line, not into the script). The script signals the app's quit event (what `--quit` does), waits for the app to exit, takes the app's single-instance lock so no copy of OmenFanPlus can start and open PawnIO while the installers run, runs each installer silently (`/install /quiet /norestart`, or `-install -silent` for PawnIO), records the exit codes, releases the lock and starts the app again. The app has to be closed for this: it holds the PawnIO device open, and it runs on the runtime being replaced, which is also why the script isn't a .NET program (PowerShell 5.1 runs on the .NET Framework, so no file of the .NET the app uses is open while the runtime installer works). The expected signer and the installer switches are fixed in the app for each component, never read from the downloaded data.
4. Windows is never restarted. When the app comes back it shows a balloon with the outcome, including "restart Windows to finish" when an installer asked for one (exit code 3010) and the installer's own message when one couldn't be started, and writes it to the log; the update folder is removed then.
5. A version whose automatic install failed isn't tried again automatically for 24 hours (otherwise the app would try again 2 minutes after every restart); *Check for updates...* > *Install* still works at once.
6. Only the installed copy in `C:\Program Files\OmenFanPlus`, running with administrator rights (which it normally does), installs updates: the script starts that exe again with those rights, so it must be a file nobody without them can replace, the same rule the startup task follows. A copy run from a build folder shows the manual commands instead.

**Which .NET.** OmenFanPlus is built for .NET 10 and starts on the newest .NET Desktop Runtime installed (`"rollForward": "LatestMajor"` in its `runtimeconfig.json`). The .NET host keeps the base runtime and the Desktop Runtime of one version together, so a PC that has only part of a newer .NET stays on the complete older one. The check looks for fixes for the version the app is running on. While that is .NET 10 and .NET 11 isn't installed, it also offers .NET 11: announced once, asked about in the dialog as a question of its own (so fixes can be taken without it), never installed by *Install updates automatically*; the app runs on it from its next start, and .NET 10 stays installed. It offers nothing newer than the newest .NET it is tested on (11), though it will start on a later one if that is on the PC.

If you installed the runtime or PawnIO through Chocolatey or winget, the app still installs the publisher's own installer directly; Chocolatey's or winget's records catch up the next time you run their upgrade command (the package scripts see the version already present).

**OmenFanPlus itself** is updated the same way, from this repository's [GitHub releases](https://github.com/C1nderC0ated/OmenFanPlus/releases). The check reads the latest release; the zip's SHA-256 from GitHub's API must agree with the `SHA256SUMS.txt` published beside it (both come from the same release, so this catches a broken upload; the app has no code-signing certificate, so its identity rests on TLS to GitHub plus these hashes). The run script unpacks the verified zip, checks it holds the app, keeps a copy of the installed files, mirrors the new ones over the install folder (the `updates` folder stays), puts the copy back if the mirror fails (robocopy's log goes into the app log), and starts the new version. Because that mirror deletes everything the zip doesn't hold, it only ever runs on a folder named `OmenFanPlus` holding `OmenFanPlus.exe`, the same rule `install.ps1` follows; a copy unpacked somewhere else is told to update by hand. The script runs with only the system PowerShell module folder on its path, so nothing in your Documents folder can stand in for a cmdlet. Settings carry over: a new version starts with a fresh settings folder and imports the previous one. Until a release exists, the check says so, and the update is `git pull` + `install.ps1`.

A new version may need a newer .NET than the PC has. Once the zip is verified, the app reads the `OmenFanPlus.runtimeconfig.json` inside it. If no installed Desktop Runtime can start that version, the dialog asks whether to install the newest Desktop Runtime of the .NET version it asks for as well; on Yes the installer is fetched from Microsoft, verified like any other, and run first in the same script. The script checks again that such a runtime is there before it replaces a single file, and otherwise keeps the installed version and says so. On No, or if the runtime can't be found at Microsoft, nothing is installed. *Install updates automatically* never installs such a version: a new .NET version is only installed when you ask, so the automatic check says what is needed and leaves it to the dialog (and, like any failed attempt, says so at most once a day).

Cutting a release (maintainers): bump `<Version>` in `OmenFanPlus/OmenFanPlus.csproj`, commit, then `git tag v2.1.0 && git push --tags` with the matching number. The [release workflow](.github/workflows/release.yml) refuses a tag that doesn't match the project version, runs the tests on .NET 10 and on .NET 11, publishes the app, zips it as `OmenFanPlus-2.1.0-win-x64.zip`, writes `SHA256SUMS.txt` and creates the GitHub release with both. Keeping the version in the project file means a copy built from source carries the release's number and is never "updated" to an older release. A release that raises the .NET version the app is built for (a new `TargetFramework`) is safe for copies from 2.3.0 on, which ask for the runtime and install it first; copies older than 2.3.0 update without that step and then show Microsoft's "install .NET" prompt until the runtime is installed, so say so in the release notes.

### What a tray tick costs

With the temperature in the tray icon, the app wakes every 3 s to read it. The figures below are from the OMEN 15-dc1xxx (i5-9300H, RTX 2060, PawnIO installed, .NET 11), on the charger with the popup closed and a plain thermal mode, over five minutes for each version. CPU time comes from the cycle counters of the process and of its UI thread; 2.3.0 had been running for two days, 2.4.0 for ten minutes (a run taken three minutes after its start also held about 0.14 s of one-off start-up work).

| | 2.3.0 | 2.4.0 |
| --- | --- | --- |
| CPU time per second, the whole app | 1.27 ms | 0.39 ms |
| A tick without a GPU query | 2.07 ms (0.89 ms of it on the UI thread) | 0.51 ms (0.22 ms) |
| A tick with a GPU query | 12.8 ms | 13.0 ms |
| GPU queries in five minutes | 16 | 5 |

What one reading costs, from a test program on the same laptop (CPU time is the calling thread's, except for WMI, whose work is spread over several threads of the app):

| | Before | 2.4.0 |
| --- | --- | --- |
| CPU temperature, Intel with PawnIO | the library's processor update: about 80 ms, 0.5 ms of CPU time | one register: about 0.1 ms |
| ACPI thermal zone (no PawnIO) | WMI: about 23 ms, about 5 ms of CPU time in the app and 1 to 3 ms in `WmiPrvSE.exe` | PDH: about 7 ms, 0.1 ms of CPU time |
| Tray icon for another number | drawn and handed to the shell: 0.6 to 1.1 ms | taken from the cache: 0.1 to 0.2 ms |

This laptop has PawnIO, so the app itself never takes the ACPI path here; that row is the test program only, which also read both ways side by side: the same value in 80 of 80 readings.

Neither shortcut is taken on trust. The register read is held against the library's own reading until the two have agreed three times within 5 °C (readings a millisecond apart differ by up to 4 °C under bursty load), in at most ten readings; the PDH reading is held against WMI's until they have agreed twice within 2 °C, in at most six. The log says when each takes over. After that, a read that fails goes through the library or WMI for that reading, and three failures in a row start the comparing again (twice at most; then the shortcut is dropped until the app is started again). AMD processors, and the way a GPU is read, are as they were.

### Custom curve scale (boards with manual fan control)

The BIOS takes fan levels in units of 100 rpm, not percent, and only a band of them is useful (OmenMon observed levels 20-55, i.e. 2,000-5,500 rpm). The curve editor keeps its 0-100 % scale and maps it onto that band: 0 % stops the fan, 1 % is the slowest it runs, 100 % the fastest. The band isn't read from the BIOS yet; if your board answers the 0x2F fan-table query, its raw bytes are written to the log so the real limits can be decoded from it.

Third-party components and their licenses are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
