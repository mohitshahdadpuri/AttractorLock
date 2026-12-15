# AttractorLock feature plan

Plan for the next five pieces of work, written against `main` at v1.1.1 (b8cdc00). Nothing
here is built yet. Each section says what the feature is for, how it keeps the safety
promise, what changes in the code, how it is tested, and what still needs a decision.

| # | Feature | Size | PR and release |
|---|---|---|---|
| 0 | [Shared groundwork](#0-shared-groundwork): settings file, Settings window, launch reasons, tray test mode | M | PR 1, v1.2.0 |
| 5 | [Choose the hotkey](#5-choose-the-hotkey) | S | PR 1, v1.2.0 |
| 1 | [Auto-cover on an idle timer](#1-auto-cover-on-an-idle-timer) | M | PR 1, v1.2.0 |
| 2 | ["While you were away" report](#2-while-you-were-away-report) | M | PR 2, v1.3.0 |
| 3 | [Windows Hello unlock](#3-windows-hello-unlock) | M to L | PR 3, v1.4.0 |
| 4 | [Bluetooth: cover when your phone leaves, and unlocking](#4-bluetooth-cover-when-your-phone-leaves-and-unlocking) | L | PR 4, v1.5.0 (cover); unlock after a spike |

Sizes: **S** is a day or two, **M** is about a week, **L** is more than a week, each
including tests and a real-testing round. [Build order](#build-order) explains the sequence.
[Decisions](#decisions) records the answers to the questions this plan raised (decided 15 Dec 2026).

## The rules every feature keeps

These come from the existing safety model (see `CurtainController.cs` and the
[detailed guide](../AttractorLock/README.md)). A feature that can't keep them doesn't ship.

1. **Only your secret gets past the curtain.** Today that is the password or grid code. A new
   way out has to be a secret too (Windows Hello is your face, fingerprint or Windows PIN).
   Nothing based only on presence, timing or a radio signal ever removes the curtain.
2. **Every other path ends at the real Windows lock screen.** A failed new check, a timeout,
   a crash or an unexpected window all lock Windows, exactly as a wrong code does today.
3. **You can't be locked out.** The password or grid code always stays available, and the
   curtain still quits the moment Windows locks, so your Windows sign-in always gets you back.
4. **Covering is the safe direction.** Automatic triggers (idle, Bluetooth) may cover the
   screen when unsure; they may never uncover it.
5. **Test mode never locks.** Every new path gets a simulated version, and the test harness
   interlock (`CurtainProcess.Start` refuses anything without `--test`) is extended to the tray.

---

## 0. Shared groundwork

Four small pieces that features 1 to 5 all lean on. Doing them first keeps each feature PR small.

### 0a. A settings file

Today the only persistent state is `cfg.dat` (the secret). The new options need somewhere to live.

- New `AppSettings` record and `SettingsStore` class, stored as plain JSON in
  `%APPDATA%\AttractorLock\settings.json` (same folder as `cfg.dat`, same
  `ATTRACTORLOCK_DATA_DIR` override for tests).
- Nothing secret goes in it. Settings hold choices (hotkey, idle minutes, paired device id,
  "use Windows Hello"), never passwords, keys or codes.
- Writes copy the `PasswordStore` pattern: temp file, flush, read back, rename.
- A missing file means defaults. A damaged file means defaults plus one tray balloon
  ("Settings were damaged and have been reset"), never a crash and never a refusal to start.
  Unknown fields are kept on save, so an older build doesn't wipe a newer build's settings.
- A `Version` field from day one, so later changes can migrate.
- The tray reads it at start and after every save. The curtain reads it once at start (it
  needs the Hello and away-journal settings).

Who can change settings: anyone at the unlocked desktop, which is fine, because anyone at the
unlocked desktop already has your session. The curtain is what stops them getting there.

### 0b. A Settings window

The tray menu is getting long. Add **Settings…** to the tray menu, a WinForms dialog in the
style of `PasswordSetupForm`, with one section per feature: Hotkey, Auto-cover, Away report,
Windows Hello, Bluetooth. **Set password…** stays where it is. Each section shows its current
state in plain words ("Windows Hello isn't set up on this PC"), so nobody has to guess why an
option is greyed out.

### 0c. Launch reasons and a curtain session id

Today the tray starts the curtain with `--curtain [--test]`. Add two arguments:

- `--reason hotkey|menu|tray-doubleclick|idle|bluetooth` so the curtain log and the away
  report can say why the screen was covered.
- `--session <guid>`, a fresh id per curtain, so the tray can find that curtain's events
  afterwards (feature 2).

`CommandLineOptions.Parse` and its tests grow accordingly. Unknown values are ignored, never fatal.

The tray also gets one helper for automatic launches, `TryAutoLaunch(reason)`, which differs
from `LaunchCurtain()` in two ways: it never opens the **Set password** dialog (it just skips
and balloons once if no valid password is saved), and it does nothing while the Windows
session is locked or disconnected (the tray starts listening to `SystemEvents.SessionSwitch`).
Launching a curtain onto a locked session would leave it fighting for focus on a desktop
nobody can see.

### 0d. Tray test mode and harness

E2E tests today start the curtain directly. Features 1, 2, 4 and 5 live in the tray, so the
tray needs the same safety interlock:

- `AttractorLock.exe --test` (with no `--curtain`) starts the tray with Test mode forced on and the menu item
  locked, so every curtain it launches gets `--test`, and the tray's own
  `Native.LockWorkStation()` call on an abnormal curtain exit becomes a logged no-op.
- A `TrayProcess` test helper, mirroring `CurtainProcess`, that refuses to start a tray
  without `--test` and points it at a throw-away data folder.
- A test seam for time and input: the idle and Bluetooth monitors take an `IClock` and an
  `IIdleSource` / `IPresenceSource`, so unit tests can drive them without waiting minutes.
  In `--test` mode only, an environment variable can swap in a fake source for E2E tests.

### 0e. Target framework (needed by features 3 and 4 only)

Windows Hello and Bluetooth are WinRT APIs. Using them from .NET 8 means changing
`<TargetFramework>` from `net8.0-windows` to `net8.0-windows10.0.19041.0`. That raises the
minimum to Windows 10 version 2004, which every supported Windows 10 build already meets, and
adds a few MB to the single-file exe. Do this in the PR for feature 3, not earlier, and check
that `PublishSingleFile` and the installer still behave.

---

## 1. Auto-cover on an idle timer

### Goal

> As someone who sometimes walks away without pressing the hotkey, I want the curtain to come
> up by itself after a few minutes of no keyboard or mouse input, so the day I forget, my
> session isn't left open.

### How it fits the safety model

It only ever covers. It changes nothing about how the curtain is removed. If the
auto-launched curtain can't take the foreground (Windows sometimes refuses focus to a process
that wasn't started from user input), the existing startup grace keeps trying for 2 seconds
and then the focus guard locks Windows. That is the safe outcome, and it's worth knowing that
it can happen: an idle cover may occasionally end as a real Windows lock.

### Design

- **Where:** a new `IdleMonitor` class owned by `TrayContext`, ticking every 5 seconds on a
  WinForms timer. Pure decision logic in a separate `IdlePolicy` class so it can be unit-tested
  without Win32, the same split as `CurtainController` and `CurtainSession`.
- **Idle signal:** `GetLastInputInfo` (user32), compared with `Environment.TickCount` using
  unsigned 32-bit arithmetic so the 49.7-day wrap doesn't trigger a false cover.
- **Trigger:** idle for at least N minutes, then `TryAutoLaunch("idle")` from 0c.
- **Warning before covering (optional, on by default):** at N minutes minus 15 seconds, show a
  tray balloon "Covering the screen in 15 seconds. Move the mouse to cancel." Any input in
  that window resets the timer. Balloons can be suppressed by Focus Assist, so the cover must
  not depend on the warning having been seen.
- **Don't cover while you're watching or presenting (on by default):**
  - `SHQueryUserNotificationState` (shell32) reports `QUNS_PRESENTATION_MODE`,
    `QUNS_RUNNING_D3D_FULL_SCREEN` and `QUNS_BUSY` (a full-screen app). Skip covering in those
    states.
  - Video players and call apps keep the display on with `SetThreadExecutionState(ES_DISPLAY_REQUIRED)`.
    `CallNtPowerInformation(SystemExecutionState)` (powrprof) should expose that without admin
    rights. This needs a short spike to confirm it reflects other processes' requests on
    Windows 10 and 11; `powercfg /requests` would, but it needs admin, so it's not an option.
  - If neither check is reliable on some machine, the fallback is simply the timer, and the
    user can turn auto-cover off.
- **Pause while:** a curtain is already up, the session is locked or disconnected, the tray is
  showing a modal dialog of its own (Set password, Settings), and for one full idle period
  after a curtain closes (the unlock itself was input, but this avoids an immediate re-cover
  if the input clock lags).
- **Relationship with Windows' own timers:** read the screen-saver timeout and "on resume,
  display logon screen" (`SystemParametersInfo` `SPI_GETSCREENSAVETIMEOUT`,
  `SPI_GETSCREENSAVESECURE`) and the machine inactivity limit policy
  (`HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System\InactivityTimeoutSecs`).
  If Windows will lock first, Settings says so ("Windows locks this PC after 10 minutes, so set
  this shorter to get the curtain instead"). It doesn't change Windows settings itself.

### Settings and UX

| Setting | Default | Range |
|---|---|---|
| Cover the screen after inactivity | Off (decision 1) | |
| Minutes | 5 | 1 to 60 |
| Warn 15 seconds before | On | |
| Not while a video, call or presentation is on screen | On | |

The tray tooltip shows "covers after 5 min idle" when it's on. The menu gets a quick
**Pause auto-cover for 1 hour** item for meetings at your own desk.

### Edge cases

- **Sleep:** if the PC sleeps before the idle timer fires, nothing happens; on wake the timer
  starts fresh. If the curtain is up when the PC sleeps, today's behaviour applies unchanged.
- **Remote Desktop:** `GetLastInputInfo` follows the session that the tray runs in. Auto-cover
  in an RDP session covers the remote session's screen, not the local one. It pauses while
  `SystemInformation.TerminalServerSession` is true (decision 2).
- **Mouse-jiggler apps and some drivers** inject input and reset the idle clock, so
  auto-cover never fires. That's the user's choice; Settings can't detect it.
- **Test mode:** idle covers launch test curtains like any other launch.
- **Policy-disabled locking:** unchanged; the auto-launched curtain stays up and the password works.
- **Multi-monitor:** nothing new; the curtain already covers every monitor.

### Tests

- Unit: `IdlePolicy` with a fake clock and fake idle source: fires at N, warns at N minus 15 s,
  resets on input, respects every pause condition, handles the tick-count wrap.
- Unit: settings round trip and range clamping.
- Tray E2E (0d): tray in `--test` mode with a fake idle source set to "idle for N minutes"
  launches a test curtain with `--reason idle`; with the presentation flag set, it doesn't.
- Real testing rows: 2-minute timer, walk away, curtain is up when you return; move the mouse
  during the warning, no cover; play a full-screen video for longer than N, no cover; a Teams
  or Zoom call, no cover; timer fires while a Set password dialog is open, no cover; laptop lid
  closed and reopened, no surprise cover.

### Size

M. About four new files (`IdleMonitor`, `IdlePolicy`, `NativeIdle` P/Invokes, settings
section) plus changes to `Program.cs` (`TrayContext`).

---

## 2. "While you were away" report

### Goal

> As someone who comes back to a desk where Windows is locked, I want to know whether that's
> because someone tried to get in, so I'm not left guessing.

Today a wrong code, Alt+F4 or another app taking focus all end at the Windows lock screen, and
when you come back you can't tell which one it was. `curtain.log` has the reason, but nobody
reads a log file.

### How it fits the safety model

It's read-only reporting. It adds no way past the curtain. Two privacy rules apply:

- Never record what was typed, its length, or any part of a secret or grid answer.
- No camera, microphone or screenshots. (An opt-in "intruder photo" is listed as an open
  question, with a recommendation not to build it now.)

### Design

**An away journal, separate from the diagnostics log.** `curtain.log` is free text that gets cut
in half when it grows, so it's the wrong thing to parse. Add `AwayJournal`, which appends one
JSON line per event to `%LOCALAPPDATA%\AttractorLock\away.jsonl`:

```json
{"t":"2026-12-15T14:14:30+05:30","session":"9f…","kind":"wrong-code","detail":"locked"}
```

Events, all written by code that already exists at those points:

| Event | Written by | Notes |
|---|---|---|
| `covered` | curtain at start | with the launch reason from 0c |
| `access-opened`, `access-cancelled` | `CurtainSession.OnAccessRequested` | counts attempts that didn't submit |
| `wrong-code` | `CurtainController.PasswordSubmitted` | with whether the lock was accepted or refused by policy |
| `close-attempt` | `CurtainController.CloseRequested` | Alt+F4 and similar |
| `focus-lost` | `CurtainController.ForegroundSample` | with the foreground **process name only** (for example `Teams.exe`), because most of these are false locks caused by an app popping up, and the name tells you which |
| `hello-failed`, `hello-cancelled` | feature 3 | |
| `slept`, `woke` | `CurtainSession.OnPowerModeChanged` | |
| `windows-locked` | `CurtainSession.OnSessionSwitch` | the curtain's last line before it quits |
| `unlocked-with-secret` | `CurtainController` on correct secret | |
| `crashed`, `hung`, `killed` | tray, from the exit code in `OnCurtainExited` | the curtain can't write these itself |

Writing never throws and never blocks the UI thread, the same rule as `CurtainLog`. The file
is capped (keep the last 30 days or 256 KB, whichever is smaller) and is removed by
`uninstall.ps1 -RemoveData`.

**When the tray shows it.** The tray passed the `--session` id, so it knows which events
belong to the curtain that just ended.

- Curtain closed with the correct secret: show the report straight away, if there's anything
  to report.
- Curtain closed because Windows locked: wait for `SessionSwitchReason.SessionUnlock` in the
  tray, then show it. (This is the main case: you come back to a locked PC, sign in to
  Windows, and the report is waiting.)
- Curtain died (crash, hang, killed): the tray writes the event, then shows the report after
  the Windows unlock that follows.

**What it looks like.** A tray balloon with a one-line summary, for example
"While you were away (2:02 to 2:41 PM): someone entered a wrong code at 2:14 PM, so Windows
locked." Clicking it opens a small **Away report** window listing the timeline, with a
"Show previous" control for older sessions. The same window is reachable from the tray menu.

"Something to report" means anything other than covered, slept, woke and unlocked-with-secret.
A setting can make it show every time instead.

### Settings and UX

| Setting | Default |
|---|---|
| Show a report when I come back | Only when something happened |
| Keep the history for | 30 days |
| Clear history | button |

### Edge cases

- **Tampering:** someone would need your desktop to edit the journal, which is what the
  curtain prevents, so the report is as trustworthy as the curtain itself.
- **Failed Windows sign-ins at the lock screen** aren't visible to the app: they're in the
  Security event log (event 4625), which a normal user can't read. The report says "Windows
  locked at 2:14 PM" and stops there. Not planned.
- **Several curtains before you look:** the balloon summarises the latest; the window shows all.
- **Test mode:** events are written to a journal next to the test lock log, and the report
  labels them "[TEST]".
- **Multi-monitor:** the report window opens on the primary monitor.
- **Sleep with "Require sign-in on wake":** Windows locks as it sleeps, the curtain writes
  `slept` and `windows-locked`, and the report shows nothing alarming.

### Tests

- Unit: journal writer (never throws, caps size, keeps unknown lines), summary builder (which
  events count as "something happened", wording for each), session-id filtering.
- Unit: controller tests extended so each decision point emits the right event.
- E2E (curtain in `--test`): wrong code, Alt+F4, focus stolen, cancel then correct code; check
  the journal lines after each.
- Tray E2E: tray in `--test` mode, curtain simulated-locks, then a simulated SessionUnlock;
  the report balloon appears with the right text.
- Real testing rows: wrong code, unlock Windows, report appears and names the time; correct
  code with nothing else, no report; Alt+F4, report says "close attempt"; a Teams popup steals
  focus, report names Teams.exe; sleep and wake with sign-in required, no alarming report.

### Size

M. New `AwayJournal`, `AwaySummary`, `AwayReportForm`; small hooks in `CurtainController`,
`CurtainSession` and `TrayContext`.

---

## 3. Windows Hello unlock

### Goal

> As someone with a face camera or fingerprint reader, I want to look at the camera or touch
> the sensor to get past the curtain, so coming back takes a second and there's nothing for
> anyone to watch me type.

### How it fits the safety model

Windows Hello is a secret you hold (your face, fingerprint, or your Windows Hello PIN as
Windows' own fallback), so rule 1 holds. Outcomes map onto the existing controller:

| Hello result | Curtain does | Same as today's |
|---|---|---|
| `Verified` | exits cleanly | correct password |
| `Canceled` | stays up | Cancel button |
| `RetriesExhausted` | locks Windows | wrong code |
| `DeviceBusy`, `DeviceNotPresent`, `NotConfiguredForUser`, `DisabledByPolicy` | stays up, shows the password box | (new) |
| No answer within 60 seconds | locks Windows | hang |

The password or grid code is always one click away. Hello is never the only way out.

**Relationship with endpoint MFA.** The README says this app exists for desks with endpoint
MFA, where a Windows lock means a slow MFA sign-in. Hello on the curtain is a local check by
this app; it doesn't sign in to Windows, doesn't touch the credential provider, and neither
satisfies nor bypasses the MFA on the Windows lock screen, because the Windows session was
never locked. Two practical consequences:

- If the company uses Windows Hello for Business as its MFA, Hello is already set up and this
  feature just works.
- If a third-party MFA product has Hello turned off by policy, `CheckAvailabilityAsync` returns
  `DisabledByPolicy`, the Hello option is hidden and the curtain behaves exactly as today.

**Decided (decision 7): a local Hello check is not acceptable on endpoint-MFA desks.** So
Hello ships **off by default** and is never turned on automatically, even where Windows reports
it as available. It's an opt-in for PCs without endpoint MFA, and the Settings section says
plainly that it's a local check that doesn't satisfy the company's MFA. On an endpoint-MFA desk
the curtain behaves exactly as today: password or grid code only.

### The hard part: Windows shows the Hello prompt, not us

The Hello prompt is drawn by a Windows process (CredentialUIBroker.exe on current builds;
confirm in the spike), not by the curtain. Two existing protections would fight it:

1. **The focus guard** locks Windows when anything other than the curtain has the foreground for
   more than 250 ms. The Hello prompt would trigger that instantly.
2. **The keyboard hook** swallows every key while the foreground isn't ours, so the user
   couldn't type their Hello PIN in Windows' fallback.

The fix is a narrow, timed exception rather than turning the guards off:

- `CurtainController` gets a `HelloPending` state, entered only when the user clicks
  "Use Windows Hello", with a hard 60-second deadline.
- While `HelloPending`, a foreground window counts as "ours" only if it belongs to the Hello
  broker process, checked by image path under `%SystemRoot%\System32` (not by window title,
  which anyone can set). Any other foreground still locks after 250 ms, as today.
- `KeyFilter` gets the same exception: keys pass to the broker process only during
  `HelloPending`. The blocked shortcuts (Win, Alt+Tab, Esc and so on) stay blocked.
- Leaving `HelloPending` (result, cancel or deadline) restores both guards immediately.

That keeps the attack surface to "a Windows system dialog is in front for up to 60 seconds",
and the dialog's only outcomes are the ones in the table.

### Design

- `IHelloVerifier` interface with `CheckAvailabilityAsync()` and `VerifyAsync(hwnd, message)`;
  `WindowsHelloVerifier` implements it with `Windows.Security.Credentials.UI.UserConsentVerifier`.
- Desktop apps must parent the prompt to a window, otherwise it can open behind the topmost
  curtain. Use `IUserConsentVerifierInterop.RequestVerificationForWindowAsync` with the handle
  of the curtain window whose Access button was clicked (one per monitor today).
- `InputDialog` gains a **Use Windows Hello** button. If Settings says "Try Windows Hello first",
  clicking Access goes straight to the Hello prompt, and cancelling it shows the password box.
- In `--test` mode only, `ATTRACTORLOCK_FAKE_HELLO=verified|canceled|failed|unavailable|hang`
  swaps in a fake verifier so E2E tests don't need a camera. A unit test proves the fake is
  impossible to select in real mode.
- Settings section: "Unlock with Windows Hello", "Try it first when I click Access", and the
  availability in plain words.

**An option to consider, not recommended for the first version:**
`KeyCredentialManager` (Hello-protected key pair) instead of `UserConsentVerifier`. At setup
the app creates a key; at unlock it signs a fresh random challenge and checks the signature
with the stored public key. That proves the specific enrolled Hello key was used rather than
trusting a yes/no answer. In this threat model the extra proof buys little (anyone able to fake
the answer inside the process already has your desktop), and `KeyCredentialManager` has no
documented window-parenting interop for desktop apps, so its prompt may open behind the
curtain. Worth revisiting if feature 4's phone unlock goes the passkey route.

### Edge cases

- **Multi-monitor:** the prompt parents to the window whose Access was clicked.
- **Camera covered or lid closed with an external monitor:** face fails, fingerprint or PIN
  still offered by Windows; the password box is always there.
- **Sleep during the prompt:** `Suspend` cancels the pending verification and leaves
  `HelloPending`; on resume the curtain is in its normal state.
- **Windows locks during the prompt** (Win+L, policy timeout): the curtain quits as today.
- **Policy-disabled locking:** a `RetriesExhausted` lock is refused, the curtain stays up,
  the password still works.
- **Grid mode:** Hello sits alongside the grid code in the same way as alongside a password.

### Tests

- Unit: controller `HelloPending` transitions for every result, the 60-second deadline, focus
  samples from the broker versus another process, `KeyFilter` broker exception on and off.
- E2E (fake verifier): verified exits cleanly; canceled stays up and the password still
  works; failed locks; hang locks after the deadline (with a shortened deadline in test mode);
  another app stealing focus during `HelloPending` still locks.
- Real testing rows (needs a Hello-capable PC): face unlock; fingerprint unlock; Windows PIN
  through the Hello fallback; cancel then password; three failed fingerprints lock Windows;
  Hello disabled in Settings > Accounts, the button disappears; a second monitor's Access
  button; Win+L during the prompt.

### Size

M to L, mostly because of the focus and keyboard exception and its tests. Includes the
target-framework change (0e).

---

## 4. Bluetooth: cover when your phone leaves, and unlocking

Bluetooth can work in two directions. They're very different, so they're planned separately.

### 4a. Cover when your phone leaves (recommended)

> As someone who always has my phone with me, I want the curtain to come up when my phone goes
> out of range, so walking away is enough.

This is in the safe direction (it only covers), and it's what Windows' own **Dynamic lock**
does, except Dynamic lock locks Windows, which on an endpoint-MFA desk is the slow path this
app exists to avoid.

**Design**

- Settings: "Cover when this device goes out of range" with a picker of paired Bluetooth
  devices (`BluetoothDevice.GetDeviceSelectorFromPairingState(true)`). The device id goes in
  `settings.json`.
- `BluetoothPresenceMonitor` in the tray uses a `DeviceWatcher` on that device, requesting
  `System.Devices.Aep.IsPresent`, `System.Devices.Aep.IsConnected` and
  `System.Devices.Aep.SignalStrength`, plus `BluetoothDevice.ConnectionStatusChanged`.
- Decision logic in a pure `PresencePolicy`: cover when the device has been not connected, or
  below the signal threshold, for N seconds in a row (default 30), then `TryAutoLaunch("bluetooth")`.
  Arm again only after the device has been back and strong for a while, so a phone hovering
  at the edge of range doesn't re-cover every few seconds.
- Honest expectations: phones drop and re-make Bluetooth connections to save battery, signal
  readings for paired-but-idle devices update slowly and are noisy, and both vary a lot by phone
  and adapter. Connection state works best when the phone keeps a live link to the PC (for
  example through Phone Link). The first PR should be a measuring spike on your own phone and
  PC: log presence, connection and signal for a day of normal use, then pick defaults from the data.
- If the user also has Windows Dynamic lock on
  (`HKCU\Software\Microsoft\Windows NT\CurrentVersion\Winlogon\EnableGoodbye` = 1), Settings
  warns that Windows will lock about 30 seconds after the curtain covers.

**Edge cases**

- **Bluetooth turned off or adapter missing:** at start, the option shows "Bluetooth is off" and
  doesn't arm. If the radio goes off while armed, the curtain covers (decision 8), and every
  unlock method you've configured (password or grid code, and Windows Hello if you turned it
  on) still works. The away report records "Bluetooth turned off" as the reason, so a cover
  after toggling airplane mode at your desk isn't a mystery.
- **Someone keeps your phone's signal present** (or you leave the phone on the desk): no cover,
  but the hotkey and idle timer still work. It can only fail to cover, never uncover.
- **Sleep:** the monitor pauses while the PC sleeps and on wake waits for one full N seconds
  before deciding.
- **Test mode:** a fake presence source (0d) drives tray E2E tests.

**Tests**

- Unit: `PresencePolicy` with scripted presence and signal sequences (drop, flap at the edge,
  come back, radio off).
- Tray E2E with the fake source: device lost for N seconds launches a test curtain with
  `--reason bluetooth`; a short blip doesn't.
- Real testing rows: walk out of range with the phone, curtain is up within N seconds plus a few;
  phone in a pocket at the desk for an hour, no false covers; airplane mode on the phone; PC
  Bluetooth off; Dynamic lock on, warning shown.

**Size:** M for 4a alone, plus the spike.

### 4b. Unlocking with the phone

> When I come back with my phone, the curtain should go away.

**Unlocking on proximity alone breaks rule 1, so it's not recommended.** A radio signal is not a
secret. Anyone holding your phone, a phone left in a bag by the desk, or a Bluetooth relay
between your phone and the PC would open the curtain. The realistic options are:

| Option | Keeps rule 1? | Effort | Notes |
|---|---|---|---|
| A. Phone in range removes the curtain | No | S | Not recommended, for the reasons above. |
| B. Phone in range opens the unlock prompt for you | Yes | S | Convenience only: when the phone comes back, the curtain brings up the Hello prompt (feature 3) or the password box, so you don't have to click Access. Still needs your secret. |
| C. Phone as a passkey via Windows' WebAuthn API | Yes | M to L | `webauthn.dll` on Windows 11 can use a phone as a passkey over the "hybrid" transport (QR code once, then a linked phone, with a Bluetooth proximity check built in). You'd unlock the curtain by approving on the phone with its own fingerprint or face. This is a real secret (a key in the phone's secure hardware) plus proximity. Needs a spike to confirm a desktop app can use its own relying-party id and that the prompt behaves over the topmost curtain; it's another system dialog, so it reuses feature 3's `HelloPending` exception. |
| D. A custom companion phone app | Yes | L | An Android app holding a key in the phone's keystore; the PC sends a fresh challenge over Bluetooth LE, you approve with the phone's biometric, the app signs it, the PC checks the signature. Full control, but two apps to build, pair and keep secure. (Microsoft's old Companion Device Framework is deprecated, so it's not an option.) |

**Decided (decision 9): proximity alone (option A) never unlocks.** Plan: ship 4a, add option B
straight after (it's small and keeps the rule), and run a short spike on option C after
feature 3 lands, because it reuses feature 3's prompt handling and gives a real "unlock with my
phone" without building a phone app. Keep D as the fallback if C doesn't work out. Because
Hello is off on endpoint-MFA desks (decision 7), option B there opens the password or grid box
rather than the Hello prompt.

---

## 5. Choose the hotkey

### Goal

> As someone whose laptop has no Break key, I want to pick my own shortcut for covering the
> screen.

`TrayContext` registers Ctrl+Break (`VK_CANCEL`) and Ctrl+Pause as a fallback, hard-coded. On
many laptops neither exists without an Fn combination.

### How it fits the safety model

The hotkey only covers. It's registered by the tray on the normal desktop and has no effect
inside the curtain, where the keyboard hook decides what gets through.

### Design

- `Hotkey` record (modifiers + virtual key) with `Parse`, `ToString` ("Ctrl+Alt+End") and
  `Validate`, in a pure class so every rule is unit-tested.
- Settings section with a capture box: click it, press the combination, see it written out.
  A **Reset to Ctrl+Break** button.
- Validation:
  - At least one of Ctrl, Alt or Win, unless the key is one that never types text (F13 to F24,
    Pause, Scroll Lock).
  - Shift alone plus a character key is refused (it would capture a capital letter).
  - Combinations Windows reserves are refused with a clear message: Win+L, Ctrl+Alt+Del,
    Ctrl+Shift+Esc, Alt+Tab, Win+Tab.
  - `RegisterHotKey` is tried before saving. If it fails ("used by another app"), the old hotkey
    stays registered and the dialog says so.
- The Ctrl+Pause fallback is registered only while the default Ctrl+Break is chosen.
- Applied immediately: unregister the old one, register the new one, no restart.
- Everything that says "Ctrl+Break" uses the current hotkey: the **Launch now** menu item, the
  tray tooltip, and the "HOTKEY IN USE" warning. READMEs say "your hotkey (Ctrl+Break by default)".
- One hotkey only. A second slot (for a laptop keyboard plus a docked one) isn't planned (decision 10).

### Edge cases

- **Hotkey taken at sign-in** by an app that started first: today the tooltip says "HOTKEY IN
  USE, use the menu". Keep that, name the hotkey, and add a balloon pointing to Settings.
- **Keyboard layouts:** store the virtual-key code, not the character, and show the name
  Windows gives it (`GetKeyNameText`) so non-US layouts read correctly.
- **Settings file damaged:** falls back to Ctrl+Break (0a).

### Tests

- Unit: parse, format and validate for every rule above, including reserved combinations and
  layouts; settings round trip.
- Tray E2E: tray in `--test` mode with a custom hotkey in its settings file; `SendInput` the
  combination; a test curtain appears with `--reason hotkey`. The old Ctrl+Break no longer launches.
- Real testing rows: pick Ctrl+Alt+End, it covers; pick a combination another app owns, the
  error appears and the old hotkey still works; restart the tray, the choice is kept; a laptop
  without a Break key.

### Size

S, after the groundwork.

---

## Build order

Decided 15 Dec 2026 (decision 11): the idle cover and the choosable hotkey go in the first PR,
and every other feature follows in its own PR, one at a time.

1. **PR 1: groundwork (0a to 0d), choose the hotkey (5) and auto-cover on idle (1).** The hotkey
   proves the settings file, the Settings window and the tray test harness on something simple;
   idle cover adds the automatic-launch path (`TryAutoLaunch`) that feature 4a reuses. Release
   **v1.2.0** after a real-testing round.
2. **PR 2: away report (2).** By now there are several launch reasons worth reporting, and
   feature 3 can add Hello events to an existing journal. Release **v1.3.0**.
3. **PR 3: Windows Hello (3),** off by default (decision 7). Includes the target-framework change
   and the foreground and keyboard exception that 4b option C would reuse. Release **v1.4.0**.
4. **PR 4: Bluetooth cover (4a),** after the measuring spike, then option B in a small follow-up.
   Release **v1.5.0**.
5. **Spike on phone unlock (4b, option C)**, then decide between C and D.

Each PR updates `README.md`, `AttractorLock/README.md` (the behaviour table) and adds a
section to `REAL_TESTING.md` for its real-lock round, as v1.1.0 did.

## Decisions

Answered 15 Dec 2026. Where the answer was "as recommended", the plan's recommendation stands.

| # | Question | Decision |
|---|---|---|
| 1 | Auto-cover default (1) | Off for everyone, with a one-time balloon after the upgrade pointing to Settings. |
| 2 | Auto-cover in Remote Desktop sessions (1) | Paused while in a Remote Desktop session. |
| 3 | Warning before an idle cover (1) | Keep the 15-second balloon, on by default. |
| 4 | Does a cancelled Access dialog count as "something happened" (2) | Yes, since it means someone clicked Access. |
| 5 | Intruder photo (2) | Not now. No camera, microphone or screenshots. |
| 6 | Go straight to Windows Hello when you click Access (3) | Yes, when the user has turned Hello on; Cancel falls back to the password box. |
| 7 | Is a local Hello check acceptable on endpoint-MFA desks (3) | No. Hello ships off by default and is opt-in only (see feature 3). |
| 8 | Bluetooth radio switched off while armed (4a) | Cover, and still allow every other configured unlock method. |
| 9 | Proximity alone never unlocks (4b) | Agreed. Option B after 4a, then a spike on option C. |
| 10 | Second hotkey slot (5) | No. |
| 11 | Release slicing | Idle cover and choosable hotkey (with the groundwork) in the first PR, then each other feature in its own PR. |
