using System.Runtime.InteropServices;
using System.Text;
using IronManEnv.Core;
using Microsoft.Win32;

namespace IronManEnv.Workspace;

/// <summary>
/// Read-only enumeration of the active displays. The work area comes from <c>GetMonitorInfo</c> (the same
/// data <c>Screen.WorkingArea</c> exposes), rotation comes from <c>EnumDisplaySettings</c>. The thread is
/// temporarily switched to PerMonitorV2 awareness for the duration of the call so the rectangles are always
/// physical pixels, even if the calling thread/process is not DPI aware. No display setting is ever written.
/// </summary>
public sealed class WindowsDisplayService : IDisplayService
{
    // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 (Windows 10 1703+). Passing it to SetThreadDpiAwarenessContext
    // only affects the current thread and is restored in a finally block.
    private static readonly IntPtr PerMonitorAwareV2 = new(-4);

    private const int MonitorInfoPrimary = 1;
    private const int EnumerateCurrentSettings = -1;
    private const int EdidNameDescriptor = 0xFC;
    private const int EdidDescriptorStart = 54;
    private const int EdidDescriptorLength = 18;
    private const int EdidDescriptorCount = 4;
    private const int EdidMinimumLength = 128;

    /// <summary>
    /// Returns one <see cref="DisplayInfo"/> per active display, ordered left-to-right/top-to-bottom for
    /// stable "Display N" labels. Never throws: a monitor that cannot be inspected is skipped and an
    /// unavailable monitor model simply yields an empty <see cref="DisplayInfo.MonitorName"/>.
    /// </summary>
    public IReadOnlyList<DisplayInfo> GetDisplays()
    {
        IntPtr previousContext = IntPtr.Zero;
        bool contextChanged = false;
        try
        {
            try
            {
                previousContext = Win32.SetThreadDpiAwarenessContext(PerMonitorAwareV2);
                contextChanged = previousContext != IntPtr.Zero;
            }
            catch (Exception)
            {
                // Entry point missing on an older OS: carry on with the process' own awareness.
            }

            return EnumerateDisplays();
        }
        catch (Exception)
        {
            return Array.Empty<DisplayInfo>();
        }
        finally
        {
            if (contextChanged)
            {
                try { Win32.SetThreadDpiAwarenessContext(previousContext); }
                catch (Exception) { /* nothing sensible left to do */ }
            }
        }
    }

    private static IReadOnlyList<DisplayInfo> EnumerateDisplays()
    {
        var raw = new List<RawDisplay>();
        Win32.MonitorEnumProc callback = (IntPtr hMonitor, IntPtr hdcMonitor, ref Win32.RECT monitorRect, IntPtr data) =>
        {
            try
            {
                RawDisplay? display = DescribeMonitor(hMonitor);
                if (display is not null) raw.Add(display);
            }
            catch (Exception)
            {
                // Skip just this monitor; still enumerate the others.
            }
            return true;
        };

        Win32.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        if (raw.Count == 0) return Array.Empty<DisplayInfo>();

        raw.Sort(static (a, b) =>
        {
            int byX = a.X.CompareTo(b.X);
            if (byX != 0) return byX;
            int byY = a.Y.CompareTo(b.Y);
            if (byY != 0) return byY;
            return string.Compare(a.DeviceName, b.DeviceName, StringComparison.OrdinalIgnoreCase);
        });

        var result = new List<DisplayInfo>(raw.Count);
        for (int i = 0; i < raw.Count; i++)
        {
            RawDisplay r = raw[i];
            result.Add(new DisplayInfo
            {
                Id = r.DeviceName,
                DeviceName = r.DeviceName,
                Label = FormatLabel(i + 1, r.IsPrimary, r.RotationDegrees, r.IsPortrait, r.Width, r.Height),
                MonitorName = r.MonitorName,
                X = r.X,
                Y = r.Y,
                Width = r.Width,
                Height = r.Height,
                IsPrimary = r.IsPrimary,
                IsPortrait = r.IsPortrait,
                RotationDegrees = r.RotationDegrees,
            });
        }
        return result;
    }

    private static RawDisplay? DescribeMonitor(IntPtr hMonitor)
    {
        var info = new Win32.MONITORINFOEXW { cbSize = Marshal.SizeOf<Win32.MONITORINFOEXW>() };
        if (!Win32.GetMonitorInfo(hMonitor, ref info)) return null;

        string deviceName = (info.szDevice ?? string.Empty).TrimEnd('\0');
        if (deviceName.Length == 0) return null;

        // rcWork is the usable work area (taskbar / docked app bars excluded), in physical pixels.
        Win32.RECT work = info.rcWork;
        int width = Math.Max(0, work.Right - work.Left);
        int height = Math.Max(0, work.Bottom - work.Top);

        int rotationDegrees = 0;
        bool rotationKnown = false;
        try
        {
            var devMode = new Win32.DEVMODEW { dmSize = (ushort)Marshal.SizeOf<Win32.DEVMODEW>() };
            if (Win32.EnumDisplaySettings(deviceName, EnumerateCurrentSettings, ref devMode))
            {
                int orientation = devMode.dmDisplayOrientation;
                if (orientation is >= 0 and <= 3)
                {
                    rotationDegrees = orientation * 90;
                    rotationKnown = true;
                }
            }
        }
        catch (Exception)
        {
            // Fall back to the aspect ratio of the work area below.
        }

        bool isPortrait = rotationKnown ? IsPortraitRotation(rotationDegrees) : height > width;

        string monitorName = string.Empty;
        try { monitorName = GetMonitorName(deviceName); }
        catch (Exception) { /* model information is optional */ }

        return new RawDisplay(
            deviceName,
            monitorName,
            work.Left,
            work.Top,
            width,
            height,
            (info.dwFlags & MonitorInfoPrimary) != 0,
            isPortrait,
            rotationDegrees);
    }

    internal static bool IsPortraitRotation(int rotationDegrees) => rotationDegrees is 90 or 270;

    /// <summary>Human readable label, e.g. "Display 1 · Primary · Landscape · 1920×1020".</summary>
    internal static string FormatLabel(int displayNumber, bool isPrimary, int rotationDegrees, bool isPortrait, int width, int height)
    {
        string orientation = rotationDegrees switch
        {
            90 => "Portrait",
            180 => "Landscape (flipped)",
            270 => "Portrait (flipped)",
            _ => isPortrait ? "Portrait" : "Landscape",
        };
        string primary = isPrimary ? "Primary · " : string.Empty;
        return $"Display {displayNumber} · {primary}{orientation} · {width}×{height}";
    }

    /// <summary>Best-effort monitor model lookup via <c>EnumDisplayDevices</c> and the EDID name descriptor.</summary>
    private static string GetMonitorName(string deviceName)
    {
        var device = new Win32.DISPLAY_DEVICEW { cb = Marshal.SizeOf<Win32.DISPLAY_DEVICEW>() };
        if (!Win32.EnumDisplayDevices(deviceName, 0, ref device, 0)) return string.Empty;

        string fromEdid = string.Empty;
        try { fromEdid = ReadMonitorNameFromRegistry(device.DeviceID); }
        catch (Exception) { /* registry may be unavailable or access denied */ }
        if (!string.IsNullOrWhiteSpace(fromEdid)) return NormalizeName(fromEdid);

        return NormalizeName(device.DeviceString ?? string.Empty);
    }

    private static string NormalizeName(string value)
    {
        var sb = new StringBuilder(value.Length);
        bool pendingSpace = false;
        foreach (char c in value)
        {
            if (char.IsWhiteSpace(c) || c == '\0')
            {
                if (sb.Length > 0) pendingSpace = true;
                continue;
            }
            if (pendingSpace) { sb.Append(' '); pendingSpace = false; }
            sb.Append(c);
        }
        return sb.ToString().Trim();
    }

    /// <summary>
    /// Resolves the monitor's registry instance from the device id returned by <c>EnumDisplayDevices</c>
    /// (MONITOR\&lt;hardware id&gt;\&lt;class guid&gt;\&lt;class instance&gt;), then reads that instance's EDID and
    /// extracts the 0xFC "monitor name" descriptor. Returns an empty string when anything is missing.
    /// </summary>
    internal static string ReadMonitorNameFromRegistry(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return string.Empty;
        string[] parts = deviceId.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return string.Empty;
        string hardwareId = parts[1].Trim();
        string classInstance = parts.Length >= 4 ? parts[^1].Trim() : string.Empty;
        if (hardwareId.Length == 0) return string.Empty;

        using RegistryKey baseKey = RegistryKey.OpenBaseKey(
            RegistryHive.LocalMachine,
            Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default);
        using RegistryKey? displayKey = baseKey.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\DISPLAY\" + hardwareId);
        if (displayKey is null) return string.Empty;

        string firstFound = string.Empty;
        foreach (string instanceName in displayKey.GetSubKeyNames())
        {
            try
            {
                using RegistryKey? instanceKey = displayKey.OpenSubKey(instanceName);
                if (instanceKey is null) continue;

                bool classInstanceMatches = false;
                if (classInstance.Length > 0 && instanceKey.GetValue("Driver") is string driver && driver.Length > 0)
                {
                    string[] driverParts = driver.Split('\\', StringSplitOptions.RemoveEmptyEntries);
                    classInstanceMatches = driverParts.Length > 0 &&
                        string.Equals(driverParts[^1], classInstance, StringComparison.OrdinalIgnoreCase);
                }

                using RegistryKey? parameters = instanceKey.OpenSubKey("Device Parameters");
                if (parameters?.GetValue("EDID") is not byte[] edid) continue;
                string name = ParseEdidMonitorName(edid);
                if (name.Length == 0) continue;
                if (classInstanceMatches) return name;
                if (firstFound.Length == 0) firstFound = name;
            }
            catch (Exception)
            {
                // Keep trying the other instances of the same monitor model.
            }
        }
        return firstFound;
    }

    /// <summary>Extracts the monitor name (0xFC descriptor) from an EDID block. Returns "" when not present.</summary>
    internal static string ParseEdidMonitorName(byte[]? edid)
    {
        if (edid is null || edid.Length < EdidMinimumLength) return string.Empty;
        if (edid[0] != 0x00 || edid[1] != 0xFF || edid[2] != 0xFF || edid[3] != 0xFF ||
            edid[4] != 0xFF || edid[5] != 0xFF || edid[6] != 0xFF || edid[7] != 0x00)
            return string.Empty;

        for (int index = 0; index < EdidDescriptorCount; index++)
        {
            int offset = EdidDescriptorStart + index * EdidDescriptorLength;
            if (offset + EdidDescriptorLength > edid.Length) break;
            if (edid[offset] != 0 || edid[offset + 1] != 0 || edid[offset + 2] != 0) continue;
            if (edid[offset + 3] != EdidNameDescriptor) continue;

            var sb = new StringBuilder(13);
            for (int i = offset + 5; i < offset + EdidDescriptorLength; i++)
            {
                byte b = edid[i];
                if (b == 0x0A || b == 0x00) break;
                if (b >= 0x20 && b < 0x7F) sb.Append((char)b);
            }
            string name = NormalizeName(sb.ToString());
            if (name.Length > 0) return name;
        }
        return string.Empty;
    }

    private sealed record RawDisplay(
        string DeviceName,
        string MonitorName,
        int X,
        int Y,
        int Width,
        int Height,
        bool IsPrimary,
        bool IsPortrait,
        int RotationDegrees);
}
