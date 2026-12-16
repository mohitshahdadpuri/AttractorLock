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
- **Windows Hello**, if you turned it on → the Windows Hello prompt opens first; see
  [Windows Hello](#windows-hello-off-until-you-turn-it-on).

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
| Settings file missing / damaged | Defaults are used (Ctrl+Break, auto-cover, Windows Hello and Bluetooth cover off); a damaged file is replaced the next time you save |
| Auto-cover with no valid password saved | It doesn't start a curtain; the tray tells you once |
| Away journal can't be written (disk full, file locked) | The event is dropped; the curtain carries on as normal |
| Bluetooth cover on, your phone leaves for the chosen seconds | A curtain comes up (only if you'd seen it connected for 10 s first) |
| Bluetooth cover on, Bluetooth turned off on the PC while your phone was here | A curtain comes up after 3 s |
| Your phone comes back while the curtain is up | Nothing: the curtain stays until your password or code |
| The paired phone can't be read (unpaired, adapter gone, Windows error) | Nothing happens; the tray log says why |
| Windows Hello verifies you | App exits, desktop revealed, as with the right password |
| Windows Hello cancelled, or not available (no sensor, busy, not set up, turned off by policy) | The password box opens; nothing locks |
| Windows Hello fails too many times | Windows locks, as with a wrong password |
| Windows Hello prompt left unanswered for 60 s | Windows locks |
| Another app takes focus while the Hello prompt is up | Windows locks, as always |
| PC sleeps while the Hello prompt is up | The prompt is closed; on wake the curtain is as normal |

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

### Windows Hello (off until you turn it on)
In **Settings… → Windows Hello**, tick **Unlock with Windows Hello**. Settings shows whether Windows
Hello is ready on this PC in plain words. With **Go straight to Windows Hello when I click Access**
ticked (the default once Hello is on), Access opens the Windows Hello prompt over the curtain on
that monitor; **Cancel** in the prompt opens the password box, which also has a **Use Windows
Hello** button to try again. Untick it to start at the password box, with that button.

It's **off by default and never turned on automatically**, even where Windows says Hello is
available. It's a check by this app on this PC only: it asks Windows "is this the signed-in user?".
It doesn't sign in to Windows, doesn't touch the Windows lock screen or your company's MFA, and
doesn't count as an MFA check. **Don't turn it on for a PC with endpoint MFA.**

How it stays safe:
- Your face, fingerprint or Windows Hello PIN is a secret like your password, so it counts as
  one. Your password or grid code always works too.
- The prompt is drawn by Windows (`CredentialUIBroker.exe`), not by the curtain. While a check is
  under way, and only then, that window counts as the curtain's for the focus guard, and keys
  reach it so you can type your Windows Hello PIN. It's recognised by its program file in the
  Windows system folder, never by window title. Any other window taking focus still locks, and the
  blocked shortcuts stay blocked.
- The exception lasts at most 60 seconds. If nobody answers by then, Windows locks.
- Too many failed tries lock Windows, like a wrong code.

Windows Hello needs Windows 10 version 2004 or later, which is also what this version of
AttractorLock needs. The curtain log shows each check (`windows hello: …`), and if another window
takes the foreground during a check it logs that program's path.

### Bluetooth cover (off until you turn it on)
In **Settings… → Bluetooth**, tick **Cover the screen when my phone goes out of range**, pick your
phone from the devices paired with this PC (**Refresh** after pairing a new one) and choose how
many seconds it must be gone (10 to 300, 30 by default). Settings shows whether your phone is
connected right now, and warns you if Windows' own Dynamic lock is also on.

How it decides:
- Every 2 seconds the tray asks Windows whether Bluetooth is on and whether your phone is
  connected (and its signal strength when Windows has one). It only reads; it never pairs or
  connects anything.
- It **arms** only after seeing your phone connected for 10 seconds in a row. A phone that never
  keeps a link to the PC is never seen, so it never covers by mistake. Phones that only connect
  now and then work best with a live link such as Phone Link.
- Armed, your phone not connected for the chosen seconds in a row: the screen is covered
  (`--reason bluetooth`). Back within that time: nothing happens.
- Armed, Bluetooth turned off on the PC for 3 seconds: the screen is covered
  (`--reason bluetooth-off`). Someone turning Bluetooth off doesn't stop it.
- After covering it disarms, so a phone at the edge of range can't cover again and again. It arms
  again once your phone has been back for 10 seconds.
- It waits while a curtain is up, while Windows is locked and in Remote Desktop, and starts the
  count again after you unlock, after the PC wakes and after you save Settings.
- **It never removes a curtain.** Getting back in still needs your password or code (or Windows
  Hello, if you turned that on).

`settings.json` can also hold `"WeakSignalDbm"` (for example `-80`): a connected phone with a
weaker signal then counts as gone. It's unset by default because Windows reports signal strength
for an idle phone rarely. `curtain.log` gets a line for every change the tray sees (`[tray] bluetooth: near: connected`,
`away: not connected`, `radiooff: Bluetooth is off on this PC`), so a real-world test can show
how your phone behaves.

### Away report
The curtain and the tray write what happens while a curtain is up to an **away journal**,
`%LOCALAPPDATA%\AttractorLock\away.jsonl`, one JSON line per event:

```json
{"t":"2026-12-15T14:14:30+05:30","session":"9f…","kind":"wrong-code","detail":"locked"}
```

| Event | When |
|---|---|
| `covered` | a curtain came up (with how: hotkey, menu, tray icon, idle, bluetooth, bluetooth-off) |
| `access-opened`, `access-cancelled` | someone clicked Access, and cancelled |
| `wrong-code` | a wrong password or grid code, and whether Windows locked |
| `close-attempt` | Alt+F4 or another close, and whether Windows locked |
| `focus-lost` | another app took the foreground (only its process name, for example `Teams.exe`) |
| `slept`, `woke` | the PC went to sleep and woke |
| `windows-locked` | Windows locked and the curtain closed |
| `unlocked-with-secret` | your password or code (`"detail":"windows-hello"` for Windows Hello) |
| `hello-failed`, `hello-timed-out` | Windows Hello failed too many times, or its prompt was left unanswered, and whether Windows locked |
| `hello-cancelled` | the Windows Hello prompt was cancelled |
| `hello-unavailable` | Windows Hello is on in Settings but couldn't be used, with why (once per curtain) |
| `crashed`, `hung` | written by the curtain as it locks and quits |
| `killed` | written by the tray when the curtain was ended from outside |

Nothing typed is ever recorded: not the password, not part of it, not its length. The file keeps
the last 30 days (you can change this in Settings) and at most 256 KB.

The tray tells each curtain its session id, so it knows which events belong to the curtain that
just ended. If you got back in with your password, the report shows straight away. If Windows
locked, it waits until you sign back in to Windows. It only appears when something happened
(anything other than covering, sleep, wake and your own unlock, and a lock that came with sleep);
**Settings… → Away report → Every time** shows one after every curtain. Click the notification
or open **Away report…** from the tray menu for the timeline, with **Older** and **Newer** to see
earlier curtains, and **Clear history**.

Failed Windows sign-ins at the lock screen aren't visible to the app (they're in the Security
event log, which a normal user can't read), so the report stops at "Windows locked".

### Settings file
Settings live in `%APPDATA%\AttractorLock\settings.json`, next to the password file. It holds the
hotkey, auto-cover, away report, Windows Hello and Bluetooth cover choices only, never your password. It is written atomically, unknown
fields are kept, and a missing or damaged file just means the defaults.

```json
{
  "Version": 1,
  "Hotkey": "Ctrl+Break",
  "AutoCover": { "Enabled": false, "Minutes": 5, "Warn": true, "SkipWhenBusy": true },
  "AwayReport": { "ShowAlways": false, "KeepDays": 30 },
  "WindowsHello": { "Enabled": false, "TryFirst": true },
  "Bluetooth": { "Enabled": false, "DeviceId": null, "DeviceName": null, "Seconds": 30, "WeakSignalDbm": null },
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
abnormally it writes the lock it would have made to the lock log instead of locking Windows.
Test curtains and test trays write their away journal next to the lock log too (or to
`test-away.jsonl` when ticking Test mode in the menu), so test events never mix with real ones,
and a test curtain's report shows straight away, labelled [TEST]. Only a
test tray reads the `ATTRACTORLOCK_TEST_IDLE`, `ATTRACTORLOCK_TEST_SCREEN_BUSY` and
`ATTRACTORLOCK_TEST_MINUTE_MS` variables, which fake inactivity, a busy screen and a short minute,
and `ATTRACTORLOCK_TEST_BLUETOOTH_FILE` and `ATTRACTORLOCK_TEST_SECOND_MS`: Bluetooth cover then
reads your "phone" from that file (`near`, `near -70`, `away` or `off`) and its seconds are shorter.
Only a test curtain reads `ATTRACTORLOCK_TEST_FAKE_HELLO` (`verified`, `canceled`, `failed`,
`unavailable` or `hang`), which answers in place of Windows Hello so the tests need no camera, and
`ATTRACTORLOCK_TEST_HELLO_TIMEOUT_MS`, which shortens the 60-second Hello deadline.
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
