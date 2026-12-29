using System.Diagnostics;
using IronManEnv.Core;
using IronManEnv.Workspace;

namespace IronManEnv.Tests.Workspace;

/// <summary>
/// Side-effect-free substitute for the real Windows process/window platform. Tests use it through the
/// internal constructor of <see cref="WorkspaceRunner"/> so no process is started and no window is moved.
/// </summary>
internal sealed class FakeWorkspacePlatform : IWorkspacePlatform
{
    public List<ProcessStartInfo> Started { get; } = new();

    public List<WindowPlacementRequest> Placements { get; } = new();

    /// <summary>Optional hook: return a handle, or throw to simulate a launch failure.</summary>
    public Func<ProcessStartInfo, IProcessHandle>? OnStart { get; set; }

    /// <summary>Optional hook: return null for success or a problem description.</summary>
    public Func<WindowPlacementRequest, string?>? OnApplyPlacement { get; set; }

    public IntPtr ExistingWindow { get; set; }

    public IntPtr NewWindow { get; set; }

    public HashSet<IntPtr> VisibleWindows { get; } = new();

    public Exception? FindWindowException { get; set; }

    public int FindExistingCalls { get; private set; }

    public int SnapshotCalls { get; private set; }

    public int WaitCalls { get; private set; }

    public TimeSpan? LastTimeout { get; private set; }

    public IReadOnlySet<IntPtr>? LastSnapshotSeenByWait { get; private set; }

    public IProcessHandle Start(ProcessStartInfo startInfo)
    {
        Started.Add(startInfo);
        if (OnStart is not null) return OnStart(startInfo);
        return new FakeProcessHandle { Id = 4000 + Started.Count };
    }

    public IntPtr FindExistingWindow(string executablePath)
    {
        FindExistingCalls++;
        if (FindWindowException is not null) throw FindWindowException;
        return ExistingWindow;
    }

    public IReadOnlySet<IntPtr> SnapshotVisibleWindows()
    {
        SnapshotCalls++;
        return new HashSet<IntPtr>(VisibleWindows);
    }

    public Task<IntPtr> WaitForWindowAsync(
        IProcessHandle process,
        string executablePath,
        IReadOnlySet<IntPtr> windowsBeforeLaunch,
        TimeSpan timeout,
        CancellationToken ct)
    {
        WaitCalls++;
        LastTimeout = timeout;
        LastSnapshotSeenByWait = windowsBeforeLaunch;
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(NewWindow);
    }

    public Task<string?> ApplyPlacementAsync(IntPtr windowHandle, WindowPlacementRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Placements.Add(request);
        return Task.FromResult(OnApplyPlacement?.Invoke(request));
    }
}

internal sealed class FakeProcessHandle : IProcessHandle
{
    public int Id { get; init; } = 4242;

    public bool HasExited { get; set; }

    public bool Disposed { get; private set; }

    public void Dispose() => Disposed = true;
}

internal sealed class FakeDisplayService : IDisplayService
{
    private readonly IReadOnlyList<DisplayInfo> _displays;

    public FakeDisplayService(params DisplayInfo[] displays) => _displays = displays;

    public IReadOnlyList<DisplayInfo> GetDisplays() => _displays;
}
