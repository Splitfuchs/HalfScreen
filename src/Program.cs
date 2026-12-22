using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using static HalfScreen.L;
using static HalfScreen.Native;

namespace HalfScreen;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(true, @"Local\HalfScreen.Singleton", out bool first);
        if (!first)
        {
            // Laeuft schon -> dort die Einstellungen oeffnen (z. B. Startmenue-Eintrag "HalfScreen Einstellungen")
            var h = FindWindow(null, ControlWindowTitle);
            if (h != IntPtr.Zero) PostMessage(h, WM_OPEN_SETTINGS, IntPtr.Zero, IntPtr.Zero);
            return;
        }
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        // Normal in %APPDATA%\HalfScreen; ein vorhandener Ordner %USERPROFILE%\HalfScreen wird weiter benutzt
        string cfgPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "HalfScreen", "config.json");
        if (!File.Exists(cfgPath)) cfgPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HalfScreen", "config.json");
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--config") cfgPath = Path.GetFullPath(args[i + 1]);

        Application.Run(new TrayContext(cfgPath));
    }
}

internal sealed class TrayContext : ApplicationContext
{
    private readonly string _cfgPath;
    private readonly string _logPath;
    private Config _cfg;
    private readonly NotifyIcon _icon;
    private readonly WindowManager _wm;
    private readonly HotkeyManager _hotkeys;
    private readonly CursorLock _cursorLock;
    private readonly GamingMode _gaming;
    private readonly StartMenuMover _startMenu;
    private readonly FileSystemWatcher _watcher;
    private readonly System.Windows.Forms.Timer _reloadTimer;
    private readonly ToolStripMenuItem _settingsItem, _gamingItem, _releaseItem, _pauseItem, _fileItem, _exitItem;
    private readonly Icon _iconOn, _iconOff, _iconGame;
    private SettingsForm? _settings;

    public TrayContext(string cfgPath)
    {
        _cfgPath = cfgPath;
        Directory.CreateDirectory(Path.GetDirectoryName(cfgPath)!);
        _logPath = Path.Combine(Path.GetDirectoryName(cfgPath)!, "halfscreen.log");
        _cfg = SafeLoad() ?? Config.Default();
        L.Set(_cfg.Language);
        if (_cfg.GameMap.Count == 0 && _cfg.ExceptionSet.Count == 0) _cfg.Normalize();

        _iconOn = MakeIcon(Color.FromArgb(0, 191, 255));
        _iconOff = MakeIcon(Color.Gray);
        _iconGame = MakeIcon(Color.FromArgb(0, 230, 118));

        var menu = new ContextMenuStrip();
        _settingsItem = new ToolStripMenuItem("", null, (_, _) => OpenSettings()) { Font = new Font(menu.Font, FontStyle.Bold) };
        menu.Items.Add(_settingsItem);
        _gamingItem = new ToolStripMenuItem("", null, (_, _) => _gaming!.Toggle());
        menu.Items.Add(_gamingItem);
        _releaseItem = new ToolStripMenuItem("", null, (_, _) => { _cursorLock!.ReleaseAll(); Balloon(T("Cursor-Lock aufgehoben.", "Cursor lock released.")); });
        menu.Items.Add(_releaseItem);
        menu.Items.Add(new ToolStripSeparator());
        _pauseItem = new ToolStripMenuItem("", null, (_, _) => TogglePause());
        menu.Items.Add(_pauseItem);
        _fileItem = new ToolStripMenuItem("", null, (_, _) => OpenConfigFile());
        menu.Items.Add(_fileItem);
        menu.Items.Add(new ToolStripSeparator());
        _exitItem = new ToolStripMenuItem("", null, (_, _) => ExitThread());
        menu.Items.Add(_exitItem);
        SetMenuTexts();

        _icon = new NotifyIcon { Icon = _iconOn, Text = T("HalfScreen – aktiv", "HalfScreen – active"), ContextMenuStrip = menu, Visible = true };
        _icon.DoubleClick += (_, _) => OpenSettings();

        _ = new Control().Handle;
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        _wm = new WindowManager(() => _cfg, Log);
        _wm.ScanExistingGames();
        _gaming = new GamingMode(() => _cfg, _wm.HasRunningGame, _wm.IsGameForeground, Path.Combine(Path.GetDirectoryName(cfgPath)!, "taskbar-state.json"), Log, OnGamingChanged);
        _gaming.GameName = _wm.RunningGameName;
        _cursorLock = new CursorLock(h => _wm.GameRuleFor(h)?.CursorLock == true, () => _gaming.Active);
        _startMenu = new StartMenuMover(() => _cfg, Path.GetDirectoryName(cfgPath)!, Log);
        // Ein einzelner Fehler soll nicht das ganze Programm beenden (Zeitgeber/Fensterereignisse)
        Application.ThreadException += (_, e) => Log("Unerwarteter Fehler: " + e.Exception);
        _hotkeys = new HotkeyManager(OnHotkey, Log);
        _hotkeys.Register(_cfg.Hotkeys);
        if (_hotkeys.Failed.Count > 0) Balloon(T("Diese Tastenkürzel sind schon belegt: ", "These hotkeys are already in use: ") + string.Join(", ", _hotkeys.Failed));

        _reloadTimer = new System.Windows.Forms.Timer { Interval = 500 };
        _reloadTimer.Tick += (_, _) => { _reloadTimer.Stop(); Reload(); };
        _watcher = new FileSystemWatcher(Path.GetDirectoryName(cfgPath)!, Path.GetFileName(cfgPath))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
            EnableRaisingEvents = true
        };
        var ui = SynchronizationContext.Current!;
        FileSystemEventHandler onChange = (_, _) => ui.Post(_ => { _reloadTimer.Stop(); _reloadTimer.Start(); }, null);
        _watcher.Changed += onChange; _watcher.Created += onChange;
        _watcher.Renamed += (_, _) => ui.Post(_ => { _reloadTimer.Stop(); _reloadTimer.Start(); }, null);
        Log($"HalfScreen gestartet, Konfiguration {_cfgPath}");
    }

    // ---------------- Tastenkuerzel ----------------

    private void OnHotkey(string action)
    {
        if (action == "OpenSettings") { OpenSettings(); return; }
        if (action.Equals("GamingMode", StringComparison.OrdinalIgnoreCase)) { _gaming.Toggle(); return; }
        var fg = GetForegroundWindow();
        if (fg != IntPtr.Zero) fg = GetAncestor(fg, GA_ROOT);
        GetWindowThreadProcessId(fg, out var pid);
        if (fg == IntPtr.Zero || pid == Environment.ProcessId || !WindowManager.IsCandidateTopLevel(fg)) { Balloon(T("Kein passendes Fenster im Vordergrund.", "No suitable window in the foreground.")); return; }

        string msg = action switch
        {
            "Zone1" => _wm.MoveToZone(fg, 0),
            "Zone2" => _wm.MoveToZone(fg, 1),
            "Zone3" => _wm.ZoneCount(fg) >= 3 ? _wm.MoveToZone(fg, 2) : T("Es sind nur zwei Zonen eingerichtet.", "Only two zones are configured."),
            "ZonePrev" => _wm.MoveToZone(fg, Math.Max(0, _wm.CurrentZone(fg) - 1)),
            "ZoneNext" => _wm.MoveToZone(fg, Math.Min(_wm.ZoneCount(fg) - 1, _wm.CurrentZone(fg) + 1)),
            "Borderless" => _wm.ToggleBorderless(fg),
            "CursorLock" => _cursorLock.Toggle(fg) ? T("Cursor-Lock an: ", "Cursor lock on: ") + _wm.ExeName(fg) + T(" (Alt+Tab gibt die Maus frei)", " (Alt+Tab releases the mouse)")
                                                   : T("Cursor-Lock aus: ", "Cursor lock off: ") + _wm.ExeName(fg),
            _ => ""
        };
        Log("Kuerzel " + action + ": " + msg);
        if (action is "CursorLock" or "Borderless" || (action == "Zone3" && _wm.ZoneCount(fg) < 3)) Balloon(msg);
    }

    private void OnGamingChanged(bool on)
    {
        _gamingItem.Checked = on;
        UpdateIcon();
        Balloon(on ? (_cfg.GamingModeHidesTaskbar ? T("Gaming-Modus an – Taskleiste ausgeblendet.", "Gaming mode on – taskbar hidden.") : T("Gaming-Modus an.", "Gaming mode on."))
                   : T("Gaming-Modus aus – Taskleiste wiederhergestellt.", "Gaming mode off – taskbar restored."));
    }

    // ---------------- Einstellungen ----------------

    private void OpenSettings()
    {
        if (_settings is { IsDisposed: false }) { _settings.Activate(); return; }
        _settings = new SettingsForm(_cfgPath, _cfg, _hotkeys.Failed);
        _settings.FormClosed += (_, _) => { if (_settings?.DialogResult == DialogResult.OK) Reload(); _settings = null; };
        _settings.Show();
        _settings.Activate();
    }

    private Config? SafeLoad()
    {
        try { return Config.Load(_cfgPath); }
        catch (Exception ex)
        {
            Log("Konfiguration fehlerhaft: " + ex.Message);
            _icon?.ShowBalloonTip(5000, "HalfScreen", T("Konfiguration fehlerhaft:\n", "Invalid configuration:\n") + ex.Message, ToolTipIcon.Error);
            return null;
        }
    }

    private void Reload()
    {
        var c = SafeLoad();
        if (c is null) return;
        _cfg = c;
        L.Set(_cfg.Language);
        SetMenuTexts();
        UpdateIcon();
        _hotkeys.Register(_cfg.Hotkeys);
        Log($"Konfiguration geladen: {c.Games.Count} Spiele, {c.Exceptions.Count} Ausnahmen, Zonen {string.Join("/", c.ZoneWidths)}");
        _wm.ClearCaches();
        _wm.ScanExistingGames();
        _gaming.Reevaluate();
        _cursorLock.Refresh();
    }

    private void TogglePause()
    {
        bool p = !_wm.Paused;
        _wm.Paused = p; _cursorLock.Paused = p; _gaming.Paused = p; _startMenu.Paused = p;
        _gaming.Reevaluate();
        _pauseItem.Checked = p;
        UpdateIcon();
    }

    private void UpdateIcon()
    {
        _icon.Icon = _wm.Paused ? _iconOff : _gaming.Active ? _iconGame : _iconOn;
        _icon.Text = _wm.Paused ? T("HalfScreen – pausiert", "HalfScreen – paused") : _gaming.Active ? T("HalfScreen – Gaming-Modus", "HalfScreen – gaming mode") : T("HalfScreen – aktiv", "HalfScreen – active");
    }

    private void SetMenuTexts()
    {
        _settingsItem.Text = T("Einstellungen …", "Settings …");
        _gamingItem.Text = T("Gaming-Modus", "Gaming mode");
        _releaseItem.Text = T("Cursor-Lock für alle Fenster aufheben", "Release cursor lock for all windows");
        _pauseItem.Text = T("Pause", "Pause");
        _fileItem.Text = T("Konfigurationsdatei öffnen", "Open configuration file");
        _exitItem.Text = T("Beenden", "Exit");
    }

    private void OpenConfigFile()
    {
        try { Process.Start(new ProcessStartInfo("notepad.exe", $"\"{_cfgPath}\"") { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "HalfScreen"); }
    }

    private void Balloon(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        _icon.ShowBalloonTip(2500, "HalfScreen", text, ToolTipIcon.None);
    }

    private void Log(string msg)
    {
        if (_cfg is null || !_cfg.Log) return;
        try
        {
            var fi = new FileInfo(_logPath);
            if (fi.Exists && fi.Length > 1_000_000) fi.Delete();
            File.AppendAllText(_logPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {msg}{Environment.NewLine}");
        }
        catch { }
    }

    private static Icon MakeIcon(Color accent)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.None;
            g.Clear(Color.Transparent);
            using var frame = new Pen(Color.White, 2);
            using var fillL = new SolidBrush(Color.FromArgb(120, accent));
            using var fillR = new SolidBrush(accent);
            g.FillRectangle(fillL, 2, 8, 13, 16);
            g.FillRectangle(fillR, 17, 8, 13, 16);
            g.DrawRectangle(frame, 1, 7, 30, 18);
            g.DrawLine(frame, 16, 7, 16, 25);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    protected override void ExitThreadCore()
    {
        _icon.Visible = false;
        _watcher.Dispose();
        _hotkeys.Dispose();
        _cursorLock.Dispose();
        _startMenu.Dispose();
        _gaming.Dispose();          // Taskleiste zuruecksetzen
        _wm.Dispose();
        _icon.Dispose();
        base.ExitThreadCore();
    }
}
