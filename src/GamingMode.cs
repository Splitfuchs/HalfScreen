using System.Text;
using System.Text.Json;
using static HalfScreen.Native;

namespace HalfScreen;

/// Gaming-Modus: solange ein Spiel laeuft, wird die Taskleiste auf Auto-Hide geschaltet und (Standard)
/// komplett versteckt - sie erscheint auch nicht am unteren Rand oder bei Benachrichtigungen.
/// Der Originalzustand wird in einer Datei gemerkt und auch nach einem Absturz beim naechsten Start zurueckgesetzt.
internal sealed class GamingMode : IDisposable
{
    private sealed class SavedState { public int OriginalState { get; set; } public bool Hidden { get; set; } }

    private readonly Func<Config> _cfg;
    private readonly Func<bool> _gameRunning;
    private readonly Action<string> _log;
    private readonly Action<bool> _changed;
    private readonly string _stateFile;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly System.Windows.Forms.Timer _hideTimer;
    private readonly WinEventDelegate _showProc;
    private readonly WinEventDelegate _fgProc;
    private IntPtr _showHook;
    private readonly IntPtr _fgHook;
    private readonly Func<bool> _gameForeground;
    private bool? _manual;          // per Kuerzel/Menue erzwungen; wird zurueckgesetzt, wenn ein Spiel startet/endet
    private bool _lastGame;
    private bool _taskbarChanged;   // Taskleiste wurde von uns veraendert
    private int _originalState;
    private bool _hidden;           // Taskleisten-Fenster versteckt

    public bool Active { get; private set; }
    /// Liefert den Namen des laufenden Spiels fuers Protokoll.
    public Func<string?>? GameName { get; set; }
    public bool Paused { get; set; }

    public GamingMode(Func<Config> cfg, Func<bool> gameRunning, Func<bool> gameForeground, string stateFile, Action<string> log, Action<bool> changed)
    {
        _cfg = cfg; _gameRunning = gameRunning; _gameForeground = gameForeground; _stateFile = stateFile; _log = log; _changed = changed;
        _showProc = (_, _, hwnd, idObject, _, _, _) => { try { if (_hidden && idObject == OBJID_WINDOW && IsTray(hwnd)) ShowWindow(hwnd, SW_HIDE); } catch { } };
        // Taskleiste nur verstecken, solange das Spiel im Vordergrund ist (Windows-Taste, Alt+Tab -> sofort wieder da)
        _fgProc = (_, _, _, _, _, _, _) => { try { UpdateHidden(); } catch (Exception ex) { _log("Taskleiste: " + ex.Message); } };
        _fgHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _fgProc, 0, 0, WINEVENT_OUTOFCONTEXT);
        RecoverAfterCrash();
        _timer = new System.Windows.Forms.Timer { Interval = 1000 };
        _timer.Tick += (_, _) => Evaluate();
        _timer.Start();
        _hideTimer = new System.Windows.Forms.Timer { Interval = 200 };     // Rueckfall, falls ein Ereignis verpasst wird
        _hideTimer.Tick += (_, _) => { UpdateHidden(); if (_hidden) HideTrayWindows(); };
    }

    /// Versteckt/zeigt die Taskleiste je nachdem, ob gerade das Spiel im Vordergrund ist.
    private void UpdateHidden()
    {
        bool hide = Active && _taskbarChanged && _cfg().GamingModeHideTaskbarCompletely && _gameForeground();
        if (hide && !_hidden) { StartHiding(); SaveState(); }
        else if (!hide && _hidden) { ShowTray(); SaveState(); }
    }

    public void Toggle() { _manual = !Active; Evaluate(); }
    public void Reevaluate() => Evaluate();

    private void Evaluate()
    {
        bool game = !Paused && _cfg().AutoGamingMode && _gameRunning();
        if (game != _lastGame) { _lastGame = game; _manual = null; }
        bool want = !Paused && (_manual ?? game);
        if (want == Active)
        {
            // Einstellungen im laufenden Betrieb geaendert
            if (Active)
            {
                if (_cfg().GamingModeHidesTaskbar != _taskbarChanged) { if (_taskbarChanged) RestoreTaskbar(); else HideTaskbar(); }
                UpdateHidden();
            }
            return;
        }
        Active = want;
        if (want)
        {
            if (_cfg().GamingModeHidesTaskbar) HideTaskbar();
            _hideTimer.Start();
            _log("Gaming-Modus an" + (GameName is { } n && _manual is null ? $" (Spiel: {n()})" : ""));
        }
        else { _hideTimer.Stop(); RestoreTaskbar(); _log("Gaming-Modus aus"); }
        _changed(want);
    }

    // ---------------- Auto-Hide ----------------

    private static int GetState()
    {
        var d = new APPBARDATA { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<APPBARDATA>(), hWnd = FindWindow("Shell_TrayWnd", null) };
        return (int)SHAppBarMessage(ABM_GETSTATE, ref d);
    }

    private static void SetState(int state)
    {
        var d = new APPBARDATA { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<APPBARDATA>(), hWnd = FindWindow("Shell_TrayWnd", null), lParam = new IntPtr(state) };
        SHAppBarMessage(ABM_SETSTATE, ref d);
    }

    private void HideTaskbar()
    {
        if (_taskbarChanged) return;
        _originalState = GetState();
        _taskbarChanged = true;
        if ((_originalState & ABS_AUTOHIDE) == 0) SetState(_originalState | ABS_AUTOHIDE);   // volle Hoehe fuer Spiele
        SaveState();
        UpdateHidden();
    }

    private void RestoreTaskbar()
    {
        if (!_taskbarChanged) return;
        ShowTray();
        SetState(_originalState);
        try { File.Delete(_stateFile); } catch { }
        _taskbarChanged = false;
    }

    private void SaveState()
    {
        try { File.WriteAllText(_stateFile, JsonSerializer.Serialize(new SavedState { OriginalState = _originalState, Hidden = _hidden })); } catch { }
    }

    // ---------------- komplett verstecken ----------------

    private static bool IsTray(IntPtr h)
    {
        var sb = new StringBuilder(64);
        GetClassName(h, sb, sb.Capacity);
        var c = sb.ToString();
        return c is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
    }

    private static List<IntPtr> TrayWindows()
    {
        var list = new List<IntPtr>();
        EnumWindows((h, _) => { if (IsTray(h)) list.Add(h); return true; }, IntPtr.Zero);
        return list;
    }

    private static void HideTrayWindows()
    {
        foreach (var h in TrayWindows()) if (IsWindowVisible(h)) ShowWindow(h, SW_HIDE);
    }

    private void StartHiding()
    {
        _hidden = true;
        HideTrayWindows();
        var tray = FindWindow("Shell_TrayWnd", null);
        GetWindowThreadProcessId(tray, out var explorerPid);
        if (_showHook == IntPtr.Zero && explorerPid != 0)
            _showHook = SetWinEventHook(EVENT_OBJECT_SHOW, EVENT_OBJECT_SHOW, IntPtr.Zero, _showProc, explorerPid, 0, WINEVENT_OUTOFCONTEXT);
    }

    private void ShowTray()
    {
        if (!_hidden) return;
        _hidden = false;
        if (_showHook != IntPtr.Zero) { UnhookWinEvent(_showHook); _showHook = IntPtr.Zero; }
        foreach (var h in TrayWindows()) ShowWindow(h, SW_SHOWNA);
    }

    private void RecoverAfterCrash()
    {
        if (!File.Exists(_stateFile)) return;
        try
        {
            var s = JsonSerializer.Deserialize<SavedState>(File.ReadAllText(_stateFile));
            if (s is not null)
            {
                foreach (var h in TrayWindows()) ShowWindow(h, SW_SHOWNA);
                SetState(s.OriginalState);
            }
            File.Delete(_stateFile);
            _log("Taskleisten-Zustand nach unerwartetem Ende wiederhergestellt");
        }
        catch (Exception ex) { _log("Taskleiste wiederherstellen fehlgeschlagen: " + ex.Message); }
    }

    public void Dispose()
    {
        _timer.Dispose();
        _hideTimer.Dispose();
        if (_fgHook != IntPtr.Zero) UnhookWinEvent(_fgHook);
        RestoreTaskbar();
        Active = false;
    }
}
