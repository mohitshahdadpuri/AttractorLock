# AttractorLock — real testing

Manual rounds with the real exe and real Windows locks, newest first. Keep your Windows password
or PIN handy. Report only what happened ("ok", "locked", "message said …"), never a password or code.

# v1.5.0 — Bluetooth cover (to do)

Needs a phone paired with the PC over Bluetooth. A phone that keeps a live link (for example with
Phone Link) works best. Install the v1.5.0 build. **No Test mode.** Claude checks
`%LOCALAPPDATA%\AttractorLock\curtain.log` (lines starting `[tray] bluetooth:`) and `away.jsonl` after each step.

| # | Do this | Expected | Result |
|---|---|---|---|
| B1 | **Settings… → Bluetooth**: tick the option, pick your phone, Save. | The status line says the phone is connected now. | |
| B2 | With the phone, walk out of range and stay away longer than the chosen seconds. | The screen is covered after about that long, not before. | |
| B3 | Leave the phone in a pocket at the desk for an hour while you work. | No cover. If it covers, send Claude the `[tray] bluetooth:` lines from `curtain.log`: they show how often Windows lost the phone. | |
| B4 | At the desk, turn on airplane mode on the phone. | The screen is covered after the chosen seconds. | |
| B5 | With the phone here for a while, turn Bluetooth off on the PC. Unlock, then look at the away report. | Covered within a few seconds; the report says "when Bluetooth was turned off". | |
| B6 | After B2, come back with the phone and wait a minute. | Nothing unlocks. Your password or code is still needed. | |
| B7 | Turn on Dynamic lock in Windows (Settings > Accounts > Sign-in options), then open **Settings…**. | The Bluetooth section warns that Dynamic lock is also on. | |

## Summary (v1.5.0)

Not run yet.

---

# v1.4.0 — Windows Hello (to do)

Needs a PC with a face camera or fingerprint reader and Windows Hello set up (Settings > Accounts >
Sign-in options), and **without endpoint MFA**. Install the v1.4.0 build. **No Test mode.**
Claude checks `%LOCALAPPDATA%\AttractorLock\curtain.log` (lines starting `windows hello:`) and
`away.jsonl` after each step.

| # | Do this | Expected | Result |
|---|---|---|---|
| H0 | Before turning anything on: cover the screen, click **Access**. | Password box as before, with no Windows Hello button. Settings shows Windows Hello off. | |
| H1 | **Settings… → Windows Hello**: read the status line, tick **Unlock with Windows Hello**, Save. | Status says "ready to use" (or why not). | |
| H2 | Cover the screen, click **Access**, look at the camera. | The Windows Hello prompt opens in front of the curtain and the curtain closes. Windows doesn't lock. | |
| H3 | Same with a fingerprint, if you have a reader. | Curtain closes. | |
| H4 | Cover, click **Access**, choose your Windows Hello **PIN** in the prompt and type it. | Keys reach the prompt; curtain closes. | |
| H5 | Cover, click **Access**, **Cancel** the prompt, then type your password or code. | Password box opens after Cancel; the code works. The away report (if shown) says Windows Hello was cancelled. | |
| H6 | Cover, click **Access**, then let someone else (or a wrong finger) fail until Windows gives up. | Windows locks. After you sign in, the report says Windows Hello didn't recognise someone. | |
| H7 | Cover, click **Access**, and leave the prompt for over a minute. | Windows locks after about 60 seconds. | |
| H8 | Cover, click **Access**, press **Win+L** while the prompt is up. Unlock Windows. | Windows locks and the curtain is gone when you sign in. | |
| H9 | With two monitors: click **Access** on the second monitor. | The prompt opens on that monitor, in front of its curtain. | |
| H10 | Turn Windows Hello off in Windows (remove face and fingerprint), cover, click **Access**. | Password box straight away, no Windows Hello button. | |
| H11 | **Settings…**: untick **Go straight to Windows Hello when I click Access**, Save. Cover, click **Access**. | Password box with a **Use Windows Hello** button, which opens the prompt. | |
| H12 | Look at `curtain.log` after H2. | If it shows a line "foreground is … (not the Hello prompt)", send Claude that path: the prompt runs in a program the curtain doesn't recognise yet. | |

## Summary (v1.4.0)

Not run yet.

---

# v1.3.0 — away report (to do)

Install the v1.3.0 build. **No Test mode.** Claude checks `%LOCALAPPDATA%\AttractorLock\away.jsonl`
after each step (it holds only what happened, never what you typed).

| # | Do this | Expected | Result |
|---|---|---|---|
| R1 | Cover the screen, click **Access**, type a **wrong** code. Unlock Windows with your PIN. | After you sign in, a notification says someone entered a wrong code at that time, so Windows locked. Clicking it opens the timeline. | |
| R2 | Cover the screen, come back and unlock with the correct code. | No report. | |
| R3 | Cover the screen and press **Alt+F4**. Unlock Windows. | Report says someone tried to close the curtain. | |
| R4 | Cover the screen, then let a Teams (or other) popup take the screen. Unlock Windows. | Report names the app, for example Teams.exe. | |
| R5 | Cover the screen and let the PC sleep (sign-in required on wake). Wake it and sign in. | Nothing alarming: no report, or only sleep and wake in the timeline. | |
| R6 | Cover, click **Access**, **Cancel**, then the correct code. | Report says someone clicked Access and cancelled. | |
| R7 | Tray menu → **Away report…**. Use **Older** and **Newer**, then **Clear history**. | Earlier curtains are listed newest first; Clear empties the list. | |
| R8 | **Settings… → Away report → Every time**, Save. Cover and unlock with the correct code. | A "Nothing happened while you were away" report. | |

## Summary (v1.3.0)

Not run yet.

---

# v1.2.0 — choosable hotkey and auto-cover (to do)

Install the v1.2.0 build over the current one. **No Test mode**, except where a step says so.
Claude checks `%LOCALAPPDATA%\AttractorLock\curtain.log` and `%APPDATA%\AttractorLock\settings.json`
after each round.

## Round A — upgrade and the new Settings window

| # | Do this | Expected | Result |
|---|---|---|---|
| A1 | After installing, look at the tray. | One notification about auto-cover being new and off. No password prompt. Tooltip says Ctrl+Break covers the screen. | |
| A2 | Press **Ctrl+Break**, unlock as usual. | Curtain as before. | |
| A3 | Right-click the tray icon → **Settings…**. | Window with a Hotkey section and an Auto-cover section (off). | |

## Round B — choose the hotkey

| # | Do this | Expected | Result |
|---|---|---|---|
| B1 | In Settings, click the hotkey box, press **Ctrl+Alt+End**, **Save**. Press **Ctrl+Alt+End**. | It covers the screen. | |
| B2 | Press **Ctrl+Break**. | Nothing happens (only the chosen hotkey covers). | |
| B3 | In the hotkey box press a combination another app owns (for example one your screenshot or chat app uses), **Save**. | Message that it's used by another app; your hotkey is still Ctrl+Alt+End and still covers. | |
| B4 | Try **Win+L**, **Shift+A** and **Ctrl+Alt+Q** in the box. | Each is refused with a message; Save keeps the old hotkey. | |
| B5 | Right-click → **Exit**, start AttractorLock from the Start Menu, press **Ctrl+Alt+End**. | The choice was kept; it covers. | |
| B6 | On a laptop without a Break key: pick a hotkey it does have. | It covers. | |
| B7 | **Reset to Ctrl+Break**, Save. | Ctrl+Break covers again. | |

## Round C — auto-cover

| # | Do this | Expected | Result |
|---|---|---|---|
| C1 | Settings → tick **Cover the screen after inactivity**, set **2** minutes, Save. Walk away for 3 minutes. | Curtain is up when you return; your password or code opens it. | |
| C2 | Wait about 1 minute 45 seconds, then move the mouse when the "Covering the screen in 15 seconds" notification shows. | No cover; the count starts again. | |
| C3 | Play a full-screen video for longer than 2 minutes without touching anything. | No cover. | |
| C4 | Sit in a Teams or Zoom call (camera or screen share on) for longer than 2 minutes without touching anything. | No cover. This checks the "display kept on" signal, which couldn't be tested automatically. | |
| C5 | Open **Set password…** and leave it open for 3 minutes. Close it. | No cover while it's open; the 2 minutes start when it closes. | |
| C6 | Close the laptop lid for a minute, reopen and unlock Windows. | No surprise cover straight after unlocking. | |
| C7 | Tray menu → **Pause auto-cover for 1 hour**, walk away 3 minutes. Then **Resume auto-cover**. | No cover while paused; the tooltip says paused. Covers again after resuming. | |
| C8 | If your PC locks itself after some minutes (screen saver or company policy), set auto-cover longer than that. | Settings shows a note that Windows locks first. | |
| C9 | Turn auto-cover off, Save. | No more covers on idle. | |

## Summary (v1.2.0)

Not run yet.

---

# v1.1.0 — grid code

Real exe, real Windows locks, **no Test mode**. Keep your Windows password or PIN handy.

The installed app is the new build (`%LOCALAPPDATA%\Programs\AttractorLock\AttractorLock.exe`).
Your old password was kept.

**Never tell Claude your anchor, path or codes.** Report only what happened ("ok", "locked",
"message said …"). Claude checks `%LOCALAPPDATA%\AttractorLock\curtain.log` and `cfg.dat` after each round.

How grid mode works: each time you click **Access**, a new 5×5 grid appears with your **anchor**
in it once. Start at the anchor, follow your **path** (U/D/L/R, wrapping round the edges), and
type the character you land on after each move. With **Shift by one** on, type the *next*
character instead (A→B, Z→A, 9→0). Case and spaces don't matter.

Tip: answers can contain the letters **O** and **I** (N→O, H→I), even though grids never show them.
Don't type the digits 0 or 1 for those.

---

## Round 1 — upgrade keeps your password

| # | Do this | Expected | Result |
|---|---|---|---|
| 1 | Look at the system tray (check behind **^**). Hover over the shield. | Shield is there. No "Set password" window popped up. Tooltip says press Ctrl+Break. | ✅ ok |
| 2 | Press **Ctrl+Break**. Click **Access**. Type your **current (old) password**, OK. | Attractor shows. Dialog says "Enter password to unlock:" with **no grid**. Curtain closes, Windows does **not** lock. | ✅ ok (log: real mode, clean exit code 0, no lock) |

## Round 2 — set up a grid code

| # | Do this | Expected | Result |
|---|---|---|---|
| 3 | Right-click shield → **Set password…** | New window: **Fixed password** (selected) and **Grid code** options. | ✅ ok |
| 4 | Choose **Grid code**. Then try these in turn and read the message under the practice grid: anchor `O`; anchor `K` with path `RD`; path `RDX`; path `RRRRRRRRR` (9 moves). | Window changes to grid fields. Messages: O/I never appear; at least 3 moves; only U, D, L, R; at most 8 moves. Practice grid shows dots. | ✅ ok |
| 5 | Enter **your real** anchor and path (3–8 moves). Leave Shift ticked (or untick it, your choice). Work out the answer to the practice grid in your head, then compare with "You would type". Click **New sample** 3–4 times and repeat, including one where the anchor is on an edge so the path wraps. Tick/untick Shift and watch the answer change. | Your answer always matches "You would type". | ✅ ok |
| 6 | Click **Cancel**. | Window closes, nothing saved (Claude checks cfg.dat is unchanged). | ✅ ok (closed as expected; cfg.dat wasn't checked between steps 6 and 7, so "nothing saved" rests on the code: Cancel never calls the store) |
| 7 | **Set password…** again → Grid code → your anchor and path → **Save**. | Toast "Grid code saved." | ✅ ok (cfg.dat rewritten 21:10:13, 234 bytes, "ALG1" header + DPAPI blob, no leftover .tmp) |

## Round 3 — unlocking with the grid

| # | Do this | Expected | Result |
|---|---|---|---|
| 8 | **Ctrl+Break** → **Access**. | Dialog says "Enter the code for this grid:" and shows a 5×5 grid, readable, nothing cut off. | ✅ ok |
| 9 | Type the correct code for that grid, OK. | Curtain closes, Windows does **not** lock. | ✅ ok (log 21:11:43, clean exit) |
| 10 | **Ctrl+Break** → **Access** → **Cancel** → **Access** again. Compare the two grids. Then type the correct code for the **second** grid. | Second grid is different (anchor somewhere else, usually). Code works, no lock. | ✅ ok (log 21:12:46, clean exit; an earlier attempt at 21:12:28 locked on a user typing slip, not a bug) |
| 11 | **Ctrl+Break** → **Access**. Type the correct code in **lowercase with spaces** between characters. | Accepted, no lock. | ✅ ok (log 21:13:25, clean exit) |
| 12 | **Ctrl+Break** → **Access** → work out the code but **don't type it**, click **Cancel** → **Access** again → type the **old** code from the first grid. | **Windows locks** (wrong code). Unlock with your Windows PIN → the curtain is gone, desktop normal. | ✅ ok (log 21:14:30: "wrong password" → SessionLock → curtain exited) |

## Round 4 — it sticks, and you can switch back

| # | Do this | Expected | Result |
|---|---|---|---|
| 13 | Right-click shield → **Exit**. Start **AttractorLock** from the Start Menu. Then **Ctrl+Break** → **Access**. | No setup window on start. Grid appears (still grid mode). Correct code works. | ✅ grid code worked (log 21:16:16, clean exit). ⚠️ The tray was not actually restarted: it is still the process started by the installer at 21:03:36. Persistence is still covered, since every curtain is a new process that reads cfg.dat afresh; only "no setup window when the tray restarts" is untested, and the next sign-in will exercise it. |
| 14 | **Set password…** → **Fixed password** → type a password twice → **Save**. **Ctrl+Break** → **Access** → that password. | Toast "Password saved." Dialog has **no grid**. Password works, no lock. | ⏭️ skipped |
| 15 | Pick the mode you want for daily use and set it with **Set password…**. Tell Claude which mode (not the secret). | Saved. | ⏭️ skipped (grid mode stays active) |

## Optional — auto-sleep in grid mode

| # | Do this | Expected | Result |
|---|---|---|---|
| 16 | With grid mode set, **Ctrl+Break** and leave the PC until it sleeps. Wake it. | Windows lock screen. After you unlock with your PIN, no curtain. | ⏭️ skipped (passed for fixed-password mode in v1.0.0; the sleep path doesn't depend on the unlock mode) |

---

## Summary (2026-10-18)

Steps 1–13 passed with real locks. Steps 14–16 were skipped. Grid mode is active on this PC.
Automated: 394 unit/integration/process tests and 19 E2E tests pass.

Not covered by real testing: switching back to a fixed password (14; unit and store tests
cover it), the tray restarting without a setup prompt (13, see note), and auto-sleep in grid mode (16).

## Findings (all fixed in v1.1.0)

- **Uninstaller race (fixed):** uninstalling v1.0.0 removed the shortcuts and the Settings entry but failed
  to delete the exe ("access denied"), because it deletes it right after killing the tray, before
  Windows releases the file. The installer had the same race when copying over a running copy.
  Both now retry for up to 10 seconds. Checked for real: an upgrade over the running app, then
  3 uninstall/reinstall cycles with the app running, all clean, with nothing left behind and cfg.dat kept.
- **Version not bumped (fixed):** Settings › Apps showed 1.0.0 for the new build. It now shows 1.1.0.
- **Wrong example in a code comment (fixed):** `GridSecret.cs` said landing on `2 W N H` gives `3 X P J`;
  shifted by one it is `3 X O I` (the README had it right). Comment only, no effect on behaviour.
