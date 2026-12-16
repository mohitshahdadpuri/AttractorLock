using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace AttractorLock;

/// <summary>The kinds of event in the away journal. Strings, so old and new versions can share a file.</summary>
internal static class AwayKinds
{
    public const string Covered = "covered";
    public const string AccessOpened = "access-opened";
    public const string AccessCancelled = "access-cancelled";
    public const string WrongCode = "wrong-code";
    public const string CloseAttempt = "close-attempt";
    public const string FocusLost = "focus-lost";
    public const string Slept = "slept";
    public const string Woke = "woke";
    public const string WindowsLocked = "windows-locked";
    public const string UnlockedWithSecret = "unlocked-with-secret";
    public const string Crashed = "crashed";
    public const string Hung = "hung";
    public const string Killed = "killed";
    public const string HelloFailed = "hello-failed";
    public const string HelloCancelled = "hello-cancelled";
    public const string HelloTimedOut = "hello-timed-out";
    public const string HelloUnavailable = "hello-unavailable";

    /// <summary>Detail of wrong-code, close-attempt, focus-lost and the Hello failures: did Windows accept the lock?</summary>
    public const string Locked = "locked";
    public const string LockRefused = "lock refused";

    /// <summary>Detail of unlocked-with-secret when Windows Hello did it.</summary>
    public const string ByWindowsHello = "windows-hello";
}

/// <summary>
/// One line of away.jsonl. Never holds anything typed: no secret, no part of one, not its length.
/// <see cref="App"/> is set only for focus-lost, and holds a process name only (for example "Teams.exe").
/// </summary>
internal sealed record AwayEvent(
    [property: JsonPropertyName("t")] DateTimeOffset Time,
    [property: JsonPropertyName("session")] string? Session,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("detail")] string? Detail = null,
    [property: JsonPropertyName("app")] string? App = null);

/// <summary>Where events go. The curtain and the tray each hold one.</summary>
internal interface IAwayJournal
{
    void Write(string kind, string? detail = null, string? app = null);
}

internal sealed class NullAwayJournal : IAwayJournal
{
    public static readonly NullAwayJournal Instance = new();
    public void Write(string kind, string? detail = null, string? app = null) { }
}

/// <summary>
/// The away journal: one JSON line per event in %LOCALAPPDATA%\AttractorLock\away.jsonl, kept
/// apart from curtain.log because that one is free text and gets cut in half. Writing never
/// throws and gives up quickly if another process holds the file, the same rule as CurtainLog.
/// The curtain and the tray both append to it; each line names the curtain session it belongs to.
/// </summary>
internal sealed class AwayJournal : IAwayJournal
{
    public const string FileName = "away.jsonl";
    public const string TestFileName = "test-away.jsonl";
    public const long MaxBytes = 256 * 1024;
    public const int DefaultKeepDays = 30;

    private static readonly object Gate = new();

    internal static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly Func<DateTimeOffset> _clock;

    public string PathName { get; }
    public string? Session { get; }

    public AwayJournal(string path, Guid? session, Func<DateTimeOffset>? clock = null)
    {
        PathName = path;
        Session = session?.ToString("N");
        _clock = clock ?? (() => DateTimeOffset.Now);
    }

    /// <summary>
    /// Real curtains and trays use %LOCALAPPDATA%\AttractorLock\away.jsonl. A test curtain or tray
    /// writes next to its lock log when it has one, otherwise to test-away.jsonl, so test events
    /// never mix with real ones.
    /// </summary>
    public static string PathFor(bool test, string? lockLogPath)
    {
        if (test && !string.IsNullOrWhiteSpace(lockLogPath))
            return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(lockLogPath))!, FileName);
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AttractorLock");
        return Path.Combine(dir, test ? TestFileName : FileName);
    }

    public void Write(string kind, string? detail = null, string? app = null) =>
        Append(PathName, new AwayEvent(_clock(), Session, kind, detail, app));

    /// <summary>Appends one line. Never throws; after a few short tries the event is dropped.</summary>
    public static void Append(string path, AwayEvent e)
    {
        string line;
        try { line = JsonSerializer.Serialize(e, Json) + "\n"; }
        catch (Exception) { return; }

        for (int attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                    if (new FileInfo(path) is { Exists: true, Length: > MaxBytes })
                        TrimLocked(path, DefaultKeepDays, e.Time);
                    using var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
                    byte[] bytes = Encoding.UTF8.GetBytes(line);
                    fs.Write(bytes, 0, bytes.Length);
                }
                return;
            }
            catch (IOException) { Thread.Sleep(15); }
            catch (Exception) { return; }   // access denied and the like: give up quietly
        }
    }

    /// <summary>Every event in the file, oldest first. Lines that don't parse are skipped.</summary>
    public static List<AwayEvent> ReadAll(string path)
    {
        var events = new List<AwayEvent>();
        foreach (var line in ReadLines(path))
            if (TryParse(line, out var e)) events.Add(e);
        return events;
    }

    internal static bool TryParse(string line, out AwayEvent e)
    {
        e = null!;
        if (string.IsNullOrWhiteSpace(line)) return false;
        try
        {
            var parsed = JsonSerializer.Deserialize<AwayEvent>(line, Json);
            if (parsed is null || string.IsNullOrWhiteSpace(parsed.Kind) || parsed.Time == default) return false;
            e = parsed;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    private static string[] ReadLines(string path)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                if (!File.Exists(path)) return Array.Empty<string>();
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var r = new StreamReader(fs, Encoding.UTF8);
                return r.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();
            }
            catch (IOException) when (attempt < 3) { Thread.Sleep(15); }
            catch (Exception) { return Array.Empty<string>(); }
        }
    }

    /// <summary>
    /// Drops events older than <paramref name="keepDays"/> and, if still over 256 KB, the oldest
    /// lines until it fits. Lines this version can't read are kept (a newer version wrote them),
    /// unless the size cap needs the room. Never throws.
    /// </summary>
    public static void Trim(string path, int keepDays, DateTimeOffset now)
    {
        try { lock (Gate) TrimLocked(path, keepDays, now); }
        catch (Exception) { }
    }

    private static void TrimLocked(string path, int keepDays, DateTimeOffset now)
    {
        if (!File.Exists(path)) return;
        var cutoff = now - TimeSpan.FromDays(Math.Max(1, keepDays));
        var kept = ReadLines(path).Where(l => !TryParse(l, out var e) || e.Time >= cutoff).ToList();

        long size = kept.Sum(l => (long)Encoding.UTF8.GetByteCount(l) + 1);
        int drop = 0;
        // Leave room for new lines, so a full file isn't rewritten on every append.
        while (size > MaxBytes * 3 / 4 && drop < kept.Count)
            size -= Encoding.UTF8.GetByteCount(kept[drop++]) + 1;
        kept.RemoveRange(0, drop);

        string tmp = path + ".tmp";
        File.WriteAllText(tmp, kept.Count == 0 ? "" : string.Join("\n", kept) + "\n", new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Empties the journal ("Clear history"). Returns false if the file couldn't be removed.</summary>
    public static bool Clear(string path)
    {
        try
        {
            lock (Gate) { if (File.Exists(path)) File.Delete(path); }
            return true;
        }
        catch (Exception) { return false; }
    }
}

/// <summary>One curtain's events, grouped by its session id.</summary>
internal sealed record AwaySession(string Id, IReadOnlyList<AwayEvent> Events)
{
    public DateTimeOffset Start => Events[0].Time;
    public DateTimeOffset End => Events[^1].Time;

    /// <summary>Sessions newest first. Events with no session id are left out.</summary>
    public static List<AwaySession> Group(IEnumerable<AwayEvent> events) =>
        events.Where(e => !string.IsNullOrEmpty(e.Session))
              .GroupBy(e => e.Session!)
              .Select(g => new AwaySession(g.Key, g.OrderBy(e => e.Time).ToList()))
              .OrderByDescending(s => s.Start)
              .ToList();

    public static AwaySession? Find(IEnumerable<AwayEvent> events, Guid session)
    {
        string id = session.ToString("N");
        var list = events.Where(e => e.Session == id).OrderBy(e => e.Time).ToList();
        return list.Count == 0 ? null : new AwaySession(id, list);
    }
}

/// <summary>
/// Turns one session's events into the words the user sees. Pure: the time format is passed in,
/// so tests don't depend on the PC's clock or culture.
/// </summary>
internal sealed class AwaySummary
{
    /// <summary>Events that never on their own mean "something happened".</summary>
    private static readonly HashSet<string> Quiet = new(StringComparer.Ordinal)
    {
        AwayKinds.Covered, AwayKinds.Slept, AwayKinds.Woke, AwayKinds.UnlockedWithSecret, AwayKinds.AccessOpened,
        AwayKinds.HelloUnavailable,
    };

    /// <summary>Most alarming first; the headline names the first that happened.</summary>
    private static readonly string[] Priority =
    {
        AwayKinds.WrongCode, AwayKinds.HelloFailed, AwayKinds.Killed, AwayKinds.Crashed, AwayKinds.Hung,
        AwayKinds.HelloTimedOut, AwayKinds.CloseAttempt, AwayKinds.FocusLost, AwayKinds.AccessCancelled,
        AwayKinds.HelloCancelled, AwayKinds.WindowsLocked,
    };

    private readonly Func<DateTimeOffset, string> _time;

    public AwaySession Session { get; }
    public bool SomethingHappened { get; }
    public string Headline { get; }
    public IReadOnlyList<string> Timeline { get; }

    public AwaySummary(AwaySession session, Func<DateTimeOffset, string>? time = null)
    {
        _time = time ?? (t => t.ToLocalTime().ToString("t", CultureInfo.CurrentCulture));
        Session = session;
        var notable = Notable(session.Events).ToList();
        SomethingHappened = notable.Count > 0;
        Headline = BuildHeadline(notable);
        Timeline = session.Events.Select(Line).ToList();
    }

    public string Range => $"{_time(Session.Start)} to {_time(Session.End)}";

    /// <summary>
    /// The events that mean something happened. A Windows lock right after the PC went to sleep is
    /// Windows asking for sign-in on wake, not someone at the desk, so it doesn't count.
    /// </summary>
    private static IEnumerable<AwayEvent> Notable(IReadOnlyList<AwayEvent> events)
    {
        for (int i = 0; i < events.Count; i++)
        {
            var e = events[i];
            if (Quiet.Contains(e.Kind)) continue;
            if (e.Kind == AwayKinds.WindowsLocked && (CausedByUs(events, i) || AfterSleep(events, i))) continue;
            yield return e;
        }
    }

    /// <summary>The lock that a wrong code, close attempt, focus loss or failed Windows Hello asked for is already reported by that event.</summary>
    private static bool CausedByUs(IReadOnlyList<AwayEvent> events, int i) =>
        events.Take(i).Any(e => (e.Kind is AwayKinds.WrongCode or AwayKinds.CloseAttempt or AwayKinds.FocusLost
                                 or AwayKinds.HelloFailed or AwayKinds.HelloTimedOut)
                                && e.Detail == AwayKinds.Locked);

    private static bool AfterSleep(IReadOnlyList<AwayEvent> events, int i)
    {
        for (int j = i - 1; j >= 0; j--)
        {
            if (events[j].Kind == AwayKinds.Woke) return false;
            if (events[j].Kind == AwayKinds.Slept) return true;
        }
        return false;
    }

    private string BuildHeadline(List<AwayEvent> notable)
    {
        if (notable.Count == 0) return $"Nothing happened while you were away ({Range}).";
        // A kind this version doesn't know (written by a newer one) still counts, after the known ones.
        var main = Priority.Select(k => notable.FirstOrDefault(e => e.Kind == k)).FirstOrDefault(e => e is not null) ?? notable[0];
        int sameKind = notable.Count(e => e.Kind == main.Kind);
        int others = notable.Select(e => e.Kind).Distinct().Count() - 1;
        string text = $"While you were away ({Range}): {Sentence(main, sameKind)}";
        if (others > 0) text += others == 1 ? " One other thing happened too." : $" {others} other things happened too.";
        return text;
    }

    private string Sentence(AwayEvent e, int count)
    {
        string at = _time(e.Time);
        string times = count > 1 ? $" ({count} times, first at {at})" : $" at {at}";
        bool locked = e.Detail == AwayKinds.Locked;
        string then = locked ? ", so Windows locked." : e.Detail == AwayKinds.LockRefused ? ", but Windows didn't lock (locking is turned off on this PC)." : ".";
        return e.Kind switch
        {
            AwayKinds.WrongCode => $"someone entered a wrong code{times}{then}",
            AwayKinds.CloseAttempt => $"someone tried to close the curtain{times}{then}",
            AwayKinds.FocusLost => $"{e.App ?? "another window"} took over the screen{times}{then}",
            AwayKinds.AccessCancelled => $"someone clicked Access and cancelled{times}.",
            AwayKinds.HelloFailed => $"Windows Hello didn't recognise someone{times}{then}",
            AwayKinds.HelloTimedOut => $"the Windows Hello prompt was left unanswered{times}{then}",
            AwayKinds.HelloCancelled => $"someone cancelled Windows Hello{times}.",
            AwayKinds.Killed => $"the curtain was closed from outside{times} (for example from Task Manager), so Windows locked.",
            AwayKinds.Crashed => $"the curtain stopped with an error{times}, so Windows locked.",
            AwayKinds.Hung => $"the curtain stopped responding{times}, so Windows locked.",
            AwayKinds.WindowsLocked => $"Windows locked{times}.",
            _ => $"{e.Kind}{times}.",
        };
    }

    public string Line(AwayEvent e)
    {
        string at = _time(e.Time);
        string what = e.Kind switch
        {
            AwayKinds.Covered => "Screen covered" + CoveredBy(e.Detail),
            AwayKinds.AccessOpened => "Someone clicked Access",
            AwayKinds.AccessCancelled => "Access was cancelled",
            AwayKinds.WrongCode => "Wrong code entered" + Outcome(e.Detail),
            AwayKinds.CloseAttempt => "Someone tried to close the curtain" + Outcome(e.Detail),
            AwayKinds.FocusLost => (e.App ?? "Another window") + " took over the screen" + Outcome(e.Detail),
            AwayKinds.Slept => "PC went to sleep",
            AwayKinds.Woke => "PC woke up",
            AwayKinds.WindowsLocked => "Windows locked, and the curtain closed",
            AwayKinds.UnlockedWithSecret => e.Detail == AwayKinds.ByWindowsHello
                ? "Unlocked with Windows Hello"
                : "Unlocked with your password or code",
            AwayKinds.HelloFailed => "Windows Hello didn't recognise someone" + Outcome(e.Detail),
            AwayKinds.HelloTimedOut => "Windows Hello prompt left unanswered" + Outcome(e.Detail),
            AwayKinds.HelloCancelled => "Windows Hello was cancelled",
            AwayKinds.HelloUnavailable => "Windows Hello wasn't available" + (e.Detail is { } d ? $" ({HelloText.Availability(d)})" : ""),
            AwayKinds.Killed => "Curtain closed from outside (for example Task Manager), Windows locked",
            AwayKinds.Crashed => "Curtain stopped with an error, Windows locked",
            AwayKinds.Hung => "Curtain stopped responding, Windows locked",
            _ => e.Kind,
        };
        return $"{at}  {what}";
    }

    private static string CoveredBy(string? reason) => reason switch
    {
        CommandLineOptions.ReasonHotkey => " with the hotkey",
        CommandLineOptions.ReasonMenu => " from the tray menu",
        CommandLineOptions.ReasonTrayDoubleClick => " from the tray icon",
        CommandLineOptions.ReasonIdle => " after inactivity",
        CommandLineOptions.ReasonBluetooth => " when your phone went out of range",
        CommandLineOptions.ReasonBluetoothOff => " when Bluetooth was turned off",
        _ => "",
    };

    private static string Outcome(string? detail) => detail switch
    {
        AwayKinds.Locked => ", Windows locked",
        AwayKinds.LockRefused => ", Windows didn't lock (turned off on this PC)",
        _ => "",
    };
}
