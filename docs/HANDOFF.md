# Handoff: feature build, end of Dec 15 2026

Where the build of docs/FEATURE_PLAN.md stopped, and how to pick it up. Delete this file once all
four PRs are merged.

## The four PRs (stacked, merge in this order)

| # | Branch | Base | Version | State | CI on the latest push |
|---|---|---|---|---|---|
| #4 | `claude/project-thread-jwnqun` | main | 1.2.0 | Ready for review | Build and test: pass. E2E: pass (a6f7001) |
| #5 | `claude/project-thread-jwnqun-away` | #4's branch | 1.3.0 | Ready for review | Build and test: pass. E2E: **fail**, 21 of 27, all "Timed out waiting for curtain window" (0804cc4) |
| #6 | `claude/project-thread-jwnqun-hello` | #5's branch | 1.4.0 | Ready for review | Build and test: pass. E2E: **fail**, 1 of 35 (61995b2) |
| #7 | `claude/project-thread-jwnqun-bluetooth` | #6's branch | (still 1.4.0) | **Draft, unfinished** | See the PR |

Merge #4, then #5, then #6, then #7. After each merge GitHub retargets the next PR to main.
Nothing has been merged. CI was never started by hand. Nobody is watching the PRs overnight:
the session that picks this up should subscribe to #4 to #7 again before pushing.

## Known CI failures

1. **#5 E2E, curtain window never appears.** Every test that starts a curtain timed out after
   10 s. #6 contains all of #5's code and the same tests pass there, so this is either runner
   flakiness (WebView2 or desktop session on that run) or something #6 fixed by accident.
   Next step: look at the run's curtain.log if the job uploads it; otherwise diff
   `CurtainSession.cs` and `Program.cs` between the two branches. A push to #5 starts a new run;
   don't start one by hand.
2. **#6 E2E, `TrayE2ETests.KilledCurtain_TestTrayLogsInsteadOfLocking`.** Expected journal
   `["covered", "killed"]`, got `["killed"]`. A race: the test kills the curtain before the curtain
   has written its "covered" event. Fix the test, not the app: wait until the journal has the
   "covered" line (or the curtain window exists) before killing it. This test exists since #5, so
   the fix belongs on #5's branch and then merges up through #6 and #7.

## What's done per feature

- **Groundwork + choosable hotkey + idle cover (#4):** settings.json store, hotkey capture and
  registration, idle monitor with warning, busy-screen skip, pause for an hour, tray Settings
  window, test hooks. Docs updated.
- **Away report (#5):** away.jsonl journal written by curtain and tray, headline and timeline,
  balloon after unlock, report window, keep-days trim, clear history. Docs updated.
- **Windows Hello (#6):** off by default, try-first option, Hello prompt allowed in front of the
  curtain only while a check is pending and only if it's `CredentialUIBroker.exe` in the system
  folder, 60 s timeout locks, failure locks, cancel falls back to the password box. TFM moved to
  `net8.0-windows10.0.19041.0`. Docs updated. Fake verifier via `ATTRACTORLOCK_TEST_FAKE_HELLO`
  (the plan named it `ATTRACTORLOCK_FAKE_HELLO`; all test vars now share the `ATTRACTORLOCK_TEST_` prefix).

## Bluetooth cover (#7): done and left

Done (compiles; existing 474 portable unit tests pass on Linux):
- `BluetoothCover.cs`: `PresencePolicy` (arms after 10 s near; covers after N seconds away, or 3 s
  of Bluetooth off while armed; disarms after covering; unknown changes nothing; `Restart()`),
  `BluetoothMonitor` (tray timer, pauses while curtain up / Windows locked / Remote Desktop, logs
  every change as `[tray] bluetooth: ...`), `FilePresenceSource` for tests, `DynamicLock.IsOn()`.
- `BluetoothPresenceSource.cs`: WinRT polling every 2 s (radio state, `ConnectionStatus`, optional
  signal strength), paired device list, one-shot check for Settings. Reads only.
- `AppSettings.Bluetooth` (`Enabled`, `DeviceId`, `DeviceName`, `Seconds` 10..300 default 30,
  optional `WeakSignalDbm`).
- New cover reason `bluetooth-off`; journal text " when Bluetooth was turned off".
- Tray wiring: monitor created, restarted on curtain exit, unlock, wake and after Settings; tray
  tooltip line. Test hooks `ATTRACTORLOCK_TEST_BLUETOOTH_FILE` and `ATTRACTORLOCK_TEST_SECOND_MS`.
- Settings window "Bluetooth" group: enable, phone picker with Refresh, seconds, live status,
  Dynamic lock warning, the "never unlocks" note. Save refuses "on" with no phone picked.

Left, in order:
1. Unit tests in a new `AttractorLock.Tests/BluetoothCoverTests.cs`: PresencePolicy (never armed
   never covers, drop for N seconds covers, a blip shorter than N doesn't, flapping at the edge,
   radio off while armed, radio off while not armed, weak signal counts as away, unknown changes
   nothing, restart resets counts but keeps armed, disarm after cover), FilePresenceSource parsing,
   settings normalize/clamp/round trip, `CommandLineOptions` accepts `bluetooth-off`, journal text.
   Add `BluetoothCover.cs` and the test file to the Linux runner's compile list if you use one.
2. Tray E2E in `TrayE2ETests.cs` with the file source and `ATTRACTORLOCK_TEST_SECOND_MS=100`
   (settings.json with Bluetooth on and `DeviceId: "test-device"`): near then away for N seconds
   launches a curtain with `reason bluetooth`; a short away doesn't; near then `off` launches with
   `reason bluetooth-off`; never near never launches. Never send Ctrl+Break in tests.
3. Version 1.5.0 in the csproj.
4. Docs: README (Use row, a "Bluetooth cover (opt-in)" section, safety row "phone near never
   unlocks"), AttractorLock/README.md (behaviour rows, settings JSON `"Bluetooth": {...}`, test
   vars, journal reason), REAL_TESTING.md v1.5.0 round (below).
5. Fill the PR body (Before/After/How, "PR 4 of 4, merge #4, #5, #6 first"), mark ready for review.
6. Later, not in this PR: option B (phone near opens the unlock prompt) from the plan.

## Manual checks Mohit needs on his PC

Already in REAL_TESTING.md: rounds A to C and R1 to R8 (hotkey, idle cover, away report) and
H0 to H12 (Windows Hello). H12 matters most: if the Hello prompt isn't `CredentialUIBroker.exe`,
the curtain locks instead of showing it, and curtain.log names the real path to allow.

To add for v1.5.0 (Bluetooth), after #7 is finished:
- B1 pair the phone, turn the option on, pick it, Settings says "connected now".
- B2 walk out of range: covers after the chosen seconds, not before.
- B3 phone in a pocket at the desk for an hour: no cover (if it covers, send the
  `[tray] bluetooth:` lines from curtain.log; that's the measuring data the plan asks for).
- B4 airplane mode on the phone: covers.
- B5 turn PC Bluetooth off while armed: covers with "when Bluetooth was turned off".
- B6 come back with the phone: nothing unlocks; the password or code is still needed.
- B7 Dynamic lock on in Windows: Settings shows the warning.

## Rules the work followed (keep them)

- Every path other than the right secret ends at the Windows lock screen. Nothing adds a bypass.
- No password or secret in settings.json or the journal. Never record what was typed.
- Repo stores LF only (CI checks it).
- Don't merge, don't start CI by hand, don't skip tests to get green.
