using System.ComponentModel;
using System.Runtime.InteropServices;

namespace IronManEnv.Runtime;

public readonly record struct ParsedHotkey(uint VirtualKey, uint Modifiers, string Canonical);

/// <summary>Parses user-friendly shortcut strings such as "Ctrl+Alt+Space".</summary>
public static class HotkeyParser
{
    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;
    public const uint ModNoRepeat = 0x4000;

    public static bool TryParse(string? text, out ParsedHotkey hotkey, out string error)
    {
        hotkey = default;
        error = "";
        if (string.IsNullOrWhiteSpace(text)) { error = "Shortcut is empty."; return false; }

        var parts = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) { error = "Shortcut is empty."; return false; }

        uint modifiers = 0;
        for (var i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].Trim().ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    modifiers |= ModControl;
                    break;
                case "alt":
                    modifiers |= ModAlt;
                    break;
                case "shift":
                    modifiers |= ModShift;
                    break;
                case "win":
                case "windows":
                case "super":
                    modifiers |= ModWin;
                    break;
                default:
                    error = $"Unknown modifier '{parts[i]}'. Use Ctrl, Alt, Shift, or Win.";
                    return false;
            }
        }

        var keyName = parts[^1].Trim();
        if (!TryParseKey(keyName, out var key))
        {
            error = $"Unknown key '{keyName}'.";
            return false;
        }

        if (modifiers == 0 && !keyName.StartsWith('F'))
        {
            error = "Use at least one modifier (Ctrl, Alt, Shift, or Win) with a letter, digit, or Space key.";
            return false;
        }

        var canonicalModifiers = new List<string>(4);
        if ((modifiers & ModControl) != 0) canonicalModifiers.Add("Ctrl");
        if ((modifiers & ModAlt) != 0) canonicalModifiers.Add("Alt");
        if ((modifiers & ModShift) != 0) canonicalModifiers.Add("Shift");
        if ((modifiers & ModWin) != 0) canonicalModifiers.Add("Win");
        canonicalModifiers.Add(CanonicalKeyName(keyName));

        hotkey = new ParsedHotkey(key, modifiers, string.Join("+", canonicalModifiers));
        return true;
    }

    private static bool TryParseKey(string keyName, out uint key)
    {
        var name = keyName.Trim().ToUpperInvariant();
        if (name.Length == 1)
        {
            var c = name[0];
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9') { key = c; return true; }
        }
        if (name.StartsWith('F') && int.TryParse(name.AsSpan(1), out var fn) && fn is >= 1 and <= 24)
        {
            key = (uint)(0x70 + fn - 1);
            return true;
        }
        key = name switch
        {
            "SPACE" or "SPACEBAR" => 0x20,
            "TAB" => 0x09,
            "ENTER" or "RETURN" => 0x0D,
            "ESC" or "ESCAPE" => 0x1B,
            "BACKSPACE" or "BACK" => 0x08,
            "DELETE" or "DEL" => 0x2E,
            "INSERT" or "INS" => 0x2D,
            "HOME" => 0x24,
            "END" => 0x23,
            "PAGEUP" or "PGUP" => 0x21,
            "PAGEDOWN" or "PGDN" => 0x22,
            "UP" or "UPARROW" => 0x26,
            "DOWN" or "DOWNARROW" => 0x28,
            "LEFT" or "LEFTARROW" => 0x25,
            "RIGHT" or "RIGHTARROW" => 0x27,
            "PRINTSCREEN" or "PRTSC" or "SNAPSHOT" => 0x2C,
            "PAUSE" or "BREAK" => 0x13,
            "CAPSLOCK" or "CAPITAL" => 0x14,
            "NUMLOCK" => 0x90,
            "SCROLLLOCK" or "SCROLL" => 0x91,
            "APPS" or "MENU" => 0x5D,
            "MULTIPLY" => 0x6A,
            "ADD" => 0x6B,
            "SUBTRACT" => 0x6D,
            "DECIMAL" => 0x6E,
            "DIVIDE" => 0x6F,
            _ => 0
        };
        return key != 0;
    }

    private static string CanonicalKeyName(string original) =>
        original.Trim().ToUpperInvariant() switch
        {
            "SPACEBAR" => "Space",
            "ESCAPE" => "Esc",
            "RETURN" => "Enter",
            "DEL" => "Delete",
            "INS" => "Insert",
            "PGUP" => "PageUp",
            "PGDN" => "PageDown",
            "PRTSC" or "SNAPSHOT" => "PrintScreen",
            "BACK" => "Backspace",
            "UPARROW" => "Up",
            "DOWNARROW" => "Down",
            "LEFTARROW" => "Left",
            "RIGHTARROW" => "Right",
            var s when s.Length <= 1 => s,
            var s when s.StartsWith('F') && int.TryParse(s.AsSpan(1), out _) => s,
            var s => char.ToUpperInvariant(s[0]) + s[1..].ToLowerInvariant()
        };
}

/// <summary>Owns one Windows global hotkey and raises Pressed on the thread that created it.</summary>
public sealed class HotkeyManager : NativeWindow, IDisposable
{
    private const int WmHotkey = 0x0312;
    private const int HotkeyId = 0x49AE;
    private readonly SynchronizationContext? _context;
    private bool _registered;
    private string? _registeredText;
    private bool _disposed;

    public event EventHandler? Pressed;
    public string? CurrentHotkey => _registered ? _registeredText : null;

    public HotkeyManager()
    {
        _context = SynchronizationContext.Current;
        CreateHandle(new CreateParams { Caption = "IRON-Man-Env Hotkey Sink" });
    }

    public bool Register(string? hotkeyText, out string error)
    {
        error = "";
        if (_disposed) { error = "Hotkey manager has been disposed."; return false; }
        if (!HotkeyParser.TryParse(hotkeyText, out var parsed, out error)) return false;

        var previous = _registeredText;
        UnregisterCore();

        if (TryRegisterNative(parsed))
        {
            _registered = true;
            _registeredText = parsed.Canonical;
            return true;
        }

        error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
        // Restore the previous working shortcut if the new one could not be claimed.
        if (previous is not null && HotkeyParser.TryParse(previous, out var oldParsed, out _) && TryRegisterNative(oldParsed))
        {
            _registered = true;
            _registeredText = previous;
        }
        return false;
    }

    private bool TryRegisterNative(ParsedHotkey parsed) =>
        RegisterHotKey(Handle, HotkeyId, parsed.Modifiers | HotkeyParser.ModNoRepeat, parsed.VirtualKey);

    private void UnregisterCore()
    {
        if (_registered)
        {
            UnregisterHotKey(Handle, HotkeyId);
            _registered = false;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotkey && m.WParam.ToInt64() == HotkeyId)
        {
            if (_context is not null) _context.Post(_ => Pressed?.Invoke(this, EventArgs.Empty), null);
            else Pressed?.Invoke(this, EventArgs.Empty);
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        UnregisterCore();
        if (Handle != IntPtr.Zero) DestroyHandle();
        GC.SuppressFinalize(this);
    }

    ~HotkeyManager()
    {
        if (!_disposed && Handle != IntPtr.Zero) UnregisterHotKey(Handle, HotkeyId);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
