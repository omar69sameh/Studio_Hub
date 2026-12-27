using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Win32;

namespace StudioHub;

internal sealed class ProgressSession : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput { public uint Size, Tick; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput input);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int id);

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    internal static bool RemoteDesktop => GetSystemMetrics(0x1000) != 0;

    // Never inspect workstation apps or real project folders in isolated UI test workspaces.
    private readonly bool isolatedWorkspace = Environment.GetEnvironmentVariable("STUDIO_HUB_DEMO_DATA") != null;
    private readonly DemoStore store;
    private readonly DemoAccount actor;
    private readonly StudioPolicy policy;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly Action<string> status;
    private readonly List<FileSystemWatcher> watchers = [];
    private readonly HashSet<(string, string, bool)> pending = [];
    private static readonly HashSet<string> allowed = new(StringComparer.OrdinalIgnoreCase)
        { ".max",".dwg",".dxf",".d5",".psd",".ai",".skp",".rvt",".blend",".3ds",".fbx",".obj",".jpg",".jpeg",".png",".exr",".tif",".tiff",".mp4",".mov",".pdf" };
    internal WorkDay Log { get; }
    private volatile bool locked;
    private long previous;
    private string? context, project;
    private DateTimeOffset until;
    private volatile bool stopped;
    private int unavailable;
    private string Label(string text) => unavailable == 0 ? text : text + " · " + unavailable + " folders skipped";
    internal string? Context => context;
    internal bool Running => !stopped;

    internal ProgressSession(DemoStore store, DemoAccount actor, DateOnly day, Action<string> status)
    {
        this.store = store;
        this.actor = actor;
        this.status = status;
#if BRIEFCASE_PILOT
        if(store.Connected && !App.Practicing && !Guid.TryParse(Environment.GetEnvironmentVariable("BRIEFCASE_UI_PROFILE"),out _))
            isolatedWorkspace=false;
#endif
        policy = store.LocalPolicy() ?? throw new ArgumentException("PC enrollment required.");
        Log = store.ReadProgress(actor, actor.PersonId, day);
        if (!store.CanTrack(actor, day)) throw new ArgumentException("An active shift is required.");
        if (actor.Can(P.Downloads) && !isolatedWorkspace)
            foreach (var p in store.Projects.Where(p => p.IsDesignAvailableTo(actor.Name) && p.DeliveredOn == null))
                Watch(p);
        SystemEvents.SessionSwitch += Switch;
        previous = Environment.TickCount64;
        timer.Tick += Tick;
        timer.Start();
        status(Label("●  Progress on"));
    }

    private void Switch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.RemoteConnect or SessionSwitchReason.ConsoleDisconnect)
        {
            timer.Dispatcher.BeginInvoke(new Action(Dispose));
            return;
        }
        if (e.Reason == SessionSwitchReason.SessionLock) locked = true;
        if (e.Reason == SessionSwitchReason.SessionUnlock) locked = false;
    }

    internal static bool IsRenderOutput(string relative)
    {
        var parts = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (parts.Length < 3 || !parts[0].Equals("final submission",StringComparison.OrdinalIgnoreCase)) return false;
        var type = Path.GetExtension(relative).ToLowerInvariant();
        return parts[1].Equals("renders(images)", StringComparison.OrdinalIgnoreCase)
            && type is ".png" or ".jpg" or ".jpeg" or ".exr" or ".tif" or ".tiff" ||
            parts[1].Equals("videos", StringComparison.OrdinalIgnoreCase) && type is ".mp4" or ".mov";
    }

    private void Watch(Project p)
    {
        try
        {
            string dir = DemoStore.DesktopProjectPath(DemoStore.DesignerRoot(actor), p);
            if (!Directory.Exists(dir)) { unavailable++; return; }
            for (DirectoryInfo? parent = new(dir); parent != null; parent = parent.Parent)
                if ((parent.Attributes & FileAttributes.ReparsePoint) != 0) { unavailable++; return; }
            var watcher = new FileSystemWatcher(dir) { IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName };
            void Changed(object sender, FileSystemEventArgs e)
            {
                if (stopped || RemoteDesktop) return;
                var ext = Path.GetExtension(e.Name);
                if (ext == null || !allowed.Contains(ext)) return;
                lock (pending) pending.Add((p.Id, ext.ToLowerInvariant(), IsRenderOutput(e.Name!)));
            }
            watcher.Changed += Changed;
            watcher.Created += Changed;
            watcher.Renamed += Changed;
            watcher.Error += (_,e) => store.ReportError("Project file signals", e.GetException());
            watchers.Add(watcher);
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        { unavailable++; store.ReportError("Project folder",e); }
    }

    internal static (string App, string State) Classify(StudioPolicy policy, string? app, uint? idle, bool locked, string? context)
    {
        var name = policy.Apps.FirstOrDefault(a => string.Equals(a, app, StringComparison.OrdinalIgnoreCase)) ?? "Other";
        if (context != null) return ("—", context);
        if (locked) return ("—", "Away");
        if (app == null || idle == null) return ("—", "Unclassified");
        return (name, idle >= policy.IdleMinutes * 60000 ? "Idle" : name == "Other" ? "Other interaction" : "Design interaction");
    }

    private (string App, string State) Sample()
    {
        if (isolatedWorkspace)
        {
            if (!StudioHub.App.Practicing) return ("—", "Unclassified");
            if (context != null) return ("—", context);
            return (Log.Activity.Count % 5) switch
            {
                0 => ("3ds Max", "Design interaction"),
                1 => ("D5 Render", "Design interaction"),
                2 => ("D5 Render", "Idle"),
                3 => ("Photoshop", "Design interaction"),
                _ => ("Other", "Other interaction")
            };
        }
        if (context != null || locked) return Classify(policy, null, null, locked, context);
        var input = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
        var handle = GetForegroundWindow();
        if (handle == IntPtr.Zero || !GetLastInputInfo(ref input) || GetWindowThreadProcessId(handle, out int id) == 0)
            return ("—", "Unclassified");
        try
        {
            using var process = Process.GetProcessById(id);
            return Classify(policy, process.ProcessName, unchecked((uint)Environment.TickCount - input.Tick), false, null);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        { return ("—", "Unclassified"); }
    }

    internal void SetContext(string? state, string? id, int minutes)
    {
        Tick(null, EventArgs.Empty);
        if (stopped) return;
        if (state != null) until = DateTimeOffset.Now.AddMinutes(minutes);
        context = state;
        project = id;
        status(Label(context == null ? "●  Progress on" : "●  " + context));
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (stopped) return;
        try
        {
            if (!store.CanTrack(actor, Log.Day)) { Dispose(); return; }
            var now = DateTimeOffset.Now;
            long elapsed = (Environment.TickCount64 - previous) / 1000;
            previous = Environment.TickCount64;
            if (context != null && now >= until) { context = project = null; status("●  Progress on"); }
            if (elapsed is > 0 and <= 35)
            {
                var sample = Sample();
                var last = Log.Activity.LastOrDefault();
                if (last != null && last.State == sample.State && last.App == sample.App && last.Project == project &&
                    Math.Abs((now - last.At).TotalSeconds - last.Seconds - elapsed) < 2)
                    Log.Activity[^1] = last with { Seconds = last.Seconds + (int)elapsed };
                else Log.Activity.Add(new(now.AddSeconds(-elapsed), (int)elapsed, sample.App, sample.State, project));
            }
            lock (pending)
            {
                foreach (var (id,ext,render) in pending)
                    if (store.Projects.Any(p => p.Id == id && p.IsDesignAvailableTo(actor.Name) && p.DeliveredOn == null))
                        Log.Changes.Add(new(now,id,ext,render));
                pending.Clear();
            }
            store.SaveProgress(actor, Log);
        }
        catch (Exception error)
        {
            Dispose();
            store.ReportError("Daily progress", error);
            status("Progress stopped");
        }
    }

    internal void Stop()
    {
        if (stopped) return;
        // Save the partial interval before the optional departure dialog.
        try { Tick(null, EventArgs.Empty); }
        finally { Dispose(); }
    }

    public void Dispose()
    {
        if (stopped) return;
        stopped = true;
        timer.Stop();
        SystemEvents.SessionSwitch -= Switch;
        foreach (var watcher in watchers) watcher.Dispose();
        status("Progress off");
    }
}
