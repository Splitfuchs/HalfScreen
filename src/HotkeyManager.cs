using System.Windows.Forms;
using static HalfScreen.Native;

namespace HalfScreen;

/// Globale Tastenkuerzel ueber RegisterHotKey (kein Tastatur-Hook, kein Eingriff in andere Prozesse).
internal sealed class HotkeyManager : NativeWindow, IDisposable
{
    private readonly Dictionary<int, string> _ids = new();
    private readonly Action<string> _onHotkey;
    private readonly Action<string> _log;
    public List<string> Failed { get; } = new();

    public HotkeyManager(Action<string> onHotkey, Action<string> log)
    {
        _onHotkey = onHotkey; _log = log;
        CreateHandle(new CreateParams { Caption = ControlWindowTitle });
        // Nachricht der (nicht erhoehten) zweiten Instanz zulassen, obwohl HalfScreen mit Adminrechten laeuft
        ChangeWindowMessageFilterEx(Handle, WM_OPEN_SETTINGS, 1, IntPtr.Zero);
    }

    public void Register(Dictionary<string, string> map)
    {
        UnregisterAll();
        Failed.Clear();
        int id = 1;
        foreach (var (action, combo) in map)
        {
            if (string.IsNullOrWhiteSpace(combo)) continue;
            if (!TryParse(combo, out var mods, out var vk)) { Failed.Add($"{combo} ({L.T("unbekannt", "not recognized")})"); _log($"Kuerzel nicht lesbar: {action} = {combo}"); continue; }
            if (RegisterHotKey(Handle, id, mods | MOD_NOREPEAT, vk)) { _ids[id] = action; id++; }
            else { Failed.Add($"{combo} ({L.T("belegt", "in use")})"); _log($"Kuerzel {combo} fuer {action} ist schon von einem anderen Programm belegt"); }
        }
        _log($"Tastenkuerzel registriert: {_ids.Count}" + (Failed.Count > 0 ? $", fehlgeschlagen: {string.Join(", ", Failed)}" : ""));
    }

    private void UnregisterAll()
    {
        foreach (var id in _ids.Keys) UnregisterHotKey(Handle, id);
        _ids.Clear();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_OPEN_SETTINGS) { _onHotkey("OpenSettings"); return; }
        if (m.Msg == WM_HOTKEY && _ids.TryGetValue((int)m.WParam, out var action))
        {
            try { _onHotkey(action); } catch (Exception ex) { _log("Kuerzel-Fehler: " + ex.Message); }
            return;
        }
        base.WndProc(ref m);
    }

    /// "Ctrl+Alt+Left", "Strg+Umschalt+F5", "Win+Alt+2" ...
    public static bool TryParse(string combo, out uint mods, out uint vk)
    {
        mods = 0; vk = 0;
        foreach (var raw in combo.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var p = raw.ToLowerInvariant();
            switch (p)
            {
                case "ctrl" or "strg" or "control": mods |= MOD_CONTROL; continue;
                case "alt": mods |= MOD_ALT; continue;
                case "shift" or "umschalt": mods |= MOD_SHIFT; continue;
                case "win" or "windows": mods |= MOD_WIN; continue;
            }
            if (vk != 0) return false;
            if (p.Length == 1 && char.IsLetterOrDigit(p[0])) { vk = char.ToUpperInvariant(p[0]); continue; }
            p = p switch { "links" => "left", "rechts" => "right", "hoch" => "up", "runter" => "down", "bildauf" => "pageup", "bildab" => "pagedown", "pos1" => "home", "ende" => "end", "einfg" => "insert", "entf" => "delete", _ => p };
            if (Enum.TryParse<Keys>(p, true, out var k)) { vk = (uint)k; continue; }
            return false;
        }
        return vk != 0 && mods != 0;
    }

    public void Dispose()
    {
        UnregisterAll();
        DestroyHandle();
    }
}
