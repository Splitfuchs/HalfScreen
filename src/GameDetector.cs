using Microsoft.Win32;

namespace HalfScreen;

/// Erkennt Spiele ohne Eintrag in der Liste:
///  1. Programm liegt in einem Spielebibliotheks-Ordner (Steam, Epic, Riot, EA, Ubisoft, GOG, Xbox ...)
///  2. Windows kennt es als Spiel (Xbox Game Bar: HKCU\System\GameConfigStore\Children)
/// Launcher, Hilfsprogramme und die Liste "Nie als Spiel" sind ausgenommen.
/// Liest nur Pfade aus der Prozessliste des Systems - kein Zugriff auf das Spiel selbst.
internal sealed class GameDetector
{
    private readonly Func<Config> _cfg;
    private readonly Dictionary<uint, (string Exe, bool IsGame)> _cache = new();
    private HashSet<string> _gameBarGames = new(StringComparer.OrdinalIgnoreCase);   // "ordner\spiel.exe"
    private DateTime _gameBarLoaded = DateTime.MinValue;
    private DateTime _cacheCleared = DateTime.Now;

    public static readonly string[] DefaultFolders =
    {
        @"\steamapps\common\", @"\Epic Games\", @"\Riot Games\", @"\EA Games\", @"\Electronic Arts\",
        @"\Ubisoft Game Launcher\games\", @"\Ubisoft\", @"\GOG Galaxy\Games\", @"\GOG Games\", @"\XboxGames\",
        @"\Battle.net\", @"\Blizzard\", @"\Rockstar Games\", @"\Games\"
    };

    /// Teile von Programmnamen, die nie Spiele sind (Launcher, Installer, Absturzberichte, Anti-Cheat ...).
    private static readonly string[] NotGameParts =
    {
        "launcher", "setup", "install", "update", "patch", "crash", "report", "redist", "dxsetup", "vcredist",
        "easyanticheat", "battleye", "beservice", "anticheat", "helper", "service", "overlay", "webhelper", "cefprocess",
        "uninst", "unins0", "config", "settings", "editor", "benchmark"
    };

    /// Bekannte Launcher und Clients.
    private static readonly HashSet<string> Launchers = new(StringComparer.OrdinalIgnoreCase)
    {
        "steam.exe", "steamwebhelper.exe", "EpicGamesLauncher.exe", "EpicWebHelper.exe", "RiotClientServices.exe",
        "Riot Client.exe", "RiotClientUx.exe", "RiotClientUxRender.exe", "LeagueClient.exe", "LeagueClientUx.exe",
        "LeagueClientUxRender.exe", "TFTClient.exe", "EADesktop.exe", "EALauncher.exe", "Origin.exe", "upc.exe",
        "UbisoftConnect.exe", "UplayWebCore.exe", "Battle.net.exe", "Agent.exe", "GalaxyClient.exe", "XboxPcApp.exe",
        "Overwolf.exe", "OverwolfBrowser.exe", "CurseForge.exe", "Blitz.exe", "PlayStation Plus.exe", "RockstarLauncher.exe",
        "SocialClubHelper.exe", "Playnite.DesktopApp.exe", "Playnite.FullscreenApp.exe"
    };

    public GameDetector(Func<Config> cfg) { _cfg = cfg; }

    public void Clear() { _cache.Clear(); _cacheCleared = DateTime.Now; }

    public bool IsGame(uint pid, string exe)
    {
        var cfg = _cfg();
        if (!cfg.AutoDetectGames || pid == 0 || exe.Length == 0) return false;
        if ((DateTime.Now - _cacheCleared).TotalMinutes > 5) Clear();
        // Name mitpruefen: eine neu vergebene Prozessnummer darf nicht das alte Ergebnis erben
        if (_cache.TryGetValue(pid, out var c) && c.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)) return c.IsGame;

        bool game = false;
        var path = Native.ProcessImagePath(pid);
        if (path.Length > 0 && !IsExcluded(exe, cfg))
        {
            var folders = cfg.GameFolders.Count > 0 ? cfg.GameFolders : DefaultFolders.ToList();
            game = folders.Any(f => path.Contains(f, StringComparison.OrdinalIgnoreCase)) || InGameBarList(path);
        }
        _cache[pid] = (exe, game);
        return game;
    }

    private static bool IsExcluded(string exe, Config cfg)
    {
        if (Launchers.Contains(exe) || cfg.NeverGamesSet.Contains(exe)) return true;
        var lower = exe.ToLowerInvariant();
        return NotGameParts.Any(p => lower.Contains(p));
    }

    private bool InGameBarList(string ntPath)
    {
        if ((DateTime.Now - _gameBarLoaded).TotalMinutes > 10) LoadGameBarList();
        return _gameBarGames.Contains(Tail(ntPath));
    }

    /// "ordner\spiel.exe" - vergleicht NT- und Laufwerkspfade unabhaengig von der Laufwerksschreibweise.
    private static string Tail(string path)
    {
        var parts = path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 ? parts[^2] + "\\" + parts[^1] : path;
    }

    private void LoadGameBarList()
    {
        _gameBarLoaded = DateTime.Now;
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children");
            if (root is not null)
                foreach (var name in root.GetSubKeyNames())
                {
                    using var k = root.OpenSubKey(name);
                    if (k?.GetValue("MatchedExeFullPath") is string p && p.Length > 0) set.Add(Tail(p));
                }
        }
        catch { }
        _gameBarGames = set;
    }
}
