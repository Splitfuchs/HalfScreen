using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using static HalfScreen.L;

namespace HalfScreen;

/// Einstellungsfenster: Schalter, Zonen, Spiele-Regeln, Ausnahmen, Tastenkuerzel. Speichert in config.json.
internal sealed class SettingsForm : Form
{
    private readonly string _path;
    private readonly Config _cfg;
    private readonly IReadOnlyList<string> _failedHotkeys;

    private CheckBox _startMenu = null!, _autostart = null!;
    private CheckBox _maxToZone = null!, _keepMax = null!, _fullHeight = null!, _topmost = null!, _autoGaming = null!, _hideTaskbar = null!, _log = null!, _autoDetect = null!, _hideCompletely = null!;
    private TextBox _zones = null!, _exceptions = null!, _neverGames = null!;
    private NumericUpDown _minWidth = null!;
    private DataGridView _games = null!, _hotkeys = null!;
    private ComboBox _procs = null!, _language = null!;

    private static readonly string[] LanguageValues = { "auto", "de", "en" };
    private readonly string[] _zoneChoices = { T("Rechts (letzte)", "Right (last)"), "1", "2", "3", "4" };
    private readonly string[] _modeChoices = { T("Randlos füllen", "Fill borderless"), T("Nur zentrieren", "Center only") };

    /// Vorlagen, berechnet fuer den breitesten angeschlossenen Monitor.
    private static (string Label, string Value)[] Presets()
    {
        int w = Screen.AllScreens.Max(s => s.Bounds.Width);
        int quarter = w / 4, third = w / 3, twoThirds = w * 2 / 3;
        return new[]
        {
            (T("Zwei gleiche Hälften (automatisch)", "Two equal halves (automatic)"), ""),
            (T($"Mitte groß ({quarter} | {w - 2 * quarter} | {quarter})", $"Large center ({quarter} | {w - 2 * quarter} | {quarter})"), $"{quarter}, {w - 2 * quarter}, {quarter}"),
            (T($"Groß + Seitenleiste ({twoThirds} | {w - twoThirds})", $"Large + sidebar ({twoThirds} | {w - twoThirds})"), $"{twoThirds}, {w - twoThirds}"),
            (T($"Drittel ({third} | {w - 2 * third} | {third})", $"Thirds ({third} | {w - 2 * third} | {third})"), $"{third}, {w - 2 * third}, {third}"),
        };
    }

    public SettingsForm(string path, Config current, IReadOnlyList<string> failedHotkeys)
    {
        _path = path; _cfg = current.Clone(); _failedHotkeys = failedHotkeys;
        Text = T("HalfScreen – Einstellungen", "HalfScreen – Settings");
        Font = new Font("Segoe UI", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(800, Math.Min(810, Screen.PrimaryScreen!.WorkingArea.Height - 80));
        MinimumSize = new Size(640, 480);

        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(BuildGeneral());
        tabs.TabPages.Add(BuildGames());
        tabs.TabPages.Add(BuildExceptions());
        tabs.TabPages.Add(BuildHotkeys());

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 46, Padding = new Padding(8) };
        var save = new Button { Text = T("Speichern", "Save"), AutoSize = true };
        var cancel = new Button { Text = T("Abbrechen", "Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel };
        var file = new Button { Text = T("Datei öffnen", "Open file"), AutoSize = true };
        save.Click += (_, _) => Save();
        cancel.Click += (_, _) => Close();
        file.Click += (_, _) => Process.Start(new ProcessStartInfo("notepad.exe", $"\"{_path}\"") { UseShellExecute = true });
        bottom.Controls.AddRange(new Control[] { save, cancel, file });
        AcceptButton = save; CancelButton = cancel;

        Controls.Add(tabs);
        Controls.Add(bottom);
    }

    private TabPage BuildGeneral()
    {
        var p = new TabPage(T("Allgemein", "General")) { Padding = new Padding(12) };
        var f = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        CheckBox Cb(string t, bool v) { var c = new CheckBox { Text = t, Checked = v, AutoSize = true, Margin = new Padding(3, 3, 3, 3) }; f.Controls.Add(c); return c; }
        void Head(string t) => f.Controls.Add(new Label { Text = t, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 10, 3, 3) });
        FlowLayoutPanel Row(params Control[] c) { var r = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) }; r.Controls.AddRange(c); f.Controls.Add(r); return r; }
        static Label Txt(string t) => new() { Text = t, AutoSize = true, Margin = new Padding(3, 7, 3, 3) };

        Head(T("Fenster", "Windows"));
        _maxToZone = Cb(T("Maximieren füllt nur die Zone, in der das Fenster liegt", "Maximizing only fills the zone the window is in"), _cfg.MaximizeToHalf);
        _keepMax = Cb(T("Ohne Animation maximieren (Fenster bleibt maximiert, „Wiederherstellen“ = alte Größe)", "Maximize without animation (window stays maximized, “Restore” brings back the old size)"), _cfg.KeepMaximized);
        _startMenu = Cb(T("Startmenü in der Zone öffnen, in der gerade die Maus ist (braucht Open-Shell)", "Open the start menu in the zone the mouse is in (requires Open-Shell)"), _cfg.StartMenuFollowsMouse);

        Head(T("Spiele", "Games"));
        _autoDetect = Cb(T("Spiele automatisch erkennen (Steam, Epic, Riot, Xbox …) – nur im Fenstermodus", "Detect games automatically (Steam, Epic, Riot, Xbox …) – windowed mode only"), _cfg.AutoDetectGames);
        _fullHeight = Cb(T("Randlose Spiele über die volle Monitorhöhe (sonst nur bis zur Taskleiste)", "Borderless games use the full monitor height (otherwise down to the taskbar)"), _cfg.GameFullHeight);
        _topmost = Cb(T("Spielfenster immer im Vordergrund", "Keep game windows always on top"), _cfg.GameTopmost);
        _autoGaming = Cb(T("Gaming-Modus automatisch, solange ein Spiel läuft", "Turn on gaming mode automatically while a game is running"), _cfg.AutoGamingMode);
        _hideTaskbar = Cb(T("Im Gaming-Modus die Taskleiste ausblenden", "Hide the taskbar in gaming mode"), _cfg.GamingModeHidesTaskbar);
        _hideCompletely = Cb(T("    … und zwar komplett (erscheint auch nicht am unteren Rand oder bei Benachrichtigungen)", "    … completely (does not pop up at the screen edge or for notifications)"), _cfg.GamingModeHideTaskbarCompletely);

        Head(T("Zonen", "Zones"));
        var presets = Presets();
        _zones = new TextBox { Width = 200, Text = string.Join(", ", _cfg.ZoneWidths) };
        var preset = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 290 };
        preset.Items.Add(T("Vorlage wählen …", "Choose a preset …"));
        foreach (var (label, _) in presets) preset.Items.Add(label);
        preset.SelectedIndex = 0;
        preset.SelectedIndexChanged += (_, _) => { if (preset.SelectedIndex > 0) _zones.Text = presets[preset.SelectedIndex - 1].Value; };
        Row(Txt(T("Breiten in Pixel:", "Widths in pixels:")), _zones, preset);
        f.Controls.Add(new Label { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(3, 0, 3, 3), Text = T("Von links, die letzte Zone reicht bis zum Rand. Leer = zwei gleiche Hälften.", "From the left, the last zone extends to the edge. Empty = two equal halves.") });
        _minWidth = new NumericUpDown { Minimum = 1000, Maximum = 20000, Increment = 10, Width = 80, Value = Math.Clamp(_cfg.MinMonitorWidth, 1000, 20000) };
        Row(Txt(T("Nur Monitore teilen, die mindestens so breit sind:", "Only split monitors at least this wide:")), _minWidth, Txt("px"));

        Head(T("Sonstiges", "Other"));
        bool task = Autostart.HasTask();
        _autostart = Cb(task ? T("Mit Windows starten (über die Aufgabenplanung eingerichtet)", "Start with Windows (set up in Task Scheduler)") : T("Mit Windows starten", "Start with Windows"), task || Autostart.Enabled);
        _autostart.Enabled = !task;
        _log = Cb(T("Protokoll schreiben (halfscreen.log, zur Fehlersuche)", "Write a log file (halfscreen.log, for troubleshooting)"), _cfg.Log);
        _language = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
        _language.Items.AddRange(new object[] { T("Automatisch", "Automatic"), "Deutsch", "English" });
        _language.SelectedIndex = Math.Max(0, Array.IndexOf(LanguageValues, _cfg.Language.ToLowerInvariant()));
        Row(Txt(T("Sprache:", "Language:")), _language);

        p.Controls.Add(f);
        return p;
    }

    private TabPage BuildGames()
    {
        var p = new TabPage(T("Spiele", "Games")) { Padding = new Padding(12) };
        _games = new DataGridView
        {
            Dock = DockStyle.Fill, AllowUserToAddRows = true, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowHeadersWidth = 28, BackgroundColor = SystemColors.Window, SelectionMode = DataGridViewSelectionMode.FullRowSelect
        };
        _games.Columns.Add(new DataGridViewTextBoxColumn { Name = "Exe", HeaderText = T("Programm (EXE)", "Program (EXE)"), FillWeight = 45 });
        var zone = new DataGridViewComboBoxColumn { Name = "Zone", HeaderText = "Zone", FillWeight = 20, FlatStyle = FlatStyle.Flat };
        zone.Items.AddRange(_zoneChoices);
        var mode = new DataGridViewComboBoxColumn { Name = "Mode", HeaderText = T("Art", "Mode"), FillWeight = 25, FlatStyle = FlatStyle.Flat };
        mode.Items.AddRange(_modeChoices);
        _games.Columns.Add(zone); _games.Columns.Add(mode);
        _games.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Lock", HeaderText = T("Cursor-Lock", "Cursor lock"), FillWeight = 15 });
        _games.DefaultValuesNeeded += (_, e) => { e.Row.Cells["Zone"].Value = _zoneChoices[0]; e.Row.Cells["Mode"].Value = _modeChoices[0]; e.Row.Cells["Lock"].Value = false; };
        foreach (var g in _cfg.Games)
            _games.Rows.Add(g.Exe, g.Zone is >= 1 and <= 4 ? g.Zone.ToString() : _zoneChoices[0],
                            g.Mode.Equals("center", StringComparison.OrdinalIgnoreCase) ? _modeChoices[1] : _modeChoices[0], g.CursorLock);

        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, WrapContents = false };
        _procs = new ComboBox { Width = 300, DropDownStyle = ComboBoxStyle.DropDown };
        var reload = new Button { Text = "↻", Width = 32 };
        var add = new Button { Text = T("Hinzufügen", "Add"), AutoSize = true };
        var del = new Button { Text = T("Zeile löschen", "Delete row"), AutoSize = true };
        reload.Click += (_, _) => FillProcesses();
        add.Click += (_, _) =>
        {
            var exe = _procs.Text.Trim();
            if (exe.Length == 0) return;
            if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe += ".exe";
            _games.Rows.Add(exe, _zoneChoices[0], _modeChoices[0], false);
        };
        del.Click += (_, _) => { foreach (DataGridViewRow r in _games.SelectedRows) if (!r.IsNewRow) _games.Rows.Remove(r); };
        bar.Controls.AddRange(new Control[] { new Label { Text = T("Laufendes Programm:", "Running program:"), AutoSize = true, Margin = new Padding(3, 9, 3, 3) }, _procs, reload, add, del });
        FillProcesses();

        var hint = new Label { Dock = DockStyle.Top, Height = 44, ForeColor = SystemColors.GrayText,
            Text = T("„Randlos füllen“: Rahmen weg, Zone komplett füllen.  „Nur zentrieren“: Größe behalten (z. B. LoL-Client).\nCursor-Lock: Maus bleibt im Spiel, solange es im Vordergrund ist (Alt+Tab gibt sie frei).",
                     "“Fill borderless”: removes the frame and fills the zone.  “Center only”: keeps the size (e.g. the LoL client).\nCursor lock: keeps the mouse inside the game while it is in the foreground (Alt+Tab releases it).") };
        p.Controls.Add(_games); p.Controls.Add(hint); p.Controls.Add(bar);
        return p;
    }

    private void FillProcesses()
    {
        _procs.Items.Clear();
        var names = Process.GetProcesses()
            .Where(pr => { try { return pr.MainWindowHandle != IntPtr.Zero && pr.MainWindowTitle.Length > 0; } catch { return false; } })
            .Select(pr => pr.ProcessName + ".exe").Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n);
        foreach (var n in names) _procs.Items.Add(n);
    }

    private TabPage BuildExceptions()
    {
        var p = new TabPage(T("Ausnahmen", "Exceptions")) { Padding = new Padding(12) };
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        _exceptions = new TextBox { Dock = DockStyle.Fill, Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, Text = string.Join(Environment.NewLine, _cfg.Exceptions) };
        _neverGames = new TextBox { Dock = DockStyle.Fill, Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, Text = string.Join(Environment.NewLine, _cfg.NeverGames) };
        grid.Controls.Add(new Label { AutoSize = true, Margin = new Padding(3, 3, 3, 6), Text = T("Normal maximieren (volle Breite) – ein Programm pro Zeile, z. B. vlc.exe:", "Maximize normally (full width) – one program per line, e.g. vlc.exe:") }, 0, 0);
        grid.Controls.Add(_exceptions, 0, 1);
        grid.Controls.Add(new Label { AutoSize = true, Margin = new Padding(3, 12, 3, 6), Text = T("Nie als Spiel behandeln (falls die automatische Erkennung danebenliegt):", "Never treat as a game (if automatic detection gets it wrong):") }, 0, 2);
        grid.Controls.Add(_neverGames, 0, 3);
        p.Controls.Add(grid);
        return p;
    }

    private TabPage BuildHotkeys()
    {
        var p = new TabPage(T("Tastenkürzel", "Hotkeys")) { Padding = new Padding(12) };
        _hotkeys = new DataGridView { Dock = DockStyle.Fill, AllowUserToAddRows = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, RowHeadersVisible = false, BackgroundColor = SystemColors.Window };
        _hotkeys.Columns.Add(new DataGridViewTextBoxColumn { Name = "Key", Visible = false });
        _hotkeys.Columns.Add(new DataGridViewTextBoxColumn { Name = "Label", HeaderText = T("Aktion", "Action"), ReadOnly = true, FillWeight = 60 });
        _hotkeys.Columns.Add(new DataGridViewTextBoxColumn { Name = "Combo", HeaderText = T("Tastenkürzel", "Hotkey"), FillWeight = 40 });
        foreach (var (key, label) in Config.HotkeyActions)
            _hotkeys.Rows.Add(key, label, _cfg.Hotkeys.TryGetValue(key, out var c) ? c : "");
        var hint = T("Format: Ctrl+Alt+1, Strg+Umschalt+F5, Win+Alt+Links. Leer = kein Kürzel.", "Format: Ctrl+Alt+1, Ctrl+Shift+F5, Win+Alt+Left. Empty = no hotkey.");
        if (_failedHotkeys.Count > 0) hint += "\n" + T("Nicht aktiv: ", "Not active: ") + string.Join(", ", _failedHotkeys);
        p.Controls.Add(_hotkeys);
        p.Controls.Add(new Label { Dock = DockStyle.Top, Height = 44, ForeColor = _failedHotkeys.Count > 0 ? Color.DarkRed : SystemColors.GrayText, Text = hint });
        return p;
    }

    private void Save()
    {
        // Zonen (leer = zwei gleiche Haelften)
        var widths = new List<int>();
        foreach (var part in _zones.Text.Split(new[] { ',', ';', ' ', '|' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(part, out var w) || w < 200) { MessageBox.Show(this, T($"Ungültige Zonenbreite: „{part}“ (mindestens 200 px).", $"Invalid zone width: “{part}” (at least 200 px)."), Text); return; }
            widths.Add(w);
        }
        if (widths.Count == 1) { MessageBox.Show(this, T("Bitte mindestens zwei Zonen angeben, z. B. „2560, 2560“, oder das Feld leer lassen.", "Please enter at least two zones, e.g. “2560, 2560”, or leave the field empty."), Text); return; }

        // Tastenkuerzel pruefen
        var hk = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DataGridViewRow r in _hotkeys.Rows)
        {
            var combo = (r.Cells["Combo"].Value as string ?? "").Trim();
            if (combo.Length > 0 && !HotkeyManager.TryParse(combo, out _, out _)) { MessageBox.Show(this, T($"Tastenkürzel nicht lesbar: „{combo}“", $"Hotkey not recognized: “{combo}”"), Text); return; }
            hk[(string)r.Cells["Key"].Value] = combo;
        }

        var games = new List<GameRule>();
        foreach (DataGridViewRow r in _games.Rows)
        {
            if (r.IsNewRow) continue;
            var exe = (r.Cells["Exe"].Value as string ?? "").Trim();
            if (exe.Length == 0) continue;
            if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe += ".exe";
            var z = r.Cells["Zone"].Value as string ?? _zoneChoices[0];
            games.Add(new GameRule
            {
                Exe = exe,
                Zone = int.TryParse(z, out var zi) ? zi : 0,
                Mode = (r.Cells["Mode"].Value as string) == _modeChoices[1] ? "center" : "fill",
                CursorLock = r.Cells["Lock"].Value is true
            });
        }

        _cfg.MaximizeToHalf = _maxToZone.Checked;
        _cfg.KeepMaximized = _keepMax.Checked;
        _cfg.StartMenuFollowsMouse = _startMenu.Checked;
        _cfg.GameFullHeight = _fullHeight.Checked;
        _cfg.GameTopmost = _topmost.Checked;
        _cfg.AutoGamingMode = _autoGaming.Checked;
        _cfg.GamingModeHidesTaskbar = _hideTaskbar.Checked;
        _cfg.GamingModeHideTaskbarCompletely = _hideCompletely.Checked;
        _cfg.Log = _log.Checked;
        _cfg.Language = LanguageValues[_language.SelectedIndex];
        _cfg.MinMonitorWidth = (int)_minWidth.Value;
        _cfg.ZoneWidths = widths;
        _cfg.Games = games;
        _cfg.Exceptions = _exceptions.Lines.Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        _cfg.NeverGames = _neverGames.Lines.Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        _cfg.AutoDetectGames = _autoDetect.Checked;
        _cfg.Hotkeys = hk;
        try
        {
            _cfg.Save(_path);
            if (_autostart.Enabled && _autostart.Checked != Autostart.Enabled) Autostart.Enabled = _autostart.Checked;
        }
        catch (Exception ex) { MessageBox.Show(this, T("Speichern fehlgeschlagen: ", "Saving failed: ") + ex.Message, Text); return; }
        DialogResult = DialogResult.OK;
        Close();
    }
}
