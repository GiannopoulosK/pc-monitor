using System.Globalization;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using PcMonitor.Core.Boost;

namespace PcMonitor.Linux.Hw;

/// <summary>
/// The only part that runs as root. It takes short text commands from one user's app, and it is also the guard:
/// if the app dies or goes quiet while it holds fans, the fans go back to automatic.
/// </summary>
public sealed class HelperServer(LinuxBackend fans, Func<GpuState?> readGpu, Action<int, int, int> setGpu,
    Func<int, int, string?> setNice, Action<string>? log = null)
{
    public const string SocketPath = "/run/pc-monitor/helper.sock", StatePath = "/run/pc-monitor/fans";
    private const int MaxLine = 200, MaxCoreMhz = 200, MaxMemMhz = 1500;
    public TimeSpan Silence { get; init; } = TimeSpan.FromSeconds(10);
    private GpuState? _gpuBefore;

    /// <param name="secure">Gets the socket's path before anyone can connect; hands it to the one allowed user.</param>
    public void Run(string path, Action<string>? secure, CancellationToken ct)
    {
        File.Delete(path);
        using var listen = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listen.Bind(new UnixDomainSocketEndPoint(path));
        secure?.Invoke(path);
        listen.Listen(4);
        using var stop = ct.Register(listen.Dispose);
        while (!ct.IsCancellationRequested)
        {
            Socket app;
            try { app = listen.Accept(); }
            catch (Exception) when (ct.IsCancellationRequested) { break; }
            using (app)
            using (ct.Register(app.Dispose))
            {
                // One app at a time; a hung one is dropped after Silence, so the next never waits longer than that.
                try { Serve(app); }
                catch (Exception e) when (e is SocketException or IOException or ObjectDisposedException) { log?.Invoke("Connection ended: " + e.Message); }
                finally { Release(); }
            }
        }
    }

    private void Serve(Socket app)
    {
        app.SendTimeout = (int)Silence.TotalMilliseconds;
        var line = new StringBuilder();
        var buf = new byte[256];
        while (true)
        {
            if (!app.Poll(Silence, SelectMode.SelectRead)) throw new IOException($"nothing heard for {Silence.TotalSeconds:0} s");
            var n = app.Receive(buf);
            if (n == 0) return;
            for (var i = 0; i < n; i++)
            {
                if (buf[i] != '\n') { if (line.Append((char)buf[i]).Length > MaxLine) throw new IOException("line too long"); continue; }
                var reply = Handle(line.ToString());
                line.Clear();
                app.Send(Encoding.UTF8.GetBytes((reply is null ? "ok" : "err " + reply.ReplaceLineEndings(" ")) + "\n"));
            }
        }
    }

    /// <summary>Null when it worked, else the reason.</summary>
    internal string? Handle(string line)
    {
        try
        {
            switch (line.Split(' '))
            {
                case ["ping"]: return null;
                case ["duty", var id, var pct]: fans.SetDuty(id, double.Parse(pct, CultureInfo.InvariantCulture)); return null;
                case ["auto", var id]: fans.RestoreDefault(id); return null;
                case ["gpu", var c, var m, var p]:
                    _gpuBefore ??= readGpu() ?? throw new InvalidOperationException("no NVIDIA card");
                    // The driver keeps the power inside the card's own limits; the offsets get a hard cap here.
                    setGpu(Math.Clamp(int.Parse(c), -500, Math.Max(MaxCoreMhz, _gpuBefore.CoreOffsetMhz)),
                        Math.Clamp(int.Parse(m), -2000, Math.Max(MaxMemMhz, _gpuBefore.MemOffsetMhz)), int.Parse(p));
                    return null;
                case ["nice", var pid, var v]: return setNice(int.Parse(pid), Math.Clamp(int.Parse(v), -10, 19));
                default: return "unknown command";
            }
        }
        catch (Exception e) { return e.Message; }
    }

    private void Release()
    {
        if (fans.Holding) { log?.Invoke("The app is gone or silent; fans back to automatic."); fans.FailSafe(); }
        if (_gpuBefore is { } g)
            try { setGpu(g.CoreOffsetMhz, g.MemOffsetMhz, g.PowerLimitMw); _gpuBefore = null; }
            catch (Exception e) { log?.Invoke("GPU restore failed: " + e.Message); }
    }

    // --- real system calls ---

    [DllImport("libc", SetLastError = true)] private static extern int chown(string path, uint uid, uint gid);
    [DllImport("libc", SetLastError = true)] private static extern int setpriority(int which, uint who, int prio);
    [DllImport("libc")] internal static extern uint geteuid();

    /// <summary>Until this runs the socket belongs to root and nobody else can connect; after it, only that user can.</summary>
    public static void OnlyFor(string path, uint uid)
    {
        if (OperatingSystem.IsWindows()) return;
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        if (chown(path, uid, uint.MaxValue) != 0) throw new IOException("chown failed: " + Marshal.GetLastPInvokeErrorMessage());
    }

    /// <summary>Only for programs that belong to the same user. Every thread, because Linux sets this per thread.</summary>
    public static string? Nice(int pid, int nice, uint uid)
    {
        var owner = Sys.Text($"/proc/{pid}/status")?.Split('\n').FirstOrDefault(l => l.StartsWith("Uid:"))?.Split('\t');
        if (owner is not { Length: > 2 } || owner[1] != uid.ToString() || owner[2] != uid.ToString()) return "not your program";
        foreach (var t in Directory.EnumerateDirectories($"/proc/{pid}/task"))
            if (setpriority(0, uint.Parse(Path.GetFileName(t)), nice) != 0 && Marshal.GetLastPInvokeError() != 3) // 3: that thread just ended
                return Marshal.GetLastPInvokeErrorMessage();
        return null;
    }
}

/// <summary>The app's side. Reconnects by itself, so a restarted helper picks up at the next tick.</summary>
public sealed class HelperClient(string path = HelperServer.SocketPath) : IDisposable
{
    public const string Lost = "Helper not reachable";
    private readonly object _lock = new();
    private Socket? _s;

    /// <summary>Null when it worked, else the reason.</summary>
    public string? Send(string line)
    {
        lock (_lock)
            for (var attempt = 0; ; attempt++)
                try
                {
                    if (_s is null)
                    {
                        _s = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified) { ReceiveTimeout = 4000, SendTimeout = 4000 };
                        _s.Connect(new UnixDomainSocketEndPoint(path));
                    }
                    _s.Send(Encoding.UTF8.GetBytes(line + "\n"));
                    var reply = new StringBuilder();
                    var b = new byte[256];
                    while (reply.Length == 0 || reply[^1] != '\n')
                    {
                        var n = _s.Receive(b);
                        if (n == 0) throw new IOException("the helper closed the connection");
                        reply.Append(Encoding.UTF8.GetString(b, 0, n));
                    }
                    var r = reply.ToString().Trim();
                    return r == "ok" ? null : r.StartsWith("err ") ? r[4..] : r;
                }
                catch (Exception e) when (e is SocketException or IOException)
                {
                    Close();
                    if (attempt > 0) return $"{Lost}: {e.Message}"; // every command sets a value, so sending it twice is harmless
                }
    }

    private void Close() { _s?.Dispose(); _s = null; }
    public void Dispose() { lock (_lock) Close(); }
}
