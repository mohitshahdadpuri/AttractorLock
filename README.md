<p align="center"><img src="docs/logo.svg" width="128" height="128" alt="AttractorLock logo: the Lorenz attractor"></p>

# AttractorLock

[![CI](https://github.com/mohitshahdadpuri/AttractorLock/actions/workflows/ci.yml/badge.svg)](https://github.com/mohitshahdadpuri/AttractorLock/actions/workflows/ci.yml)
[![Latest release](https://img.shields.io/github/v/release/mohitshahdadpuri/AttractorLock)](https://github.com/mohitshahdadpuri/AttractorLock/releases/latest)

A privacy curtain for a Windows PC you leave unlocked. Press **Ctrl+Break** (or a hotkey you
choose) as you step away, or let it cover the screen by itself after a few idle minutes, and every
screen fills with slowly changing strange attractors. To get back in, click
**Access** and enter your password or grid code. Anything else, including a wrong code,
Alt+F4, Alt+Tab or killing the process, sends the person to the real Windows lock screen.

It's for the office desk you walk away from for a few minutes: quicker to come back to than
Win+L and MFA, and nobody can quietly use your session while you're gone.

Note - THIS IS SPECIFICALLY FOR CASE OF ENDPOINT MFA SO IT IS MOST PROBABLY USELESS FOR YOU. 

## Install

1. Download **`AttractorLock-vX.Y.Z-win-x64.zip`** from the
   [latest release](https://github.com/mohitshahdadpuri/AttractorLock/releases/latest) and extract it.
2. Double-click **`install.cmd`**. No admin rights are needed.
3. Set your password when asked. The AttractorLock icon (a butterfly) appears in the system tray.

The installer puts the app in `%LOCALAPPDATA%\Programs\AttractorLock`, starts it with Windows
and adds it to **Settings › Apps**, where you can uninstall it. Running a newer installer
upgrades in place and keeps your password.

**Requirements:** Windows 10 version 2004 or later, or Windows 11 (x64) and the WebView2 runtime, which comes preinstalled on
current Windows. **Your Windows account must have a password or PIN**, because the Windows lock
screen is what actually keeps people out.

## Use

| To | Do |
|---|---|
| Cover the screen | **Ctrl+Break** by default, or double-click the tray icon |
| Come back | Click **Access** (bottom-right of any screen) and enter your password or code |
| Choose another hotkey | Right-click the tray icon → **Settings…**, click the hotkey box and press the keys |
| Cover the screen when you forget | Right-click the tray icon → **Settings…** → tick **Cover the screen after inactivity** and pick the minutes (off until you turn it on) |
| Hold auto-cover for a while | Right-click the tray icon → **Pause auto-cover for 1 hour** |
| See what happened while you were away | Right-click the tray icon → **Away report…** |
| Come back with your face or fingerprint | Right-click the tray icon → **Settings…** → tick **Unlock with Windows Hello** (off until you turn it on; not for PCs with endpoint MFA) |
| Cover the screen when you walk away with your phone | Right-click the tray icon → **Settings…** → tick **Cover the screen when my phone goes out of range** and pick your paired phone (off until you turn it on) |
| Try it without real locks | Right-click the tray icon → tick **Test mode** |
| Change your password, or switch to a grid code | Right-click the tray icon → **Set password…** |

Auto-cover warns you 15 seconds before it covers the screen, and holds back while a full-screen
app, a presentation or a video call is on screen, while you're in Remote Desktop, and while a
settings window is open.

### While you were away

When you come back and sign in, AttractorLock tells you if anything happened while the curtain
was up: for example "someone entered a wrong code at 2:14 PM, so Windows locked", or
"Teams.exe took over the screen at 2:20 PM". Click the notification, or open **Away report…**,
for the full timeline. It records only what happened, never what was typed, and no camera,
microphone or screenshots. In **Settings…** you can have a report every time, choose how long
the history is kept (30 days by default) or clear it.

### Windows Hello (opt-in)

On a PC with a face camera or fingerprint reader, you can turn on **Unlock with Windows Hello**
in **Settings…**. Clicking Access then opens the Windows Hello prompt straight away; cancel it
to type your password or code instead. It's off by default and stays off unless you turn it on,
because it's a check on this PC only: it doesn't sign in to Windows and doesn't count as your
company's MFA. **Leave it off on a PC with endpoint MFA.** If Windows Hello fails too many times
or nobody answers the prompt within a minute, Windows locks, just like a wrong code.

### Bluetooth cover (opt-in)

Pick your paired phone in **Settings…** and AttractorLock covers the screen once the phone has
been out of range for the seconds you choose (30 by default), or if Bluetooth is turned off on
this PC while your phone was here. It only ever covers: **your phone coming back never removes
the curtain**, you still need your password or code. It needs your phone to keep a live Bluetooth
link to the PC (for example with Phone Link); a phone that never connects is never "seen", so it
never covers by mistake. If Windows' own Dynamic lock is on, Windows also locks itself about a
minute after your phone leaves, and Settings tells you so.

### Grid codes: a different code every time

Instead of a fixed password you can use a **grid code**. Each time you click Access you get a
new 5×5 grid. Find your **anchor** character, follow your **path** (for example R D D L,
wrapping around the edges), and type the characters you land on, each shifted by one
(A→B, 9→0) if you chose that. Someone who watches you type sees a code that won't work next time.

```
  Q  7  M  4  X
  B [K] 2  Z  9        anchor K, path R D D L:
  R  E  W  5  T        lands on 2 W N H
  3  H  N  8  C        shifted by one: 3 X O I
  P  6  J  Y  A        type 3XOI
```

## How it keeps you safe

Every way past the curtain other than your password ends at the Windows lock screen, and the
curtain closes as soon as Windows locks. So you can't be locked out: your Windows password or
PIN always gets you back to your desktop.

| Situation | What happens |
|---|---|
| Correct password or code, or Windows Hello (if turned on) | Curtain closes, desktop exactly as you left it |
| Wrong code, Alt+F4, another app taking focus | Windows locks, and the curtain closes |
| Windows Hello fails too many times, or its prompt is left for a minute | Windows locks, and the curtain closes |
| Your phone comes back into range (Bluetooth cover) | Nothing: the curtain stays up until your password or code |
| PC goes to sleep | Windows locks; on wake you get the Windows lock screen |
| Curtain crashes, freezes or is killed | Windows locks; the desktop is never exposed |
| Password file missing or damaged | The curtain refuses to start, and you're asked to set a new password |
| Settings file missing or damaged | The defaults are used (Ctrl+Break, auto-cover, Windows Hello and Bluetooth cover off), and the tray tells you once |

The curtain blocks the Win key, Alt+Tab, Ctrl+Esc, Ctrl+Shift+Esc, Alt+Space and Esc. Keys that
type characters are never blocked. Passwords are stored as salted PBKDF2-SHA256 hashes, and grid
secrets are encrypted with Windows DPAPI for your account.

**What it isn't:** protection against someone with admin rights, physical access to the disk, or
the ability to reboot the PC. It deters casual access to an unlocked session. The Windows lock
screen remains your real security boundary.

The full behaviour, every edge case and the sleep settings are covered in the
[detailed guide](AttractorLock/README.md).

## Build from source

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows.

```powershell
dotnet publish AttractorLock/AttractorLock.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
installer\install.cmd        # installs publish\AttractorLock.exe
```

### Tests

```powershell
dotnet test AttractorLock.sln                                                     # unit, integration, process
$env:ATTRACTORLOCK_E2E = "1"; dotnet test AttractorLock.sln --filter Category=E2E   # drives the real UI
```

The E2E tests cover your screen and press real keys for a couple of minutes, but always in test
mode, so Windows is never really locked. Don't touch the mouse or keyboard while they run.
CI runs both suites on Windows for every push to `main` and every pull request. A change that
touches only Markdown files still reports both checks but skips the build and tests.

[REAL_TESTING.md](REAL_TESTING.md) records the manual tests with real Windows locks done for v1.1.0,
and lists the ones still to do for v1.2.0 and later.

### Layout

| Path | What's there |
|---|---|
| `AttractorLock/` | The app: tray listener, curtain, password store, grid codes, attractor page |
| `AttractorLock.Tests/` | xUnit tests, including UI Automation E2E tests |
| `installer/` | Per-user install and uninstall scripts |
| `docs/` | The logo files and [FEATURE_PLAN.md](docs/FEATURE_PLAN.md), the plan for the next features |
| `tools/make-logo.ps1` | Draws the logo from the Lorenz equations and writes the `.ico`, `docs/logo.png` and `docs/logo.svg` |
| `.github/workflows/ci.yml` | Build and test on Windows |

## License

[MIT](LICENSE)
