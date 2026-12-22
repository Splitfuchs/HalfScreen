using static HalfScreen.Native;

namespace HalfScreen;

/// Haelt die Maus im Fenster, solange es im Vordergrund ist (ClipCursor). Alt+Tab gibt sie sofort frei.
/// Kein Eingriff in das Spiel: nur die systemweite Maus-Begrenzung wird gesetzt.
internal sealed class CursorLock : IDisposable
{
    private readonly HashSet<IntPtr> _manual = new();
    private readonly Func<IntPtr, bool> _autoLock;       // z. B. Spiele-Regel mit CursorLock
    private readonly Func<bool> _gamingActive;
    private readonly WinEventDelegate _proc;
    private readonly IntPtr _hook;
    private readonly System.Windows.Forms.Timer _timer;
    private bool _clipped;

    public CursorLock(Func<IntPtr, bool> autoLock, Func<bool> gamingActive)
    {
        _autoLock = autoLock; _gamingActive = gamingActive;
        _proc = (_, _, _, _, _, _, _) => { try { Update(); } catch { } };
        _hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT);
        _timer = new System.Windows.Forms.Timer { Interval = 250 };   // Windows hebt ClipCursor gelegentlich auf -> erneuern
        _timer.Tick += (_, _) => Update();                            // laeuft nur, solange die Maus gesperrt ist
        Update();
    }

    private bool _paused;
    public bool Paused { get => _paused; set { _paused = value; Update(); } }
    /// Nach Aenderung der Einstellungen neu beurteilen.
    public void Refresh() => Update();
    public int ManualCount => _manual.Count;

    /// Gibt true zurueck, wenn das Fenster jetzt gesperrt ist.
    public bool Toggle(IntPtr hwnd)
    {
        bool on = _manual.Add(hwnd);
        if (!on) _manual.Remove(hwnd);
        Update();
        return on;
    }

    public void ReleaseAll() { _manual.Clear(); Free(); }

    private void Update()
    {
        _manual.RemoveWhere(h => !IsWindow(h));
        var fg = GetForegroundWindow();
        if (Paused || fg == IntPtr.Zero || !(_manual.Contains(fg) || _autoLock(fg))) { _timer.Stop(); Free(); return; }
        if (!_timer.Enabled) _timer.Start();
        if (IsIconic(fg)) { Free(); return; }      // wird gerade wiederhergestellt -> Zeitgeber sperrt gleich darauf

        // Client-Bereich in Bildschirmkoordinaten (ohne Titelleiste/Rahmen)
        if (!GetClientRect(fg, out var c)) { Free(); return; }
        var p = new POINT { X = 0, Y = 0 };
        ClientToScreen(fg, ref p);
        var r = new RECT(p.X, p.Y, p.X + c.Width, p.Y + c.Height);
        if (r.Width < 100 || r.Height < 100) { Free(); return; }

        // Im Gaming-Modus blendet die unterste Bildschirmzeile die Taskleiste ein -> eine Zeile Abstand
        if (_gamingActive() && TryGetMonitor(fg, out var mon, out _) && r.Bottom >= mon.Bottom) r.Bottom = mon.Bottom - 1;

        if (GetClipCursor(out var cur) && cur.Left == r.Left && cur.Top == r.Top && cur.Right == r.Right && cur.Bottom == r.Bottom) { _clipped = true; return; }
        ClipCursor(ref r);
        _clipped = true;
    }

    private void Free()
    {
        if (!_clipped) return;
        ClipCursorFree(IntPtr.Zero);
        _clipped = false;
    }

    public void Dispose()
    {
        _timer.Dispose();
        if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
        _manual.Clear();
        Free();
    }
}
