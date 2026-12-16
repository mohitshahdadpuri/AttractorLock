# Handoff: feature build, Dec 16 2026

Where the build of docs/FEATURE_PLAN.md stands. All four features are built; what's left is review,
merging and the manual checks on a real PC. Delete this file once all four PRs are merged.

## The four PRs (stacked, merge in this order)

| # | Branch | Base | Version |
|---|---|---|---|
| #4 | `claude/project-thread-jwnqun` | main | 1.2.0 |
| #5 | `claude/project-thread-jwnqun-away` | #4's branch | 1.3.0 |
| #6 | `claude/project-thread-jwnqun-hello` | #5's branch | 1.4.0 |
| #7 | `claude/project-thread-jwnqun-bluetooth` | #6's branch | 1.5.0 |

Merge #4, then #5, then #6, then #7. After each merge GitHub retargets the next PR to main.
Nothing has been merged and CI was never started by hand. CI state is on each PR.

## CI history worth knowing

1. **#5 E2E, curtain window never appeared (Dec 15, run on 0804cc4).** Every test that starts a
   curtain timed out. The curtain process started but never showed a window; #6 has the same code
   and passed on the same runner image, so no code cause was found. On Dec 16 the tests gained
   diagnostics: a timeout now prints the curtain's exit code and the end of curtain.log. If it
   happens again, read that text in the failed test's message first.
2. **`KilledCurtain_TestTrayLogsInsteadOfLocking` race (fixed Dec 16 on #5, merged up).** The test
   killed the curtain before it wrote "covered"; it now waits for that line first.

## What each PR adds

- **#4 groundwork, choosable hotkey, idle cover:** settings.json store, hotkey capture, idle
  monitor with warning, busy-screen skip, pause for an hour, Settings window, test hooks.
- **#5 away report:** away.jsonl journal, headline and timeline, balloon after unlock, report
  window, keep-days trim, clear history.
- **#6 Windows Hello:** off by default, try-first option, prompt allowed in front of the curtain
  only while a check is pending and only for `CredentialUIBroker.exe` in the system folder; timeout
  and failure lock; cancel falls back to the password box.
- **#7 Bluetooth cover:** off by default; arms after 10 s with the phone connected, covers after
  the chosen seconds gone or 3 s of PC Bluetooth off while armed, disarms after covering, never
  unlocks. Unit tests in `BluetoothCoverTests.cs`, five tray E2E tests, README and REAL_TESTING.

Later, not in these PRs: option B from the plan (phone near opens the unlock prompt).

## Manual checks Mohit needs on his PC

All in REAL_TESTING.md: A to C (hotkey, idle cover), R1 to R8 (away report), H0 to H12 (Windows
Hello; H12 matters most, because if the prompt isn't `CredentialUIBroker.exe` the curtain locks
instead and curtain.log names the real path to allow) and B1 to B7 (Bluetooth; B3 gives the
measuring data the plan asks for).

## Rules the work followed (keep them)

- Every path other than the right secret ends at the Windows lock screen. Nothing adds a bypass.
- No password or secret in settings.json or the journal. Never record what was typed.
- Repo stores LF only (CI checks it).
- Don't merge, don't start CI by hand, don't skip tests to get green.
