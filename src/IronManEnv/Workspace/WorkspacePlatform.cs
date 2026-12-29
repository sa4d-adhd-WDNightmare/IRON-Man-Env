using System.Diagnostics;
using IronManEnv.Core;

namespace IronManEnv.Workspace;

/// <summary>A placement request already resolved against live display data.</summary>
internal sealed record WindowPlacementRequest(
    IntPtr WindowHandle,
    DisplayInfo Display,
    PixelRect Rect,
    PlacementState State)
{
    /// <summary>The full usable work area of the target display (used when maximizing).</summary>
    public PixelRect DisplayWorkArea =>
        new(Display.X, Display.Y, Math.Max(1, Display.Width), Math.Max(1, Display.Height));
}

/// <summary>Test seam: a launched process, abstracted so tests never start real programs.</summary>
internal interface IProcessHandle : IDisposable
{
    int Id { get; }
    bool HasExited { get; }
}

/// <summary>
/// Test seam over the side-effecting Windows operations the <see cref="WorkspaceRunner"/> needs:
/// starting processes, finding windows of a running executable, waiting for a new window and positioning it.
/// The production implementation is <see cref="WindowsWorkspacePlatform"/>; tests substitute a fake.
/// </summary>
internal interface IWorkspacePlatform
{
    IProcessHandle Start(ProcessStartInfo startInfo);

    /// <summary>Returns a visible top-level window of the given executable, or <see cref="IntPtr.Zero"/>.</summary>
    IntPtr FindExistingWindow(string executablePath);

    /// <summary>Snapshot of currently visible, usable top-level windows (used to recognise newly opened ones).</summary>
    IReadOnlySet<IntPtr> SnapshotVisibleWindows();

    /// <summary>Bounded wait for a usable window belonging to the launched process or newly opened by the executable.</summary>
    Task<IntPtr> WaitForWindowAsync(
        IProcessHandle process,
        string executablePath,
        IReadOnlySet<IntPtr> windowsBeforeLaunch,
        TimeSpan timeout,
        CancellationToken ct);

    /// <summary>Positions the window. Returns null on success, or a human readable problem description.</summary>
    Task<string?> ApplyPlacementAsync(IntPtr windowHandle, WindowPlacementRequest request, CancellationToken ct);
}

/// <summary>Real Windows implementation of <see cref="IWorkspacePlatform"/>.</summary>
internal sealed class WindowsWorkspacePlatform : IWorkspacePlatform
{
    private readonly WindowsWindowService _windows = new();

    public IProcessHandle Start(ProcessStartInfo startInfo)
    {
        Process? process = Process.Start(startInfo);
        if (process is null) throw new InvalidOperationException("The process did not start.");
        return new ProcessHandle(process);
    }

    public IntPtr FindExistingWindow(string executablePath) => _windows.FindExistingWindow(executablePath);

    public IReadOnlySet<IntPtr> SnapshotVisibleWindows() => _windows.SnapshotVisibleWindows();

    public Task<IntPtr> WaitForWindowAsync(
        IProcessHandle process,
        string executablePath,
        IReadOnlySet<IntPtr> windowsBeforeLaunch,
        TimeSpan timeout,
        CancellationToken ct)
        => _windows.WaitForWindowAsync(process, executablePath, windowsBeforeLaunch, timeout, ct);

    public Task<string?> ApplyPlacementAsync(IntPtr windowHandle, WindowPlacementRequest request, CancellationToken ct)
        => _windows.ApplyPlacementAsync(windowHandle, request, ct);

    private sealed class ProcessHandle : IProcessHandle
    {
        private readonly Process _process;

        public ProcessHandle(Process process) => _process = process;

        public int Id => _process.Id;

        public bool HasExited
        {
            get
            {
                try { return _process.HasExited; }
                catch (Exception) { return true; }
            }
        }

        /// <summary>Releases our handle. It never terminates the process we just launched.</summary>
        public void Dispose() => _process.Dispose();
    }
}
