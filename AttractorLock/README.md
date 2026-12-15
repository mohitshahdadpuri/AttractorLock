# AttractorLock

A privacy curtain for an unlocked Windows PC. Press **Ctrl+Break** (or the hotkey you chose)
on your way out, or let it cover the screen after a few idle minutes, and the whole screen fills with cycling strange attractors. Anyone who tries to get
in is sent to the real Windows lock screen; only your Windows password gets past that.

## How it works

Two parts, one `.exe`:

1. **Tray listener** — runs in the system tray, starts with Windows, waits for your
   hotkey and, if you turned it on, watches for inactivity. Near-zero resources.
2. **Curtain** — launched by the hotkey, the tray menu or auto-cover. Full-screen on every monitor, always on top,
   taskbar hidden, new attractor every 5 seconds, one **Access** button.

### The Access button
Every monitor gets its own curtain window and its own **Access** button (bottom-right of
that monitor), so the button can never fall into a gap between screens.
- **Correct password** → the app closes, your desktop is exactly as you left it.
- **Wrong password** → Windows locks instantly (unlock with your normal Windows password).

### Why you can never get locked out of your own machine
Every escape route ends at the real Windows lock screen. **As soon as Windows reports the
session as locked, the curtain quits.** So when you unlock Windows, the curtain is already gone,
with no loop and no dependence on an "unlocked" notification.

| Situation | What happens |
|---|---|
| Correct password | App exits, desktop revealed |
| Wrong password | Windows locks → curtain quits → you unlock → desktop |
| Another window takes focus (for more than ~0.25 s) | Windows locks → curtain quits (a harmless false lock, never a loop) |
| Alt+F4 / close attempt | Windows locks instead of exiting (no free bypass) |
| You press Win+L or Ctrl+Alt+Del → Lock | Curtain quits; unlock as usual |
| Locking disabled by group policy | Curtain stays up; your password still works |
| Logoff / shutdown | Curtain quits quietly |
| Curtain crashes | It locks Windows first, then quits |
| Curtain freezes (UI stuck >10 s) | Watchdog locks Windows and ends the process |
| Curtain killed (Task Manager etc.) | The tray notices the abnormal exit and locks Windows |
| Password file missing / damaged / from another account | The curtain refuses to start, and the tray asks you to set a new password |
| Monitor plugged/unplugged | Curtains are rebuilt to cover the new layout |
| Hotkey taken by another app | The tray says so once, the tooltip shows it, and the menu and double-click still work |
| Settings file missing / damaged | Defaults are used (Ctrl+Break, auto-cover off); a damaged file is replaced the next time you save |
| Auto-cover with no valid password saved | It doesn't start a curtain; the tray tells you once |

### Shortcuts
- **Blocked:** Windows key (Start, Win+D, Win+Tab…), Alt+Tab, Alt+Esc, Ctrl+Esc,
  Ctrl+Shift+Esc, Esc, Alt+Space (window menu), context-menu key. While anything other than
  the curtain has the foreground, *all* keys are swallowed, so nothing typed reaches the app underneath.
- **Never blocked:** any key that types a character, including AltGr combinations. Your password can always be typed.
- **Still work (by design):** **Win+L** (Windows enforces it at a secure level) and
  **Ctrl+Alt+Del** (no app can block it; it only reaches the secure screen, and the curtain locks).

### Choosing the hotkey
Right-click the tray icon → **Settings…**, click the hotkey box and press the combination you want.
The box shows whether it can be used, and **Save** only keeps it if Windows lets AttractorLock have
it. If another app already owns it you're told, and your old hotkey stays. **Reset to Ctrl+Break**
goes back to the default (Ctrl+Pause is kept as a backup only for the default, for keyboards whose
Break key sends Pause). While the box has focus your hotkeys are switched off, so pressing your
current one there doesn't cover the screen.

A hotkey needs Ctrl, Alt or Win, except F13–F24, Pause and Scroll Lock, which never type text. Some
combinations are refused because they would get in the way:
- ones Windows keeps for itself: Win+L, Ctrl+Alt+Del, Ctrl+Shift+Esc, Alt+Tab, Win+Tab
- Caps Lock and Num Lock
- Shift with a key and nothing else, because it would catch capital letters
- Ctrl+Alt with a key that types a character, because on many keyboards that is AltGr and would
  stop you typing characters, including in the password box

### Auto-cover (off until you turn it on)
In **Settings…**, tick **Cover the screen after inactivity** and choose 1–60 minutes (5 by default).
After that long with no keyboard or mouse input, the tray starts the curtain exactly as the hotkey
does, so getting back in is the same as always. Auto-cover only ever covers the screen; it never
unlocks anything.

- **Warning:** 15 seconds before, a tray notification says the screen is about to be covered. Any
  input cancels it. You can turn the warning off.
- **Held back** while a full-screen app, game, video, presentation or call keeps the screen busy
  (you can turn this off), while you're connected by Remote Desktop, while a curtain is already up
  or Windows is locked, and while one of AttractorLock's own windows is open. When the hold ends,
  the countdown starts again from zero.
- **Pause auto-cover for 1 hour** in the tray menu holds it for an hour; **Resume auto-cover** ends
  the pause early. The tooltip shows whether it's on, and after how many minutes.
- If Windows itself locks the PC sooner (a screen saver with sign-in, or a company policy), the
  Settings window says so, because Windows would lock first and you'd never see the curtain.

### Settings file
Settings live in `%APPDATA%\AttractorLock\settings.json`, next to the password file. It holds the
hotkey and the auto-cover choices only, never your password. It is written atomically, unknown
fields are kept, and a missing or damaged file just means the defaults.

```json
{
  "Version": 1,
  "Hotkey": "Ctrl+Break",
  "AutoCover": { "Enabled": false, "Minutes": 5, "Warn": true, "SkipWhenBusy": true },
  "Notices": { "AutoCoverIntroShown": true }
}
```

### Password rules
At least 4 characters. No control characters, and no emoji: the curtain blocks the Windows
key, so the emoji panel isn't available there. The password box warns when Caps Lock is on.
The password is stored as a salted PBKDF2-SHA256 hash (600 000 iterations) in
`%APPDATA%\AttractorLock\cfg.dat`, written atomically. Files from the first version still work.

### Grid code (a different code every time)
Instead of a fixed password you can pick **Grid code** in **Set password…**. Each time you click
**Access**, the dialog shows a new 5×5 grid of random letters and digits. Your secret is:

- an **anchor**: one letter or digit, which appears in the grid exactly once, somewhere new each time
- a **path**: 3–8 moves (U, D, L, R or arrows) from the anchor, wrapping around the edges
- **shift by one** (on by default): type the *next* character of each one you land on (A→B, Z→A, 9→0)

Example: anchor `K`, path `R D D L`, shift on.

```
  Q  7  M  4  X
  B [K] 2  Z  9        K → right: 2 → down: W → down: N → left: H
  R  E  W  5  T        shifted by one:  3 X O I
  3  H  N  8  C
  P  6  J  Y  A        type: 3XOI   (case and spaces don't matter)
```

Someone who watches you unlock sees a code that won't work next time. O and I never appear in
grids, so they can't be confused with 0 and 1, but they can be part of an answer (N→O, H→I).
The setup window shows a practice grid and the answer for it, so you can check you've got it
before saving. A wrong code locks Windows, exactly like a wrong password.

The grid secret has to be readable to work out each answer, so it can't be hashed. Instead it is
encrypted with Windows DPAPI for your account and stored in the same `cfg.dat`. If the file is
copied to another account or PC it can't be decrypted there, so the curtain refuses to start and
the tray asks you to set it again. Choosing a fixed password again replaces the grid secret.

## Build (on your Windows machine)

You need the **.NET 8 SDK** (`winget install Microsoft.DotNet.SDK.8`). Then:

```powershell
dotnet publish AttractorLock/AttractorLock.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

Run it from the repository root. The single `AttractorLock.exe` lands in `publish\`, which is
where the installer looks for it.

> WebView2 runtime is already on Windows 10/11. If a machine is missing it,
> install from https://developer.microsoft.com/microsoft-edge/webview2/.

## Set your password and run it
1. **Start it.** Double-click `AttractorLock.exe`. No window opens; the **AttractorLock icon** (a
   cyan and pink butterfly) appears in the system tray next to the clock (it may be hidden behind the **^** arrow).
2. **Set your password.** On the very first start a **"Set access password"** window opens on
   its own: type the password twice and click **Save**. To change it later, right-click the
   tray icon and choose **Set password…**.
3. **Try it once in Test mode.** Right-click the tray icon, tick **Test mode**, and press your hotkey (**Ctrl+Break** unless you changed it).
   In test mode nothing is ever locked. When the curtain *would* lock, it shows the reason in an
   orange banner, writes it to `%LOCALAPPDATA%\AttractorLock\test-lock.log`, and closes, just as a
   real lock would. When you're happy, untick Test mode.
4. **Every day:** press your hotkey (or double-click the tray icon) before you leave your desk, or
   turn on auto-cover in **Settings…** so it happens when you forget.
   When you're back, click **Access** (bottom-right of any screen) and type your password.

Your **Windows account must have a password or PIN**: every way around the curtain ends at the
Windows lock screen, which is what really keeps people out.

### Sleep and screen-off
| Your power settings | What happens |
|---|---|
| Screen turns off | Nothing changes; the curtain is still there when the screen wakes |
| PC sleeps, "Require sign-in on wake" **on** (Windows default) | Windows locks as it sleeps, and the curtain closes. On wake you get the Windows lock screen, so sign in with your **Windows** password/PIN |
| PC sleeps, "Require sign-in on wake" **never** | The curtain survives sleep and takes the screen back on wake; use your curtain password |

### Diagnostics
The curtain logs what it does (attractor loaded or failed, sleep/wake, lock reasons, exit code)
to `%LOCALAPPDATA%\AttractorLock\curtain.log`.

## Tests
```powershell
dotnet test AttractorLock.sln                       # unit + integration + process tests (safe, no UI)
$env:ATTRACTORLOCK_E2E = "1"; dotnet test AttractorLock.sln --filter Category=E2E
```
The E2E tests drive the real curtain through UI Automation. They cover your screen for a few
seconds per test and press real keys, but they always run with `--test`, so Windows is never
actually locked. Don't touch the mouse or keyboard while they run.

The tray E2E tests start a **test tray**: `AttractorLock.exe --test --lock-log <file>`. A test tray
runs next to your real one (it has its own single-instance name), marks every curtain it starts
`--test`, writes `[tray]` lines to `curtain.log` next to the lock log, and when a curtain exits
abnormally it writes the lock it would have made to the lock log instead of locking Windows. Only a
test tray reads the `ATTRACTORLOCK_TEST_IDLE`, `ATTRACTORLOCK_TEST_SCREEN_BUSY` and
`ATTRACTORLOCK_TEST_MINUTE_MS` variables, which fake inactivity, a busy screen and a short minute.
The tray tests never press Ctrl+Break, because on a PC running the real tray that would start a
real curtain.

## Install (starts with Windows)
After publishing, double-click **`installer\install.cmd`**. No admin rights are needed. It:
- copies the exe to `%LOCALAPPDATA%\Programs\AttractorLock`
- adds Startup and Start Menu shortcuts, so it runs every time you sign in
- registers AttractorLock under **Settings › Apps** (with Uninstall)
- starts it

The installer looks for the exe next to itself or in `..\publish\` (pass `-Source <path>` to use
another one). Running it again upgrades in place. Your password is never touched, and it refuses
to run while a curtain is up.

To remove it, use **Settings › Apps › AttractorLock › Uninstall**, or double-click
`installer\uninstall.cmd`. Your password is kept unless you run `uninstall.ps1 -RemoveData`.

## Honest caveats
- **Do your first real (non-test) run while you know your Windows password.** Every failure
  path ends at the Windows lock screen, so that password is your guaranteed way back in.
- Check Win+L on your own machine during the test run. Secure-hotkey handling varies
  slightly between Windows builds.
- This is a deterrent against casual access by someone at your desk. It is not protection
  against someone with admin rights, physical disk access, or a reboot. The Windows lock
  screen is your real security boundary, and this app leans on it deliberately.
