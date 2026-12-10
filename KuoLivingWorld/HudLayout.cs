using System.Globalization;
using System.Numerics;

namespace KuoLivingWorld;

enum HudRole { Header, HeadText, Line, Text, Muted, Section, Button, TabOn }

/// <summary>One thing the chronicle box draws, placed relative to the box's top-left corner.</summary>
sealed record HudItem(float X, float Y, float W, float H, HudRole Role, string Text = "", Vector4? Colour = null, string Action = "",
    string Argument = "");

/// <summary>The box: where it sits on the screen, what it draws, the page shown and how many there are; PageNews = the news indices on each
/// page of the selected tab (for the checks); TabLines = the lines one page holds after the fit.</summary>
sealed record HudModel(float X, float Y, float W, float H, IReadOnlyList<HudItem> Items, int Page, int Pages,
    IReadOnlyList<IReadOnlyList<int>> PageNews, int TabLines);

sealed record HudInput(ChronicleViewData View, WarViewData War, IReadOnlyList<NationFact> Nations, int Tab, int Page, bool Folded,
    float ScreenWidth, float ScreenHeight, string Corner, int AlwaysEvents, int TabLines);

/// <summary>
/// The chronicle box's layout (design: development/chronicle-hud-design.md in the overhaul's notes). Pure: the published views, the box's state,
/// the screen and a wrap function in; the placed items out. No game UI types, no world, so the checks run it without the game.
/// </summary>
static partial class HudLayout
{
    internal static readonly string[] Tabs = ["All", "Leaders", "Towns", "Wars", "Career"];
    /// <summary>The big window's page for each tab (its pages: News 0, Powers 1, Towns 2, Wars 3, Career 4).</summary>
    internal static readonly int[] FullPage = [0, 0, 2, 3, 4];
    internal const string ActFull = "full", ActFold = "fold", ActTab = "tab", ActPage = "page";
    /// <summary>Label text scale (x s) of the box's text and its buttons; the header's.</summary>
    internal const float TextScale = 0.82f, HeadScale = 0.95f;
    /// <summary>Left and right text padding of the box's labels (x s): wrapping uses the column minus both.</summary>
    internal const float Inset = 2;

    internal readonly record struct Block(int News, int Day, int Hour, NewsKind Kind, IReadOnlyList<string> Lines);
    internal readonly record struct Row(int News, string Time, string Text, Vector4? Colour, bool Header);

    internal static bool InTab(int tab, NewsKind k) => tab switch
    {
        1 => k is NewsKind.Death or NewsKind.Capture or NewsKind.Freed,
        2 => k is NewsKind.Town or NewsKind.Seen or NewsKind.Recovery,
        3 => k is NewsKind.War or NewsKind.Skirmish,
        4 => k == NewsKind.Career,
        _ => true,
    };

    internal static float Scale(float screenHeight) => Math.Clamp(screenHeight / 1080f, 0.75f, 2.5f);

    /// <summary>The band the box may use: below the FEEDBACK button, above the game's speed and money panel (about 70 % down).</summary>
    internal static (float Top, float Bottom) Band(float screenHeight, float s) => (screenHeight * 0.03f + 38 * s, screenHeight * 0.70f - 8 * s);

    internal static HudModel Build(HudInput a, WrapFn wrap)
    {
        float s = Scale(a.ScreenHeight);
        float w = MathF.Min(420 * s, a.ScreenWidth * 0.38f), pad = 8 * s, timeCol = 60 * s, textW = w - 2 * pad - timeCol, inset = 2 * Inset * s;
        var (bandTop, bandBottom) = Band(a.ScreenHeight, s);
        var v = a.View;
        int alwaysEvents = Math.Clamp(a.AlwaysEvents, 1, 5), wantLines = Math.Clamp(a.TabLines, 6, 24);
        var items = new List<HudItem>();
        float lineH = wrap("Ag", w, TextScale * s).LineHeight;

        // header: title, Full, fold
        float headH = 30 * s;
        items.Add(new(0, 0, w, headH, HudRole.Header));
        items.Add(new(pad, 0, w - 100 * s - pad, headH, HudRole.HeadText, $"CHRONICLE   Day {v.Day}, {v.Hour:00}:00"));
        items.Add(new(w - 96 * s, 3 * s, 58 * s, headH - 6 * s, HudRole.Button, "Full", Action: ActFull));
        items.Add(new(w - 34 * s, 3 * s, 28 * s, headH - 6 * s, HudRole.Button, a.Folded ? "+" : "-", Action: ActFold));
        float y = headH + 4 * s;

        var news = Digest(v);
        // the always-on part: the newest events, at most 2 lines each; "HH:00" today, "Day D" before
        int shown = 0;
        foreach (var (_, n) in news.Take(alwaysEvents))
        {
            shown++;
            items.Add(new(pad, y, timeCol, lineH, HudRole.Muted, n.Day == v.Day ? $"{n.Hour:00}:00" : $"Day {n.Day}"));
            foreach (string l in Cap(wrap(n.Text, textW - inset, TextScale * s).Lines, 2, textW - inset, s, wrap))
            {
                items.Add(new(pad + timeCol, y, textW, lineH, HudRole.Text, l, ColourOf(n.Kind)));
                y += lineH;
            }
        }
        if (shown == 0)
        {
            items.Add(new(pad, y, w - 2 * pad, lineH, HudRole.Muted, "Nothing yet."));
            y += lineH;
        }
        y += 4 * s;

        int page = 0, pages = 1, tabLines = 0;
        var pageNews = new List<IReadOnlyList<int>>();
        if (!a.Folded)
        {
            items.Add(new(pad, y, w - 2 * pad, MathF.Max(1, s), HudRole.Line));
            y += 4 * s;
            float tabH = 24 * s, gap = 4 * s, tw = (w - 2 * pad - gap * (Tabs.Length - 1)) / Tabs.Length;
            for (int t = 0; t < Tabs.Length; t++)
                items.Add(new(pad + t * (tw + gap), y, tw, tabH, t == a.Tab ? HudRole.TabOn : HudRole.Button, Tabs[t], Action: ActTab,
                    Argument: t.ToString(CultureInfo.InvariantCulture)));
            y += tabH + 4 * s;
            // the status line (at most 2 lines) in room for the longest of the five tabs', so switching tabs never moves the list or the pager
            float statusW = w - 2 * pad - inset, statusY = y;
            foreach (string l in Cap(wrap(Status(a), statusW, TextScale * s).Lines, 2, statusW, s, wrap))
            {
                items.Add(new(pad, statusY, w - 2 * pad, lineH, HudRole.Section, l));
                statusY += lineH;
            }
            int statusRoom = Enumerable.Range(0, Tabs.Length).Max(t => Math.Min(2, wrap(Status(a with { Tab = t }), statusW, TextScale * s).Lines.Count));
            y += statusRoom * lineH + 2 * s;

            // the list: as many lines as asked, fewer when the band has no room, never fewer than 4
            float pagerH = 26 * s, tail = 4 * s + pagerH + pad;
            int fit = (int)MathF.Floor((bandBottom - bandTop - y - tail) / lineH);
            tabLines = Math.Max(4, Math.Min(wantLines, fit));
            var paged = Paginate(Blocks(a, wrap, textW - inset, s, tabLines), tabLines);
            pages = Math.Max(1, paged.Count);
            page = Math.Clamp(a.Page, 0, pages - 1);
            float row = y;
            if (paged.Count == 0) items.Add(new(pad, row, w - 2 * pad, lineH, HudRole.Muted, "Nothing yet."));
            else
                foreach (var r in paged[page])
                {
                    if (r.Header) items.Add(new(pad, row, w - 2 * pad, lineH, HudRole.Section, r.Text));
                    else
                    {
                        if (r.Time.Length > 0) items.Add(new(pad, row, timeCol, lineH, HudRole.Muted, r.Time));
                        items.Add(new(pad + timeCol, row, textW, lineH, HudRole.Text, r.Text, r.Colour));
                    }
                    row += lineH;
                }
            foreach (var p in paged) pageNews.Add(p.Where(r => !r.Header).Select(r => r.News).Distinct().ToList());
            y += tabLines * lineH + 4 * s;
            items.Add(new(pad, y, 40 * s, pagerH - 2 * s, HudRole.Button, "<", Action: ActPage, Argument: "-1"));
            items.Add(new(pad + 44 * s, y, w - 2 * pad - 88 * s, pagerH - 2 * s, HudRole.Muted, $"page {page + 1} of {pages}"));
            items.Add(new(w - pad - 40 * s, y, 40 * s, pagerH - 2 * s, HudRole.Button, ">", Action: ActPage, Argument: "1"));
            y += pagerH + pad;
        }
        if (pageNews.Count == 0) pageNews.Add([]);

        bool left = a.Corner is "topLeft" or "bottomLeft", bottom = a.Corner is "bottomLeft" or "bottomRight";
        float x = left ? 8 * s : a.ScreenWidth - w - 8 * s;
        float top = bottom ? MathF.Max(bandTop, bandBottom - y) : bandTop;
        return new HudModel(x, top, w, y, items, page, pages, pageNews, tabLines);
    }

    /// <summary>The selected tab's events, newest first, each wrapped and cut to at most min(4, lines - 1) lines (a page also needs its day header).</summary>
    internal static List<Block> Blocks(HudInput a, WrapFn wrap, float width, float s, int tabLines)
    {
        var list = new List<Block>();
        int cap = Math.Min(4, tabLines - 1);
        foreach (var (i, n) in Digest(a.View))
        {
            if (!InTab(a.Tab, n.Kind)) continue;
            list.Add(new Block(i, n.Day, n.Hour, n.Kind, Cap(wrap(n.Text, width, TextScale * s).Lines, cap, width, s, wrap)));
        }
        return list;
    }

    // The compact HUD groups reports by day and known site. Full News still reads individual reports.
    static IEnumerable<(int Index, NewsItem News)> Digest(ChronicleViewData view)
    {
        var sites = view.Sites.ToDictionary(site => site.Site, site => site.Name);
        var counts = view.News
            .Where(n => n.Kind == NewsKind.Skirmish && sites.ContainsKey(n.Site))
            .GroupBy(n => (n.Day, n.Site))
            .ToDictionary(group => group.Key, group => group.Count());

        var shown = new HashSet<(int Day, int Site)>();
        for (int i = view.News.Count - 1; i >= 0; i--)
        {
            var news = view.News[i];
            var key = (news.Day, news.Site);
            if (news.Kind == NewsKind.Skirmish && counts.TryGetValue(key, out int count) && count > 1)
            {
                if (shown.Add(key))
                    yield return (i, news with { Text = $"{count} skirmish reports near {sites[news.Site]}. See full News." });
                continue;
            }
            yield return (i, news);
        }
    }

    /// <summary>Pages of at most <paramref name="capacity"/> lines: a day header at the top of every page and wherever the day changes; an event never split.</summary>
    internal static List<List<Row>> Paginate(IReadOnlyList<Block> blocks, int capacity)
    {
        var pages = new List<List<Row>>();
        List<Row>? cur = null;
        int day = int.MinValue;
        foreach (var b in blocks)
        {
            bool header = cur is null || b.Day != day;
            if (cur is null || cur.Count + b.Lines.Count + (header ? 1 : 0) > capacity)
            {
                cur = [];
                pages.Add(cur);
                header = true;
            }
            if (header)
            {
                cur.Add(new Row(-1, "", $"Day {b.Day}", null, true));
                day = b.Day;
            }
            for (int k = 0; k < b.Lines.Count; k++) cur.Add(new Row(b.News, k == 0 ? $"{b.Hour:00}:00" : "", b.Lines[k], ColourOf(b.Kind), false));
        }
        return pages;
    }

    /// <summary>At most <paramref name="max"/> lines; when cut, the last line ends with "..." and still fits (words dropped from its end).</summary>
    internal static IReadOnlyList<string> Cap(IReadOnlyList<string> lines, int max, float width, float s, WrapFn wrap)
    {
        if (lines.Count <= max) return lines;
        var kept = lines.Take(max).ToList();
        string last = kept[^1];
        while (wrap(last + "...", width, TextScale * s).Lines.Count > 1 && last.Length > 0)
        {
            int cut = last.LastIndexOf(' ');
            last = cut > 0 ? last[..cut] : last[..^1];
        }
        kept[^1] = last + "...";
        return kept;
    }

    static string Plural(int n, string word) => n == 1 ? word : word + "s";
    static string Plural(int n, string word, string plural) => n == 1 ? word : plural;

    internal static string Status(HudInput a)
    {
        var v = a.View;
        var war = a.War;
        switch (a.Tab)
        {
            case 1:
                return $"{v.Leaders} {Plural(v.Leaders, "leader")} watched";
            case 2:
                int changed = v.Sites.Count(x => x.Faction != x.SeenFaction || x.Condition != x.SeenCondition);
                return changed == 0 ? "No town has changed since you last saw it"
                    : $"{changed} {Plural(changed, "town")} changed since you last saw {(changed == 1 ? "it" : "them")}";
            case 3:
                if (war.AtWar + war.Truces == 0) return "No wars in this world.";
                return $"{war.AtWar} {Plural(war.AtWar, "war")} and {war.Truces} {Plural(war.Truces, "truce")}: {war.Won} {Plural(war.Won, "town")} " +
                       $"taken by assault, {war.Lost} {Plural(war.Lost, "assault")} failed" + (war.UnderWay > 0 ? $", {war.UnderWay} under way" : "") +
                       (war.Skirmishes > 0 ? $"; {war.Skirmishes} {Plural(war.Skirmishes, "skirmish", "skirmishes")}" : "");
            case 4:
                if (war.Served.Length == 0) return "You serve no nation (Full to choose one)";
                string name = a.Nations.FirstOrDefault(n => n.Key == war.Served)?.Name ?? war.Served;
                var m = war.Merit.FirstOrDefault(x => x.Nation == war.Served);
                // (3.10.0) a muster you are summoned to, or the ambush you lay, before the rest: the box says where and when
                if (war.Field.Duty.Length > 0) return war.Field.Duty;
                return m.Rank is { Length: > 0 } rank ? $"You serve {name} as a {rank} ({m.Merit} merit)" : $"You serve {name} ({m.Merit} merit)";
            default:
                return $"{v.Leaders} {Plural(v.Leaders, "leader")} watched, {v.Sites.Count} {Plural(v.Sites.Count, "town")}, " +
                       $"{v.Clocks} {Plural(v.Clocks, "ruin")} waiting for settlers";
        }
    }

    static Vector4 ColourOf(NewsKind k) => ChronicleView.ColourOf(k);
}
