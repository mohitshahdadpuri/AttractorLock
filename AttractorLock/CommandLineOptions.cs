using System;
using System.Collections.Generic;
using System.Linq;

namespace AttractorLock;

/// <summary>
///   (no args)                          -> tray listener
///   --test [--lock-log PATH]           -> tray listener in test mode: every curtain it starts
///                                         gets --test, and it never locks Windows itself
///   --curtain                          -> the curtain (real locking)
///   --curtain --test [--lock-log PATH] -> the curtain in test mode: never locks, logs to PATH
/// The tray adds --reason (why the screen was covered) and --session (a fresh id per curtain).
/// Unknown or malformed values are ignored, never fatal.
/// </summary>
internal sealed record CommandLineOptions(bool Curtain, bool Test, string? LockLogPath, string? Reason = null, Guid? Session = null)
{
    public const string ReasonHotkey = "hotkey";
    public const string ReasonMenu = "menu";
    public const string ReasonTrayDoubleClick = "tray-doubleclick";
    public const string ReasonIdle = "idle";
    public const string ReasonBluetooth = "bluetooth";
    public const string ReasonBluetoothOff = "bluetooth-off";

    public static readonly IReadOnlyList<string> KnownReasons =
        new[] { ReasonHotkey, ReasonMenu, ReasonTrayDoubleClick, ReasonIdle, ReasonBluetooth, ReasonBluetoothOff };

    public static CommandLineOptions Parse(IReadOnlyList<string> args)
    {
        bool curtain = false, test = false;
        string? lockLog = null, reason = null;
        Guid? session = null;
        for (int i = 0; i < args.Count; i++)
        {
            string a = args[i];
            if (a.Equals("--curtain", StringComparison.OrdinalIgnoreCase)) curtain = true;
            else if (a.Equals("--test", StringComparison.OrdinalIgnoreCase)) test = true;
            else if (a.Equals("--lock-log", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Count)
                lockLog = args[++i];
            else if (a.Equals("--reason", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Count)
            {
                string r = args[++i].ToLowerInvariant();
                reason = KnownReasons.Contains(r) ? r : null;
            }
            else if (a.Equals("--session", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Count)
                session = Guid.TryParse(args[++i], out var g) ? g : null;
        }
        return new CommandLineOptions(curtain, test, lockLog, reason, session);
    }
}
