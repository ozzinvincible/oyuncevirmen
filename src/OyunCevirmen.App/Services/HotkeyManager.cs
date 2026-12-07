using System.Windows.Input;
using System.Windows.Interop;
using OyunCevirmen.App.Native;

namespace OyunCevirmen.App.Services;

/// <summary>Sistem geneli kısayollar (oyun öndeyken de çalışır). "Ctrl+Shift+F9" biçiminde yazılır.</summary>
public sealed class HotkeyManager : IDisposable
{
    private readonly HwndSource _source;
    private readonly Dictionary<int, Action> _actions = new();
    private int _nextId = 0x5100;

    public HotkeyManager()
    {
        var p = new HwndSourceParameters("OyunCevirmenHotkeys") { Width = 0, Height = 0, WindowStyle = 0, ParentWindow = new IntPtr(-3) /* HWND_MESSAGE */ };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
    }

    /// <summary>Kaydeder; başarısızsa (başka uygulama kullanıyor ya da yazım hatalı) hata metni döner.</summary>
    public string? Register(string gesture, Action action) => Register(gesture, action, out _);

    /// <summary>Kaydeder ve kimliğini verir (sonra yalnız bunu kaldırmak için). Başarısızsa id = 0.</summary>
    public string? Register(string gesture, Action action, out int id)
    {
        id = 0;
        if (string.IsNullOrWhiteSpace(gesture)) return null;
        if (!TryParse(gesture, out var mods, out var vk)) return $"'{gesture}' anlaşılamadı (ör. F9, Ctrl+F10, Ctrl+Shift+T).";
        int next = _nextId++;
        if (!Win32.RegisterHotKey(_source.Handle, next, mods | Win32.MOD_NOREPEAT, vk))
            return $"'{gesture}' başka bir uygulama tarafından kullanılıyor.";
        _actions[next] = action;
        id = next;
        return null;
    }

    public void Unregister(int id)
    {
        if (_actions.Remove(id)) Win32.UnregisterHotKey(_source.Handle, id);
    }

    public void UnregisterAll()
    {
        foreach (var id in _actions.Keys) Win32.UnregisterHotKey(_source.Handle, id);
        _actions.Clear();
    }

    public static bool TryParse(string gesture, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;
        var parts = gesture.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;
        foreach (var part in parts[..^1])
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl": case "control": case "kontrol": modifiers |= Win32.MOD_CONTROL; break;
                case "shift": modifiers |= Win32.MOD_SHIFT; break;
                case "alt": modifiers |= Win32.MOD_ALT; break;
                case "win": case "windows": modifiers |= Win32.MOD_WIN; break;
                default: return false;
            }
        }
        var keyName = parts[^1];
        if (keyName.Length == 1 && char.IsDigit(keyName[0])) keyName = "D" + keyName;
        if (!Enum.TryParse<Key>(keyName, ignoreCase: true, out var key) || key == Key.None) return false;
        vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        return vk != 0;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32.WM_HOTKEY && _actions.TryGetValue(wParam.ToInt32(), out var action))
        {
            handled = true;
            try { action(); } catch (Exception e) { Log.Error("Kısayol", e); }
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterAll();
        _source.Dispose();
    }
}
