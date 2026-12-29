using System.Diagnostics;
using IronManEnv.Core;

namespace IronManEnv.Workspace;

/// <summary>
/// Real Win32 window discovery and positioning. Every public member is defensive: Win32 failures are
/// reported as "not found" / problem strings instead of exceptions so a single stubborn application
/// can never crash the runner. Window rectangles are in physical pixels because the app is PerMonitorV2.
/// </summary>
internal sealed class WindowsWindowService
{
    private static readonly IReadOnlySet<IntPtr> NoWindows = new HashSet<IntPtr>();

    private const int PlacementVerifyAttempts = 4;
    private const int PlacementVerifyDelayMs = 110;
    private const int WindowPollIntervalMs = 150;
    private const int ExitedProcessGraceMs = 1500;
    private const int RectTolerancePx = 2;

    // ---- Discovery --------------------------------------------------------------------------------------------------

    public IReadOnlySet<IntPtr> SnapshotVisibleWindows()
    {
        var windows = new HashSet<IntPtr>();
        try
        {
            Win32.EnumWindows((hWnd, lParam) =>
            {
                if (IsUsableTopLevelWindow(hWnd)) windows.Add(hWnd);
                return true;
            }, IntPtr.Zero);
        }
        catch (Exception)
        {
            // An empty snapshot only weakens the "new window" heuristic; it is not fatal.
        }
        return windows;
    }

    /// <summary>Returns a visible, usable top-level window of the executable, or IntPtr.Zero.</summary>
    public IntPtr FindExistingWindow(string executablePath)
    {
        ExecutableTarget? target = ExecutableTarget.TryCreate(executablePath);
        if (target is null) return IntPtr.Zero;

        var processMatches = new Dictionary<uint, bool>();
        IntPtr found = IntPtr.Zero;
        try
        {
            // EnumWindows enumerates top-level windows in Z order (top-most first), so the first match is
            // the most recently used window of the application.
            Win32.EnumWindows((hWnd, lParam) =>
            {
                if (!IsUsableTopLevelWindow(hWnd)) return true;
                if (!WindowBelongsToTarget(hWnd, target, processMatches)) return true;
                found = hWnd;
                return false;
            }, IntPtr.Zero);
        }
        catch (Exception)
        {
            return IntPtr.Zero;
        }
        return found;
    }

    /// <summary>
    /// Waits (at most <paramref name="timeout"/>) for a usable top-level window: first one owned by the
    /// launched process, then a newly appeared window of an already running instance of the same
    /// executable (launchers and single-instance apps often hand off to another process).
    /// </summary>
    public async Task<IntPtr> WaitForWindowAsync(
        IProcessHandle process,
        string executablePath,
        IReadOnlySet<IntPtr> windowsBeforeLaunch,
        TimeSpan timeout,
        CancellationToken ct)
    {
        int processId = process.Id;
        ExecutableTarget? target = ExecutableTarget.TryCreate(executablePath);
        IReadOnlySet<IntPtr> before = windowsBeforeLaunch ?? NoWindows;
        long start = Environment.TickCount64;
        long deadline = start + Math.Max(0L, (long)timeout.TotalMilliseconds);
        long exitedAt = -1;

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            IntPtr window = FindWindowForProcess(processId);
            if (window == IntPtr.Zero && target is not null)
                window = FindNewWindowForExecutable(target, before);
            if (window != IntPtr.Zero) return window;

            long now = Environment.TickCount64;
            bool exited;
            try { exited = process.HasExited; }
            catch (Exception) { exited = true; }

            if (exited)
            {
                // A launcher may spawn a child that opens a window shortly after the launcher exits.
                if (exitedAt < 0) exitedAt = now;
                else if (now - exitedAt >= ExitedProcessGraceMs) return IntPtr.Zero;
            }

            if (now >= deadline) return IntPtr.Zero;
            await Task.Delay(WindowPollIntervalMs, ct).ConfigureAwait(false);
        }
    }

    private static IntPtr FindWindowForProcess(int processId)
    {
        uint wanted = unchecked((uint)processId);
        IntPtr found = IntPtr.Zero;
        try
        {
            Win32.EnumWindows((hWnd, lParam) =>
            {
                if (!IsUsableTopLevelWindow(hWnd)) return true;
                if (Win32.GetWindowThreadProcessId(hWnd, out uint pid) == 0 || pid != wanted) return true;
                found = hWnd;
                return false;
            }, IntPtr.Zero);
        }
        catch (Exception)
        {
            return IntPtr.Zero;
        }
        return found;
    }

    private static IntPtr FindNewWindowForExecutable(ExecutableTarget target, IReadOnlySet<IntPtr> windowsBeforeLaunch)
    {
        var processMatches = new Dictionary<uint, bool>();
        IntPtr found = IntPtr.Zero;
        try
        {
            Win32.EnumWindows((hWnd, lParam) =>
            {
                if (windowsBeforeLaunch.Contains(hWnd)) return true;
                if (!IsUsableTopLevelWindow(hWnd)) return true;
                if (!WindowBelongsToTarget(hWnd, target, processMatches)) return true;
                found = hWnd;
                return false;
            }, IntPtr.Zero);
        }
        catch (Exception)
        {
            return IntPtr.Zero;
        }
        return found;
    }

    private static bool WindowBelongsToTarget(IntPtr hWnd, ExecutableTarget target, Dictionary<uint, bool> processMatches)
    {
        if (Win32.GetWindowThreadProcessId(hWnd, out uint pid) == 0 || pid == 0) return false;
        if (!processMatches.TryGetValue(pid, out bool matches))
        {
            matches = false;
            try
            {
                using Process process = Process.GetProcessById(unchecked((int)pid));
                matches = target.Matches(process);
            }
            catch (Exception)
            {
                // Process exited or access is denied: not a match for this poll.
            }
            processMatches[pid] = matches;
        }
        return matches;
    }

    /// <summary>
    /// A "usable" top-level window is visible, unowned, not a tool window, titled, not cloaked (e.g. a
    /// suspended UWP frame) and has a non-empty rectangle. This filters out the many hidden helper
    /// windows applications create alongside their real main window.
    /// </summary>
    internal static bool IsUsableTopLevelWindow(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return false;
        try
        {
            if (!Win32.IsWindowVisible(hWnd)) return false;
            if (Win32.GetWindow(hWnd, Win32.GW_OWNER) != IntPtr.Zero) return false;
            long exStyle = Win32.GetWindowLongPtr(hWnd, Win32.GWL_EXSTYLE).ToInt64();
            if ((exStyle & Win32.WS_EX_TOOLWINDOW) != 0) return false;
            if (Win32.GetWindowTextLength(hWnd) <= 0) return false;
            if (IsCloaked(hWnd)) return false;
            if (!Win32.GetWindowRect(hWnd, out Win32.RECT rect)) return false;
            return rect.Width > 0 && rect.Height > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool IsCloaked(IntPtr hWnd)
    {
        try
        {
            int hr = Win32.DwmGetWindowAttribute(hWnd, Win32.DWMWA_CLOAKED, out int cloaked, sizeof(int));
            return hr == 0 && cloaked != 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // ---- Positioning -----------------------------------------------------------------------------------------------

    /// <summary>Applies the placement. Returns null on success, otherwise a problem description.</summary>
    public async Task<string?> ApplyPlacementAsync(IntPtr windowHandle, WindowPlacementRequest request, CancellationToken ct)
    {
        try
        {
            if (windowHandle == IntPtr.Zero || !Win32.IsWindow(windowHandle))
                return "the application window no longer exists.";

            return request.State switch
            {
                PlacementState.Maximized => await ApplyMaximizedAsync(windowHandle, request, ct).ConfigureAwait(false),
                PlacementState.Minimized => await ApplyMinimizedAsync(windowHandle, ct).ConfigureAwait(false),
                _ => await ApplyNormalAsync(windowHandle, request.Rect, ct).ConfigureAwait(false),
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    private static async Task<string?> ApplyNormalAsync(IntPtr hWnd, PixelRect target, CancellationToken ct)
    {
        string? problem = null;
        for (int attempt = 0; attempt < PlacementVerifyAttempts; attempt++)
        {
            if (!Win32.IsWindow(hWnd)) return "the application window was closed before it could be positioned.";

            // SW_SHOWNOACTIVATE restores a minimized/maximized window to its normal size without
            // activating it. For an already normal window it is a harmless no-op.
            if (attempt == 0 || Win32.IsIconic(hWnd) || Win32.IsZoomed(hWnd))
                Win32.ShowWindow(hWnd, Win32.SW_SHOWNOACTIVATE);

            Win32.SetWindowPos(
                hWnd, IntPtr.Zero, target.X, target.Y, target.Width, target.Height,
                Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER);

            problem = CheckNormal(hWnd, target);
            if (problem is null) return null;

            await Task.Delay(PlacementVerifyDelayMs * (attempt + 1), ct).ConfigureAwait(false);
        }
        return problem;
    }

    private static string? CheckNormal(IntPtr hWnd, PixelRect target)
    {
        if (Win32.IsIconic(hWnd)) return "the window remained minimized.";
        if (Win32.IsZoomed(hWnd)) return "the window remained maximized.";
        if (!Win32.GetWindowRect(hWnd, out Win32.RECT actual)) return "the window's position could not be read back.";
        if (Math.Abs(actual.Left - target.X) > RectTolerancePx ||
            Math.Abs(actual.Top - target.Y) > RectTolerancePx ||
            Math.Abs(actual.Width - target.Width) > RectTolerancePx ||
            Math.Abs(actual.Height - target.Height) > RectTolerancePx)
        {
            return $"Windows placed the window at ({actual.Left},{actual.Top}) {actual.Width}×{actual.Height} " +
                   $"instead of the requested ({target.X},{target.Y}) {target.Width}×{target.Height}.";
        }
        return null;
    }

    private static async Task<string?> ApplyMaximizedAsync(IntPtr hWnd, WindowPlacementRequest request, CancellationToken ct)
    {
        PixelRect area = request.DisplayWorkArea;
        string? problem = null;
        for (int attempt = 0; attempt < PlacementVerifyAttempts; attempt++)
        {
            if (!Win32.IsWindow(hWnd)) return "the application window was closed before it could be positioned.";

            // Maximize always fills the monitor that currently hosts the window, so first move the
            // window's normal rectangle onto the target display (without activating it), then maximize.
            if (Win32.IsIconic(hWnd) || Win32.IsZoomed(hWnd))
                Win32.ShowWindow(hWnd, Win32.SW_SHOWNOACTIVATE);

            Win32.SetWindowPos(
                hWnd, IntPtr.Zero, area.X, area.Y, area.Width, area.Height,
                Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER);

            if (!Win32.IsZoomed(hWnd)) Win32.ShowWindow(hWnd, Win32.SW_SHOWMAXIMIZED);

            problem = CheckMaximized(hWnd, request.Display, area);
            if (problem is null) return null;

            await Task.Delay(PlacementVerifyDelayMs * (attempt + 1), ct).ConfigureAwait(false);
        }
        return problem;
    }

    private static string? CheckMaximized(IntPtr hWnd, DisplayInfo display, PixelRect area)
    {
        if (!Win32.IsZoomed(hWnd)) return "the window did not maximize.";
        if (!Win32.GetWindowRect(hWnd, out Win32.RECT actual)) return "the window's position could not be read back.";

        // Some frameworks pad or customise their maximized bounds, so the test for success is that the
        // window is maximized and its centre lies on the target display (not the size of the frame).
        long centerX = (long)actual.Left + actual.Width / 2;
        long centerY = (long)actual.Top + actual.Height / 2;
        bool onTargetDisplay =
            centerX >= display.X && centerX < (long)display.X + display.Width &&
            centerY >= display.Y && centerY < (long)display.Y + display.Height;

        if (!onTargetDisplay)
        {
            return $"the window maximized at ({actual.Left},{actual.Top}) {actual.Width}×{actual.Height} " +
                   $"instead of on display {display.Id} ({area.X},{area.Y}) {area.Width}×{area.Height}.";
        }
        return null;
    }

    private static async Task<string?> ApplyMinimizedAsync(IntPtr hWnd, CancellationToken ct)
    {
        for (int attempt = 0; attempt < PlacementVerifyAttempts; attempt++)
        {
            if (!Win32.IsWindow(hWnd)) return "the application window was closed before it could be positioned.";
            if (!Win32.IsIconic(hWnd)) Win32.ShowWindow(hWnd, Win32.SW_SHOWMINNOACTIVE);
            if (Win32.IsIconic(hWnd)) return null;
            await Task.Delay(PlacementVerifyDelayMs * (attempt + 1), ct).ConfigureAwait(false);
        }
        return "the window could not be minimized.";
    }

    // ---- Executable identity ----------------------------------------------------------------------------------------

    /// <summary>Matches a process against the executable named in an action's Target.</summary>
    private sealed class ExecutableTarget
    {
        private ExecutableTarget(string processName, string? fullPath)
        {
            ProcessName = processName;
            FullPath = fullPath;
        }

        /// <summary>Process name without ".exe" (what <see cref="Process.ProcessName"/> returns).</summary>
        public string ProcessName { get; }

        /// <summary>Normalized full path when the Target is a fully qualified file path.</summary>
        public string? FullPath { get; }

        public static ExecutableTarget? TryCreate(string? executablePath)
        {
            string path = (executablePath ?? string.Empty).Trim().Trim('"');
            if (path.Length == 0) return null;

            string fileName;
            string? fullPath = null;
            try
            {
                fileName = Path.GetFileName(path);
                if (fileName.Length == 0) return null;
                if (Path.IsPathFullyQualified(path)) fullPath = Path.GetFullPath(path);
            }
            catch (Exception)
            {
                return null;
            }

            string processName = fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? fileName.Substring(0, fileName.Length - 4)
                : fileName;
            if (processName.Length == 0) return null;
            return new ExecutableTarget(processName, fullPath);
        }

        public bool Matches(Process process)
        {
            string? processName;
            try { processName = process.ProcessName; }
            catch (Exception) { return false; }

            if (!string.Equals(processName, ProcessName, StringComparison.OrdinalIgnoreCase)) return false;
            if (FullPath is null) return true;

            try
            {
                string? modulePath = process.MainModule?.FileName;
                if (!string.IsNullOrEmpty(modulePath))
                {
                    return string.Equals(Path.GetFullPath(modulePath), FullPath, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch (Exception)
            {
                // Elevated / protected process: MainModule is inaccessible. Trust the process name.
            }
            return true;
        }
    }
}
