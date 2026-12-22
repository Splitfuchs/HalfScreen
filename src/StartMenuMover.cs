using System.Diagnostics;
using Microsoft.Win32;
using static HalfScreen.Native;

namespace HalfScreen;

/// Laesst das Startmenue (Open-Shell) in der Zone aufgehen, in der gerade die Maus ist - ohne Springen:
///  1. Wechselt die Maus die Zone, stellt HalfScreen vorab Open-Shells "HorizontalMenuOffset" um und laedt
///     Open-Shell neu. Open-Shell zeichnet das Menue dann gleich an der richtigen Stelle.
///  2. Sicherheitsnetz: geht das Menue trotzdem falsch auf (Taste genau beim Zonenwechsel), wird es versetzt.
/// Das eingebaute Windows-11-Startmenue laesst sich nicht verschieben (Windows zeichnet es unabhaengig
/// von seiner Fensterposition, getestet auf Build 26300) - dafuer gibt es hier bewusst keinen Code.
internal sealed class StartMenuMover : IDisposable
{
    private const string OpenShellMenuClass = "OpenShell.CMenuContainer";
    private static readonly string OpenShellExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Open-Shell", "StartMenu.exe");
    private const string OpenShellKey = @"Software\OpenShell\StartMenu\Settings";
    private readonly string _baseFile;

    private readonly Func<Config> _cfg;
    private readonly Action<string> _log;
    private readonly WinEventDelegate _proc;
    private readonly List<IntPtr> _hooks = new();
    private readonly System.Windows.Forms.Timer _timer;
    private readonly bool _openShell = File.Exists(OpenShellExe);

    // Vorab-Versatz
    private int _base = int.MinValue;      // x, an dem Open-Shell das Menue ohne Versatz zeichnet (selbstkalibrierend)
    private int _offset;                   // aktuell eingestellter Versatz
    private int _appliedZone = -1, _pendingZone = -1;
    private DateTime _pendingSince;

    // Sicherheitsnetz
    private IntPtr _menu;
    private int _x;
    private DateTime _holdUntil;

    public bool Paused { get; set; }

    private readonly System.Windows.Forms.Timer _holdTimer;
    private IntPtr _holdHook;            // Positionsereignisse nur, solange das Menue gerade aufgeht

    public StartMenuMover(Func<Config> cfg, string dataDir, Action<string> log)
    {
        _cfg = cfg; _log = log; _baseFile = Path.Combine(dataDir, "startmenu-base.txt");
        _proc = OnEvent;
        var h = SetWinEventHook(EVENT_OBJECT_SHOW, EVENT_OBJECT_SHOW, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        if (h != IntPtr.Zero) _hooks.Add(h);
        _holdTimer = new System.Windows.Forms.Timer { Interval = 850 };
        _holdTimer.Tick += (_, _) => EndHold();
        if (_openShell)
        {
            try { using var k = Registry.CurrentUser.OpenSubKey(OpenShellKey); _offset = k?.GetValue("HorizontalMenuOffset") is int o ? o : 0; } catch { }
            try { if (int.TryParse(File.ReadAllText(_baseFile).Trim(), out var b)) _base = b; } catch { }
        }
        _timer = new System.Windows.Forms.Timer { Interval = 100 };
        _timer.Tick += (_, _) => TrackMouse();
        _timer.Start();
    }

    // ---------------- 1. Vorab-Versatz je nach Mausseite ----------------

    private void TrackMouse()
    {
        if (!_openShell || Paused || !_cfg().StartMenuFollowsMouse || _base == int.MinValue) return;
        if (!GetCursorPos(out var pt)) return;
        var mon = MonitorRectAt(pt);
        if (mon.Width < _cfg().MinMonitorWidth) return;
        var zones = Zones.For(mon, _cfg());
        int z = Zones.IndexAt(zones, pt.X);
        if (z == _appliedZone) { _pendingZone = -1; return; }
        if (z != _pendingZone) { _pendingZone = z; _pendingSince = DateTime.Now; return; }
        if ((DateTime.Now - _pendingSince).TotalMilliseconds < 250) return;
        ApplyOffset(zones[z].Left - _base);
        _appliedZone = z; _pendingZone = -1;
    }

    private void ApplyOffset(int offset)
    {
        if (offset == _offset) return;
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(OpenShellKey);
            k.SetValue("HorizontalMenuOffset", offset, RegistryValueKind.DWord);
            using var p = Process.Start(new ProcessStartInfo(OpenShellExe, "-reloadsettings") { UseShellExecute = false, CreateNoWindow = true });
            _offset = offset;
            _log($"Startmenue: Versatz {offset} gesetzt (Basis {_base})");
        }
        catch (Exception ex) { _log("Startmenue: Versatz setzen fehlgeschlagen: " + ex.Message); }
    }

    private static RECT MonitorRectAt(POINT pt)
    {
        var hm = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
        var mi = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        return GetMonitorInfo(hm, ref mi) ? mi.rcMonitor : default;
    }

    // ---------------- 2. Sicherheitsnetz + Kalibrierung ----------------

    private void OnEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (Paused || hwnd == IntPtr.Zero || idObject != OBJID_WINDOW || !_cfg().StartMenuFollowsMouse) return;
        try
        {
            // Kurz nach dem Oeffnen seitlich festhalten
            if (hwnd == _menu && DateTime.Now < _holdUntil)
            {
                if (GetWindowRect(hwnd, out var cur) && cur.Height > 100 && cur.Left != _x)
                    SetWindowPos(hwnd, IntPtr.Zero, _x, cur.Top, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
                return;
            }
            if (ev != EVENT_OBJECT_SHOW || ClassName(hwnd) != OpenShellMenuClass) return;

            // Nur das Hauptmenue - Untermenues richtet Open-Shell selbst daran aus
            bool otherVisible = false;
            EnumWindows((h, _) => { if (h != hwnd && IsWindowVisible(h) && ClassName(h) == OpenShellMenuClass) { otherVisible = true; return false; } return true; }, IntPtr.Zero);
            if (otherVisible) return;

            if (!GetWindowRect(hwnd, out var r) || r.Height < 100 || !TryGetMonitor(hwnd, out var mon, out var work)) return;
            var cfg = _cfg();
            if (mon.Width < cfg.MinMonitorWidth) return;

            // Kalibrieren: wo zeichnet Open-Shell das Menue ohne Versatz?
            int baseNow = r.Left - _offset;
            if (_base != baseNow)
            {
                _log($"Startmenue: Basis kalibriert {_base} -> {baseNow}");
                _base = baseNow; _appliedZone = -1;
                try { File.WriteAllText(_baseFile, baseNow.ToString()); } catch { }
            }

            GetCursorPos(out var pt);
            var zones = Zones.For(mon, cfg);
            int zi = Zones.IndexAt(zones, pt.X);
            var zone = Zones.InWork(zones[zi], work);
            // Nur seitlich korrigieren: die Hoehe setzt Open-Shell selbst richtig (auch bei ausgeblendeter Taskleiste)
            _x = zone.Left; _menu = hwnd;
            _holdUntil = DateTime.Now.AddMilliseconds(800);
            BeginHold(hwnd);
            if (r.Left != _x)
            {
                SetWindowPos(hwnd, IntPtr.Zero, _x, r.Top, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
                _log($"Startmenue: nachgeschoben auf x={_x} (war {r})");
            }
            // Fuer das naechste Mal gleich passend einstellen
            if (_openShell) { ApplyOffset(zones[zi].Left - _base); _appliedZone = zi; }
        }
        catch (Exception ex) { _log("Startmenue: " + ex.Message); }
    }

    private void BeginHold(IntPtr hwnd)
    {
        EndHold();
        GetWindowThreadProcessId(hwnd, out var pid);
        _holdHook = SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, _proc, pid, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        _holdTimer.Start();
    }

    private void EndHold()
    {
        _holdTimer.Stop();
        if (_holdHook != IntPtr.Zero) { UnhookWinEvent(_holdHook); _holdHook = IntPtr.Zero; }
    }

    public void Dispose()
    {
        EndHold(); _holdTimer.Dispose();
        _timer.Dispose();
        foreach (var h in _hooks) UnhookWinEvent(h);
        _hooks.Clear();
    }
}
