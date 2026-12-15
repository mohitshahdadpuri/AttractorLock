using System.Diagnostics;
using Xunit;

namespace AttractorLock.Tests;

/// <summary>
/// The ONLY way tests start the tray. Like <see cref="CurtainProcess"/>, it always passes --test and
/// --lock-log: such a tray marks every curtain it launches --test and never calls LockWorkStation
/// itself, so nothing it does can lock Windows. It uses a throw-away data folder, and Dispose kills
/// the tray together with any curtain it started.
/// </summary>
internal sealed class TrayProcess : IDisposable
{
    public Process Process { get; }
    public TestDataDir Data { get; }

    private TrayProcess(Process p, TestDataDir data)
    {
        Process = p;
        Data = data;
    }

    /// <param name="env">Only ATTRACTORLOCK_TEST_* hooks; they work in test mode only.</param>
    public static TrayProcess Start(TestDataDir data, IReadOnlyDictionary<string, string>? env = null)
    {
        var psi = new ProcessStartInfo(CurtainProcess.ExePath) { UseShellExecute = false };
        psi.ArgumentList.Add("--test");
        psi.ArgumentList.Add("--lock-log");
        psi.ArgumentList.Add(data.LockLog);
        psi.Environment[PasswordStore.DataDirEnvVar] = data.Dir;
        foreach (var (key, value) in env ?? new Dictionary<string, string>())
        {
            Assert.StartsWith("ATTRACTORLOCK_TEST_", key);
            psi.Environment[key] = value;
        }

        // Safety interlock: refuse to launch a tray that could start real curtains.
        var parsed = CommandLineOptions.Parse(psi.ArgumentList.ToList());
        Assert.True(!parsed.Curtain && parsed.Test && parsed.LockLogPath == data.LockLog,
            "Refusing to start a tray that is not in test mode.");

        var p = Process.Start(psi) ?? throw new InvalidOperationException("Process.Start returned null");
        return new TrayProcess(p, data);
    }

    /// <summary>The tray's and its curtains' log lines (both write curtain.log next to the lock log in test mode).</summary>
    public string Log => File.Exists(Data.CurtainLog) ? ReadShared(Data.CurtainLog) : "";

    public bool WaitForLog(string fragment, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (Log.Contains(fragment)) return true;
            if (Process.HasExited) return Log.Contains(fragment);
            Thread.Sleep(100);
        }
        return Log.Contains(fragment);
    }

    private static string ReadShared(string path)
    {
        for (int i = 0; ; i++)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var r = new StreamReader(fs);
                return r.ReadToEnd();
            }
            catch (IOException) when (i < 5) { Thread.Sleep(50); }
        }
    }

    public void Dispose()
    {
        try
        {
            if (!Process.HasExited)
            {
                Process.Kill(entireProcessTree: true);
                Process.WaitForExit(5000);
            }
        }
        catch (InvalidOperationException) { }
        Process.Dispose();
    }
}
