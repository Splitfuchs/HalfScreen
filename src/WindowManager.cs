using System.Text;
using static HalfScreen.Native;

namespace HalfScreen;

/// Beobachtet Fenster nur ueber SetWinEventHook (WINEVENT_OUTOFCONTEXT, keine DLL-Injektion)
/// und verschiebt sie mit SetWindowPlacement/SetWindowPos.
internal sealed class WindowManager : IDisposable
{
    private sealed class HalfState { public RECT Original; public RECT Applied; }
    /// Maximiert gebliebenes Fenster, das auf eine Zone verkleinert wurde.
    private sealed class ZoomState { public int Zone; public RECT Overhang; public readonly Queue<DateTime> Applies = new(); }
    /// Von Hand randlos geschaltetes Fenster (Original zum Zuruecksetzen).
    private sealed class BorderlessState { public long Style; public long ExStyle; public RECT Rect; }

    private readonly Dictionary<IntPtr, ZoomState> _zoom = new();
    private readonly HashSet<IntPtr> _legacy = new();       // Fenster, die sich wehren -> alter Weg (wiederherstellen + verschieben)
    /// Nachkontrolle: Chromium-Programme (Chrome, Discord, Steam ...) ignorieren Groessenaenderungen,
    /// solange sie maximiert sind -> kurz danach pruefen und bei Bedarf den alten Weg nehmen.
    private readonly Dictionary<IntPtr, (RECT Target, DateTime At)> _verify = new();
    private readonly HashSet<string> _legacyExe = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<IntPtr, BorderlessState> _borderless = new();
    private readonly Dictionary<IntPtr, int> _gameZoneOverride = new();     // per Tastenkuerzel verschobene Spiele
    private readonly GameDetector _detector;
    private readonly Dictionary<string, GameRule> _autoRules = new(StringComparer.OrdinalIgnoreCase);

    private readonly Func<Config> _cfg;
    private readonly Action<string> _log;
    private readonly WinEventDelegate _proc;                 // Referenz halten, sonst raeumt der GC den Callback ab
    private readonly List<IntPtr> _hooks = new();
    private readonly Dictionary<IntPtr, HalfState> _halfStates = new();
    private readonly HashSet<IntPtr> _pendingMax = new();
    private readonly HashSet<IntPtr> _pendingGame = new();
    private readonly Dictionary<IntPtr, Queue<DateTime>> _gameApplies = new();
    private readonly Dictionary<uint, (string Name, long Until)> _exeCache = new();
    private readonly SynchronizationContext _ui;
    private readonly System.Windows.Forms.Timer _gameTimer;
    private readonly System.Windows.Forms.Timer _verifyTimer;

    public bool Paused { get; set; }

    public WindowManager(Func<Config> cfg, Action<string> log)
    {
        _cfg = cfg; _log = log;
        _detector = new GameDetector(cfg);
        _ui = SynchronizationContext.Current ?? throw new InvalidOperationException("Kein UI-Kontext");
        _proc = OnWinEvent;
        const uint flags = WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS;
        foreach (var ev in new[] { EVENT_SYSTEM_FOREGROUND, EVENT_OBJECT_SHOW, EVENT_OBJECT_LOCATIONCHANGE })
        {
            var h = SetWinEventHook(ev, ev, IntPtr.Zero, _proc, 0, 0, flags);
            if (h == IntPtr.Zero) _log($"SetWinEventHook {ev:X} fehlgeschlagen");
            else _hooks.Add(h);
        }
        // Beide Zeitgeber laufen nur bei Bedarf (QueueGame / HandleZoomed starten sie)
        _gameTimer = new System.Windows.Forms.Timer { Interval = 40 };
        _gameTimer.Tick += (_, _) => { _gameTimer.Stop(); _lastGameRun = Environment.TickCount64; ProcessPendingGames(); };
        _verifyTimer = new System.Windows.Forms.Timer { Interval = 40 };
        _verifyTimer.Tick += (_, _) => { VerifyZoomed(); if (_verify.Count == 0) _verifyTimer.Stop(); };
    }

    private long _lastGameRun;
    private readonly Dictionary<IntPtr, int> _gameRetries = new();

    /// Spielfenster vormerken: nach 40 ms bearbeiten, bei Dauerfeuer hoechstens alle 300 ms.
    private void QueueGame(IntPtr hwnd)
    {
        _pendingGame.Add(hwnd);
        if (_gameTimer.Enabled) return;
        long since = Environment.TickCount64 - _lastGameRun;
        _gameTimer.Interval = since >= 300 ? 40 : (int)Math.Max(40, 300 - since);
        _gameTimer.Start();
    }

    /// Spiel hat sich beim Start gewehrt: spaeter noch einmal versuchen (hoechstens 3-mal), statt aufzugeben.
    private void RetryGameLater(IntPtr hwnd)
    {
        int n = _gameRetries.TryGetValue(hwnd, out var c) ? c : 0;
        if (n >= 3) return;
        _gameRetries[hwnd] = n + 1;
        var t = new System.Windows.Forms.Timer { Interval = 11000 };
        t.Tick += (_, _) => { t.Dispose(); if (IsWindow(hwnd)) QueueGame(hwnd); };
        t.Start();
    }

    /// Nach Aenderung der Einstellungen sofort neu beurteilen.
    public void ClearCaches() { _exeCache.Clear(); _detector.Clear(); }

    public void ScanExistingGames()
    {
        EnumWindows((h, _) => { if (IsCandidateTopLevel(h) && GameRuleFor(h) != null) QueueGame(h); return true; }, IntPtr.Zero);
    }

    /// Laeuft gerade ein sichtbares Spielfenster aus der Liste? (nur Regeln "Randlos fuellen", nicht z. B. der LoL-Client)
    public bool HasRunningGame() => RunningGameName() is not null;

    /// Ist gerade ein Spielfenster ("Randlos fuellen") im Vordergrund?
    public bool IsGameForeground()
    {
        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        fg = GetAncestor(fg, GA_ROOT);
        return GameRuleFor(fg, out var auto) is { } r && !r.Mode.Equals("center", StringComparison.OrdinalIgnoreCase) && (!auto || AutoGameWindowOk(fg));
    }

    /// Programmname des ersten laufenden Spielfensters (oder null).
    public string? RunningGameName()
    {
        string? found = null;
        EnumWindows((h, _) =>
        {
            if (IsCandidateTopLevel(h) && !IsIconic(h) && GetWindow(h, GW_OWNER) == IntPtr.Zero
                && GameRuleFor(h, out var auto) is { } r && !r.Mode.Equals("center", StringComparison.OrdinalIgnoreCase)
                && (!auto || AutoGameWindowOk(h))) { found = ExeName(h) + (auto ? " (automatisch erkannt)" : ""); return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// Regel aus der Liste oder - bei automatisch erkannten Spielen - eine Standardregel (randlos, rechte Zone).
    public GameRule? GameRuleFor(IntPtr hwnd) => GameRuleFor(hwnd, out _);

    public GameRule? GameRuleFor(IntPtr hwnd, out bool auto)
    {
        auto = false;
        var exe = ExeName(hwnd);
        if (exe.Length == 0) return null;
        if (_cfg().GameMap.TryGetValue(exe, out var r)) return r;
        GetWindowThreadProcessId(hwnd, out var pid);
        if (!_detector.IsGame(pid, exe)) return null;
        auto = true;
        if (!_autoRules.TryGetValue(exe, out var ar)) _autoRules[exe] = ar = new GameRule { Exe = exe, Mode = "fill", Zone = 0 };
        return ar;
    }

    /// Automatisch erkannte Spiele nur anfassen, wenn sie im Fenstermodus laufen:
    /// hoechstens so breit wie die Zone (+ Rahmen) und mindestens 960x540. Vollbild ueber den Monitor bleibt in Ruhe.
    private bool AutoGameWindowOk(IntPtr hwnd)
    {
        if (!TryGetMonitor(hwnd, out var mon, out _) || !GetWindowRect(hwnd, out var r)) return false;
        var zones = Zones.For(mon, _cfg());
        int maxW = zones.Max(z => z.Width) + 40;
        return r.Width >= 800 && r.Height >= 450 && r.Width <= maxW;
    }

    private void OnWinEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (Paused || hwnd == IntPtr.Zero || idObject != OBJID_WINDOW || idChild != 0) return;
        try
        {
            if (GetAncestor(hwnd, GA_ROOT) != hwnd) return;
            var cfg = _cfg();

            if (GameRuleFor(hwnd) is not null) { QueueGame(hwnd); return; }
            if (_borderless.ContainsKey(hwnd)) return;          // von Hand randlos -> nicht anfassen

            if (!cfg.MaximizeToHalf) return;
            if (IsZoomed(hwnd))
            {
                // Chromium/Electron (Chrome, Discord, Steam-Browser ...) ignoriert Groessenaenderungen im maximierten Zustand
                bool needsLegacy = _legacy.Contains(hwnd) || _legacyExe.Contains(ExeName(hwnd)) || ClassName(hwnd) == "Chrome_WidgetWin_1";
                if (cfg.KeepMaximized && !needsLegacy) HandleZoomed(hwnd);   // sofort, ohne Umweg ueber die Warteschlange
                else if (_pendingMax.Add(hwnd)) _ui.Post(_ => HandleMaximized(hwnd), null);
            }
            else if (_zoom.Count > 0)
            {
                _zoom.Remove(hwnd);   // wiederhergestellt/minimiert -> beim naechsten Maximieren neu entscheiden
            }
        }
        catch (Exception ex) { _log("Event-Fehler: " + ex.Message); }
    }

    // ---------------- Maximieren -> Zone (Fenster bleibt maximiert) ----------------

    private bool Eligible(IntPtr hwnd, out string exe, out RECT mon, out RECT work, out List<RECT> zones)
    {
        exe = ""; mon = work = default; zones = new();
        if (!IsCandidateTopLevel(hwnd)) return false;
        var cfg = _cfg();
        exe = ExeName(hwnd);
        if (exe.Length > 0 && (cfg.ExceptionSet.Contains(exe) || GameRuleFor(hwnd) is not null)) return false;
        if (!TryGetMonitor(hwnd, out mon, out work) || mon.Width < cfg.MinMonitorWidth) return false;
        zones = Zones.For(mon, cfg);
        return zones.Count >= 2;
    }

    private RECT NormalRectOnScreen(IntPtr hwnd, RECT mon, RECT work)
    {
        var wp = new WINDOWPLACEMENT { length = System.Runtime.InteropServices.Marshal.SizeOf<WINDOWPLACEMENT>() };
        GetWindowPlacement(hwnd, ref wp);
        bool tool = (ExStyle(hwnd) & WS_EX_TOOLWINDOW) != 0;
        return tool ? wp.rcNormalPosition : Offset(wp.rcNormalPosition, work.Left - mon.Left, work.Top - mon.Top);
    }

    /// Das Fenster bleibt im Zustand "maximiert", nur sein Rechteck wird auf die Zone gesetzt.
    /// Dadurch entfaellt die Wiederherstellen-Animation; "Wiederherstellen" bringt die alte Groesse zurueck.
    private void HandleZoomed(IntPtr hwnd, int? forceZone = null)
    {
        if (!Eligible(hwnd, out var exe, out var mon, out var work, out var zones)) return;
        if (!GetWindowRect(hwnd, out var cur)) return;

        if (!_zoom.TryGetValue(hwnd, out var st))
        {
            var normal = NormalRectOnScreen(hwnd, mon, work);
            // Ueberstand, den Windows beim Maximieren nutzt (Rahmen liegt ausserhalb des sichtbaren Bereichs).
            // Oben gemessen, gilt links/rechts genauso - auch wenn das Fenster schon in einer anderen Zone liegt.
            int frame = Math.Max(0, work.Top - cur.Top);
            st = new ZoomState
            {
                Zone = Zones.IndexAt(zones, normal.Left + normal.Width / 2),
                Overhang = new RECT(frame, frame, frame, Math.Max(frame, cur.Bottom - work.Bottom))
            };
            _zoom[hwnd] = st;
        }
        if (forceZone is int fz) st.Zone = fz;
        st.Zone = Math.Clamp(st.Zone, 0, zones.Count - 1);

        var z = Zones.InWork(zones[st.Zone], work);
        var o = st.Overhang;
        var target = new RECT(z.Left - o.Left, z.Top - o.Top, z.Right + o.Right, z.Bottom + o.Bottom);
        if (Near(cur, target, 1)) return;

        // Wehrt sich das Programm (springt staendig zurueck), fuer dieses Fenster den alten Weg nehmen
        var now = DateTime.Now;
        while (st.Applies.Count > 0 && (now - st.Applies.Peek()).TotalSeconds > 3) st.Applies.Dequeue();
        if (st.Applies.Count >= 4)
        {
            _legacy.Add(hwnd); _zoom.Remove(hwnd);
            _log($"{exe}: bleibt nicht in der Zone, nutze Wiederherstellen-Methode");
            if (_pendingMax.Add(hwnd)) _ui.Post(_ => HandleMaximized(hwnd), null);
            return;
        }
        st.Applies.Enqueue(now);

        SetWindowPos(hwnd, IntPtr.Zero, target.Left, target.Top, target.Width, target.Height,
                     SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_ASYNCWINDOWPOS);
        _verify[hwnd] = (target, now);
        _verifyTimer.Start();
        _log($"{exe}: maximiert -> Zone {st.Zone + 1} {target}");
        if (_zoom.Count > 50) Cleanup();
    }

    private void VerifyZoomed()
    {
        if (_verify.Count == 0) return;
        var now = DateTime.Now;
        foreach (var (hwnd, v) in _verify.ToList())
        {
            if ((now - v.At).TotalMilliseconds < 120) continue;
            _verify.Remove(hwnd);
            if (Paused || !IsWindow(hwnd) || !IsZoomed(hwnd) || !GetWindowRect(hwnd, out var cur)) continue;
            if (Near(cur, v.Target, 2)) continue;
            int? zone = _zoom.TryGetValue(hwnd, out var st) ? st.Zone : null;
            _legacy.Add(hwnd); _zoom.Remove(hwnd);
            var exeName = ExeName(hwnd);
            if (exeName.Length > 0) _legacyExe.Add(exeName);
            _log($"{exeName}: ignoriert Groesse im maximierten Zustand ({cur}), nutze Wiederherstellen-Methode");
            if (_pendingMax.Add(hwnd)) HandleMaximized(hwnd, zone);
        }
    }

    // ---------------- Alter Weg: wiederherstellen und verschieben ----------------

    private void HandleMaximized(IntPtr hwnd, int? forceZone = null)
    {
        _pendingMax.Remove(hwnd);
        if (Paused || !IsWindow(hwnd) || !IsZoomed(hwnd)) return;
        if (!Eligible(hwnd, out var exe, out var mon, out var work, out var zones)) return;

        int dx = work.Left - mon.Left, dy = work.Top - mon.Top;
        bool tool = (ExStyle(hwnd) & WS_EX_TOOLWINDOW) != 0;
        var normal = NormalRectOnScreen(hwnd, mon, work);

        // Zweites Maximieren eines Fensters, das wir in eine Zone gelegt haben -> alte Groesse zurueck
        if (forceZone is null && _halfStates.TryGetValue(hwnd, out var st) && Near(normal, st.Applied, 24))
        {
            _halfStates.Remove(hwnd);
            Restore(hwnd, st.Original, dx, dy, tool);
            _log($"{exe}: zurueck auf {st.Original}");
            return;
        }

        int zi = forceZone ?? Zones.IndexAt(zones, normal.Left + normal.Width / 2);
        var target = Zones.InWork(zones[Math.Clamp(zi, 0, zones.Count - 1)], work);
        Restore(hwnd, target, dx, dy, tool);
        var applied = PlaceVisible(hwnd, target);
        _halfStates[hwnd] = new HalfState { Original = normal, Applied = applied };
        _log($"{exe}: maximiert -> Zone {zi + 1} {applied}, alt {normal}");
        Cleanup();
    }

    /// Legt ein normales Fenster so, dass seine sichtbare Kante genau auf dem Ziel liegt (unsichtbare Raender ausgeglichen).
    private static RECT PlaceVisible(IntPtr hwnd, RECT target)
    {
        var m = InvisibleMargins(hwnd);
        var outer = new RECT(target.Left - m.Left, target.Top - m.Top, target.Right + m.Right, target.Bottom + m.Bottom);
        SetWindowPos(hwnd, IntPtr.Zero, outer.Left, outer.Top, outer.Width, outer.Height, SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        GetWindowRect(hwnd, out var applied);
        return applied;
    }

    private static void Restore(IntPtr hwnd, RECT screenRect, int dx, int dy, bool tool)
    {
        var wp = new WINDOWPLACEMENT { length = System.Runtime.InteropServices.Marshal.SizeOf<WINDOWPLACEMENT>() };
        GetWindowPlacement(hwnd, ref wp);
        wp.flags = 0;
        wp.showCmd = GetForegroundWindow() == hwnd ? SW_RESTORE : SW_SHOWNOACTIVATE;
        wp.rcNormalPosition = tool ? screenRect : Offset(screenRect, -dx, -dy);
        SetWindowPlacement(hwnd, ref wp);
    }

    // ---------------- Aktionen fuer Tastenkuerzel ----------------

    /// Zone (0-basiert), in der das Fenster gerade liegt.
    public int CurrentZone(IntPtr hwnd)
    {
        if (!TryGetMonitor(hwnd, out var mon, out _)) return 0;
        var zones = Zones.For(mon, _cfg());
        if (_zoom.TryGetValue(hwnd, out var st)) return Math.Clamp(st.Zone, 0, zones.Count - 1);
        if (_gameZoneOverride.TryGetValue(hwnd, out var gz)) return Math.Clamp(gz, 0, zones.Count - 1);
        GetWindowRect(hwnd, out var r);
        return Zones.IndexAt(zones, r.Left + r.Width / 2);
    }

    public int ZoneCount(IntPtr hwnd) => TryGetMonitor(hwnd, out var mon, out _) ? Zones.For(mon, _cfg()).Count : 0;

    /// Aktives Fenster in Zone (0-basiert) legen. Gibt eine Meldung zurueck.
    public string MoveToZone(IntPtr hwnd, int zone)
    {
        if (!IsWindow(hwnd) || !TryGetMonitor(hwnd, out var mon, out var work)) return L.T("Kein Fenster", "No window");
        var cfg = _cfg();
        var zones = Zones.For(mon, cfg);
        zone = Math.Clamp(zone, 0, zones.Count - 1);
        var exe = ExeName(hwnd);

        // Spiel (Regel) oder von Hand randlos: randlos in die neue Zone
        if (GameRuleFor(hwnd) is not null) { _gameZoneOverride[hwnd] = zone; ApplyGame(hwnd, force: true); return $"{exe} → Zone {zone + 1}"; }
        if (_borderless.ContainsKey(hwnd)) { SetBorderlessRect(hwnd, zones[zone], work, cfg); return $"{exe} ({L.T("randlos", "borderless")}) → Zone {zone + 1}"; }

        if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);
        if (IsZoomed(hwnd))
        {
            bool legacy = _legacy.Contains(hwnd) || _legacyExe.Contains(exe) || ClassName(hwnd) == "Chrome_WidgetWin_1" || !cfg.KeepMaximized;
            if (!legacy) { HandleZoomed(hwnd, zone); return $"{exe} → Zone {zone + 1}"; }
            if (!TryGetMonitor(hwnd, out mon, out work)) return "";
            Restore(hwnd, Zones.InWork(zones[zone], work), work.Left - mon.Left, work.Top - mon.Top, (ExStyle(hwnd) & WS_EX_TOOLWINDOW) != 0);
        }
        // Normales Fenster: Zone lueckenlos fuellen (wie Einrasten)
        var applied = PlaceVisible(hwnd, Zones.InWork(zones[zone], work));
        _log($"{exe}: per Kuerzel -> Zone {zone + 1} {applied}");
        return $"{exe} → Zone {zone + 1}";
    }

    /// Randlos (Zone fuellen) bzw. Originalrahmen zurueck.
    public string ToggleBorderless(IntPtr hwnd)
    {
        if (!IsWindow(hwnd) || !TryGetMonitor(hwnd, out var mon, out var work)) return L.T("Kein Fenster", "No window");
        var exe = ExeName(hwnd);
        if (_borderless.TryGetValue(hwnd, out var b))
        {
            _borderless.Remove(hwnd);
            SetWindowLongPtr(hwnd, GWL_STYLE, new IntPtr(b.Style));
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(b.ExStyle));
            SetWindowPos(hwnd, IntPtr.Zero, b.Rect.Left, b.Rect.Top, b.Rect.Width, b.Rect.Height, SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED | SWP_NOOWNERZORDER);
            return $"{exe}: {L.T("Rahmen wiederhergestellt", "frame restored")}";
        }
        int zone = CurrentZone(hwnd);
        if (IsZoomed(hwnd)) { _zoom.Remove(hwnd); ShowWindow(hwnd, SW_RESTORE); }
        GetWindowRect(hwnd, out var rect);
        _borderless[hwnd] = new BorderlessState { Style = Style(hwnd), ExStyle = ExStyle(hwnd), Rect = rect };
        var zones = Zones.For(mon, _cfg());
        StripFrame(hwnd);
        SetBorderlessRect(hwnd, zones[Math.Clamp(zone, 0, zones.Count - 1)], work, _cfg());
        return $"{exe}: {L.T("randlos in Zone", "borderless in zone")} {zone + 1}";
    }

    private static void StripFrame(IntPtr hwnd)
    {
        long style = Style(hwnd);
        SetWindowLongPtr(hwnd, GWL_STYLE, new IntPtr(style & ~(WS_CAPTION | WS_THICKFRAME | WS_SYSMENU | WS_MINIMIZEBOX | WS_MAXIMIZEBOX)));
        long ex = ExStyle(hwnd);
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex & ~(WS_EX_DLGMODALFRAME | WS_EX_WINDOWEDGE | WS_EX_CLIENTEDGE | WS_EX_STATICEDGE)));
    }

    private static void SetBorderlessRect(IntPtr hwnd, RECT zone, RECT work, Config cfg)
    {
        var t = cfg.GameFullHeight ? zone : Zones.InWork(zone, work);
        SetWindowPos(hwnd, IntPtr.Zero, t.Left, t.Top, t.Width, t.Height, SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED | SWP_NOOWNERZORDER);
    }

    // ---------------- Spiele -> ihre Zone ----------------

    private void ProcessPendingGames()
    {
        if (_pendingGame.Count == 0) return;
        var list = _pendingGame.ToArray();
        _pendingGame.Clear();
        foreach (var h in list)
        {
            try { ApplyGame(h); } catch (Exception ex) { _log("Spiel-Fehler: " + ex.Message); }
        }
    }

    private void ApplyGame(IntPtr hwnd, bool force = false)
    {
        if (Paused || !IsWindow(hwnd) || !IsCandidateTopLevel(hwnd) || IsIconic(hwnd)) return;
        if (GetWindow(hwnd, GW_OWNER) != IntPtr.Zero) return;           // keine Dialoge/Popups
        var rule = GameRuleFor(hwnd, out bool auto);
        if (rule is null) return;
        if (auto && !force && !AutoGameWindowOk(hwnd)) return;          // Vollbild/kleine Fenster automatisch erkannter Spiele nicht anfassen
        var cfg = _cfg();
        if (!TryGetMonitor(hwnd, out var mon, out var work) || mon.Width < cfg.MinMonitorWidth) return;
        GetWindowRect(hwnd, out var cur);
        if (cur.Width < 400 || cur.Height < 300) return;                // Splash/Mini-Fenster ignorieren

        var zones = Zones.For(mon, cfg);
        int zi = _gameZoneOverride.TryGetValue(hwnd, out var oz) ? Math.Clamp(oz, 0, zones.Count - 1) : Zones.RuleIndex(zones, rule.Zone);
        var zone = zones[zi];
        bool fill = !rule.Mode.Equals("center", StringComparison.OrdinalIgnoreCase);
        RECT target;
        long style = Style(hwnd);
        if (fill)
        {
            target = cfg.GameFullHeight ? zone : Zones.InWork(zone, work);   // z. B. 2560,0 2560x1440
            bool hasFrame = (style & (WS_CAPTION | WS_THICKFRAME)) != 0;
            if (!force && !hasFrame && !IsZoomed(hwnd) && Near(cur, target, 0) && TopmostOk(hwnd, cfg)) return;
            if (!force && !TooOften(hwnd)) { RetryGameLater(hwnd); return; }
            if (IsZoomed(hwnd)) ShowWindow(hwnd, SW_SHOWNOACTIVATE);
            if (hasFrame) StripFrame(hwnd);
            var after = cfg.GameTopmost ? HWND_TOPMOST : IntPtr.Zero;
            uint f = SWP_NOACTIVATE | SWP_FRAMECHANGED | SWP_NOOWNERZORDER | (cfg.GameTopmost ? 0 : SWP_NOZORDER);
            SetWindowPos(hwnd, after, target.Left, target.Top, target.Width, target.Height, f);
        }
        else
        {
            var area = Zones.InWork(zone, work);
            int w = Math.Min(cur.Width, area.Width), h = Math.Min(cur.Height, area.Height);
            target = new RECT(area.Left + (area.Width - w) / 2, area.Top + (area.Height - h) / 2, 0, 0);
            target.Right = target.Left + w; target.Bottom = target.Top + h;
            if (!force && Near(cur, target, 4)) return;
            if (!force && !TooOften(hwnd)) { RetryGameLater(hwnd); return; }
            SetWindowPos(hwnd, IntPtr.Zero, target.Left, target.Top, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        }
        _log($"{ExeName(hwnd)}: Spielregel '{rule.Mode}'{(auto ? " (automatisch erkannt)" : "")} -> Zone {zi + 1} {target}");
    }

    private static bool TopmostOk(IntPtr hwnd, Config cfg)
    {
        const long WS_EX_TOPMOST = 0x8;
        return !cfg.GameTopmost || (ExStyle(hwnd) & WS_EX_TOPMOST) != 0;
    }

    /// Schutz gegen Endlosschleifen, falls ein Spiel sich selbst immer wieder zurueckschiebt.
    private bool TooOften(IntPtr hwnd)
    {
        if (!_gameApplies.TryGetValue(hwnd, out var q)) _gameApplies[hwnd] = q = new Queue<DateTime>();
        var now = DateTime.Now;
        while (q.Count > 0 && (now - q.Peek()).TotalSeconds > 10) q.Dequeue();
        if (q.Count >= 8) { if (q.Count == 8) { _log($"{ExeName(hwnd)}: Spiel wehrt sich, pausiere Regel kurz"); q.Enqueue(now); } return false; }
        q.Enqueue(now);
        return true;
    }

    // ---------------- Hilfsfunktionen ----------------

    public static bool IsCandidateTopLevel(IntPtr h)
    {
        if (!IsWindowVisible(h)) return false;
        if ((Style(h) & WS_CHILD) != 0) return false;
        if ((ExStyle(h) & WS_EX_TOOLWINDOW) != 0) return false;
        var cls = ClassName(h);
        return cls is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "NotifyIconOverflowWindow" or "Windows.UI.Core.CoreWindow");
    }

    public string ExeName(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0) return "";
        // Kurz merken: Windows vergibt Prozessnummern neu, sonst traegt ein neues Spiel den Namen eines alten Programms
        long now = Environment.TickCount64;
        if (_exeCache.TryGetValue(pid, out var hit) && now < hit.Until) return hit.Name;
        if (_exeCache.Count > 300) _exeCache.Clear();
        string name = "";
        var hp = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hp != IntPtr.Zero)
        {
            var sb = new StringBuilder(1024); int size = sb.Capacity;
            if (QueryFullProcessImageName(hp, 0, sb, ref size)) name = Path.GetFileName(sb.ToString());
            CloseHandle(hp);
        }
        if (name.Length == 0)
        {
            // Geschuetzte Prozesse (z. B. Spiele unter Riot Vanguard) verweigern OpenProcess.
            // Den Namen gibt es trotzdem aus der Prozessliste des Systems - ohne Zugriff auf den Prozess selbst.
            try { using var p = System.Diagnostics.Process.GetProcessById((int)pid); name = p.ProcessName + ".exe"; } catch { }
        }
        _exeCache[pid] = (name, now + (name.Length > 0 ? 20_000 : 1_000));
        return name;
    }

    private void Cleanup()
    {
        foreach (var h in _halfStates.Keys.Where(h => !IsWindow(h)).ToList()) _halfStates.Remove(h);
        foreach (var h in _zoom.Keys.Where(h => !IsWindow(h)).ToList()) _zoom.Remove(h);
        foreach (var h in _borderless.Keys.Where(h => !IsWindow(h)).ToList()) _borderless.Remove(h);
        foreach (var h in _gameZoneOverride.Keys.Where(h => !IsWindow(h)).ToList()) _gameZoneOverride.Remove(h);
        _legacy.RemoveWhere(h => !IsWindow(h));
        foreach (var h in _gameApplies.Keys.Where(h => !IsWindow(h)).ToList()) _gameApplies.Remove(h);
        foreach (var h in _gameRetries.Keys.Where(h => !IsWindow(h)).ToList()) _gameRetries.Remove(h);
    }

    private static RECT Offset(RECT r, int dx, int dy) => new(r.Left + dx, r.Top + dy, r.Right + dx, r.Bottom + dy);
    private static bool Near(RECT a, RECT b, int tol) =>
        Math.Abs(a.Left - b.Left) <= tol && Math.Abs(a.Top - b.Top) <= tol && Math.Abs(a.Right - b.Right) <= tol && Math.Abs(a.Bottom - b.Bottom) <= tol;

    public void Dispose()
    {
        _gameTimer.Dispose();
        _verifyTimer.Dispose();
        foreach (var h in _hooks) UnhookWinEvent(h);
        _hooks.Clear();
    }
}
