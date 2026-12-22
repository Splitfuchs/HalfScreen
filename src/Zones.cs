using static HalfScreen.Native;

namespace HalfScreen;

/// Teilt einen Monitor waagerecht in Zonen (volle Monitorhoehe).
internal static class Zones
{
    public static List<RECT> For(RECT mon, Config cfg)
    {
        var widths = cfg.ZoneWidths.Count >= 2 ? cfg.ZoneWidths : new List<int> { mon.Width / 2, mon.Width - mon.Width / 2 };
        var list = new List<RECT>();
        int x = mon.Left;
        for (int i = 0; i < widths.Count && x < mon.Right; i++)
        {
            int r = i == widths.Count - 1 ? mon.Right : Math.Min(mon.Right, x + widths[i]);
            list.Add(new RECT(x, mon.Top, r, mon.Bottom));
            x = r;
        }
        if (list.Count == 0) list.Add(mon);
        return list;
    }

    public static int IndexAt(List<RECT> zones, int x)
    {
        for (int i = 0; i < zones.Count; i++) if (x < zones[i].Right) return i;
        return zones.Count - 1;
    }

    /// Zone ab 1 von links, 0 oder zu gross = letzte Zone.
    public static int RuleIndex(List<RECT> zones, int zone) => zone >= 1 && zone <= zones.Count ? zone - 1 : zones.Count - 1;

    /// Zone horizontal, Arbeitsbereich vertikal (ueber der Taskleiste).
    public static RECT InWork(RECT zone, RECT work) =>
        new(Math.Max(zone.Left, work.Left), work.Top, Math.Min(zone.Right, work.Right), work.Bottom);
}
