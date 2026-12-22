using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HalfScreen;

public sealed class GameRule
{
    /// EXE-Name, z. B. "League of Legends.exe" (Gross-/Kleinschreibung egal).
    public string Exe { get; set; } = "";
    /// "fill"   = randlos die ganze Zone fuellen (z. B. 2560,0 2560x1440)
    /// "center" = Groesse behalten, nur in der Zone zentrieren (z. B. LoL-Client mit fester Groesse)
    public string Mode { get; set; } = "fill";
    /// Ziel-Zone ab 1 von links; 0 = letzte (rechte) Zone.
    public int Zone { get; set; } = 0;
    /// Maus im Spielfenster festhalten, solange es im Vordergrund ist.
    public bool CursorLock { get; set; } = false;
}

public sealed class Config
{
    /// Nur Monitore, die mindestens so breit sind, werden geteilt.
    public int MinMonitorWidth { get; set; } = 3440;
    /// Oberflaechensprache: "auto" (Windows-Sprache), "de" oder "en".
    public string Language { get; set; } = "auto";
    /// Zonenbreiten in Pixel von links. Leer = zwei gleich breite Haelften. Die letzte Zone reicht bis zum Rand.
    public List<int> ZoneWidths { get; set; } = new();
    /// Maximieren fuellt nur die Zone, in der das Fenster liegt.
    public bool MaximizeToHalf { get; set; } = true;
    /// true: Fenster bleibt "maximiert" und wird sofort auf die Zone gesetzt (ohne Wiederherstellen-Animation).
    public bool KeepMaximized { get; set; } = true;
    /// Programme, die ganz normal (ueber die volle Breite) maximieren sollen.
    public List<string> Exceptions { get; set; } = new();
    /// Spiele, die beim Erscheinen in ihre Zone gelegt werden.
    public List<GameRule> Games { get; set; } = new();
    /// Startmenue (Open-Shell) in der Zone oeffnen, in der gerade die Maus ist.
    /// Das eingebaute Windows-11-Startmenue laesst sich nicht verschieben.
    public bool StartMenuFollowsMouse { get; set; } = true;
    /// Spiele ohne Listeneintrag automatisch erkennen (Spielebibliotheks-Ordner, Windows-Spieleliste).
    public bool AutoDetectGames { get; set; } = true;
    /// Ordnerteile, an denen Spiele erkannt werden. Leer = Standardliste (Steam, Epic, Riot, EA, Ubisoft, GOG, Xbox ...).
    public List<string> GameFolders { get; set; } = new();
    /// Programme, die nie als Spiel behandelt werden.
    public List<string> NeverGames { get; set; } = new();
    /// Randlose Spiele ueber die volle Monitorhoehe (sonst nur bis zur Taskleiste).
    public bool GameFullHeight { get; set; } = true;
    /// Spielfenster "immer im Vordergrund".
    public bool GameTopmost { get; set; } = false;
    /// Gaming-Modus automatisch, solange ein Spiel aus der Liste laeuft.
    public bool AutoGamingMode { get; set; } = true;
    /// Im Gaming-Modus die Taskleiste automatisch ausblenden (Auto-Hide), danach Originalzustand zurueck.
    public bool GamingModeHidesTaskbar { get; set; } = true;
    /// Im Gaming-Modus die Taskleiste komplett verstecken (erscheint auch nicht am unteren Rand oder bei Benachrichtigungen).
    public bool GamingModeHideTaskbarCompletely { get; set; } = true;
    /// Globale Tastenkuerzel: Aktion -> Kombination, z. B. "Ctrl+Alt+1". Leer = Aktion ohne Kuerzel.
    public Dictionary<string, string> Hotkeys { get; set; } = DefaultHotkeys();
    /// Protokoll in halfscreen.log schreiben (zur Fehlersuche).
    public bool Log { get; set; } = false;

    [JsonIgnore] public HashSet<string> ExceptionSet { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
    [JsonIgnore] public Dictionary<string, GameRule> GameMap { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
    [JsonIgnore] public HashSet<string> NeverGamesSet { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

    public static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static (string Key, string Label)[] HotkeyActions => new[]
    {
        ("Zone1", L.T("Aktives Fenster in Zone 1", "Move active window to zone 1")),
        ("Zone2", L.T("Aktives Fenster in Zone 2", "Move active window to zone 2")),
        ("Zone3", L.T("Aktives Fenster in Zone 3", "Move active window to zone 3")),
        ("ZonePrev", L.T("Aktives Fenster eine Zone nach links", "Move active window one zone left")),
        ("ZoneNext", L.T("Aktives Fenster eine Zone nach rechts", "Move active window one zone right")),
        ("Borderless", L.T("Aktives Fenster randlos / Rahmen zurück", "Toggle borderless for active window")),
        ("CursorLock", L.T("Cursor-Lock für aktives Fenster an/aus", "Toggle cursor lock for active window")),
        ("GamingMode", L.T("Gaming-Modus an/aus", "Toggle gaming mode")),
    };

    public static Dictionary<string, string> DefaultHotkeys() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["Zone1"] = "Ctrl+Alt+1", ["Zone2"] = "Ctrl+Alt+2", ["Zone3"] = "Ctrl+Alt+3",
        ["ZonePrev"] = "Ctrl+Alt+Left", ["ZoneNext"] = "Ctrl+Alt+Right",
        ["Borderless"] = "Ctrl+Alt+B", ["CursorLock"] = "Ctrl+Alt+L", ["GamingMode"] = "Ctrl+Alt+G",
    };

    public static Config Default() => new()
    {
        Exceptions = new() { "mpv.exe", "vlc.exe" },
        Games = new()
        {
            new GameRule { Exe = "League of Legends.exe", Mode = "fill" },
            new GameRule { Exe = "TFTClient-Win64-Shipping.exe", Mode = "fill" },
            new GameRule { Exe = "LeagueClientUx.exe", Mode = "center" },
            new GameRule { Exe = "LeagueClient.exe", Mode = "center" },
        }
    };

    public static Config Load(string path)
    {
        Config cfg;
        if (!File.Exists(path))
        {
            cfg = Default();
            cfg.Save(path);
        }
        else
        {
            cfg = JsonSerializer.Deserialize<Config>(File.ReadAllText(path), JsonOpts) ?? Default();
        }
        cfg.Normalize();
        return cfg;
    }

    public void Normalize()
    {
        Language ??= "auto";
        ZoneWidths = (ZoneWidths ?? new()).Where(w => w > 0).ToList();
        Hotkeys = new Dictionary<string, string>(Hotkeys ?? DefaultHotkeys(), StringComparer.OrdinalIgnoreCase);
        Exceptions ??= new(); Games ??= new(); GameFolders ??= new(); NeverGames ??= new();
        NeverGamesSet = new HashSet<string>(NeverGames.Select(e => e.Trim()).Where(e => e.Length > 0), StringComparer.OrdinalIgnoreCase);
        ExceptionSet = new HashSet<string>(Exceptions.Select(e => e.Trim()).Where(e => e.Length > 0), StringComparer.OrdinalIgnoreCase);
        GameMap = new Dictionary<string, GameRule>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in Games.Where(g => !string.IsNullOrWhiteSpace(g.Exe))) GameMap[g.Exe.Trim()] = g;
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOpts));
        File.Move(tmp, path, overwrite: true);
    }

    public Config Clone() => JsonSerializer.Deserialize<Config>(JsonSerializer.Serialize(this, JsonOpts), JsonOpts)!;
}
