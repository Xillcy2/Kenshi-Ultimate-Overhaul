using System.Numerics;
using KuoLivingWorld;
using Meitou.Game.Host.Input;

namespace KuoLivingWorldCheck;

/// <summary>The chronicle box: its layout (HudLayout, with the estimate as a fixed-width fake wrap: no game, no painter) and its saved state.</summary>
static class Hud
{
    static int failures, passes;

    static void Check(bool ok, string what)
    {
        if (ok) passes++;
        else { failures++; Console.WriteLine($"FAIL  {what}"); }
    }

    internal static int Run()
    {
        Layout();
        Digest();
        Estimate();
        GameWrap();
        GameMembers();
        StateFile();
        Keys();
        Console.WriteLine($"{(failures == 0 ? "PASS" : "FAIL")}      hud: {passes} checks passed, {failures} failed");
        return failures == 0 ? 0 : 1;
    }

    static readonly List<NationFact> Nations = [new NationFact { Key = "N1", Name = "The Shek Kingdom" }];

    static WrappedText Fake(string text, float width, float scale) => TextWrap.Estimate(text, width, scale, 0);

    /// <summary>n events over days 1..day, kinds cycling through Death..Career (or kind(i)), oldest first as the chronicle keeps them.</summary>
    static ChronicleViewData View(int n, int day = 5, Func<int, NewsKind>? kind = null, string? text = null)
    {
        var list = new List<NewsItem>();
        for (int i = 0; i < n; i++)
        {
            var k = kind?.Invoke(i) ?? (NewsKind)(1 + i % 8);
            list.Add(new NewsItem(1 + i * day / Math.Max(1, n), i % 24, k, text ?? $"Event {i}: {k} news of the town of Somewhere and its people."));
        }
        return new ChronicleViewData(day, 19, list, [], 2, 189, []);
    }

    static HudInput In(ChronicleViewData v, int tab = 0, int page = 0, bool folded = false, float w = 1920, float h = 1080,
        string corner = "topRight", int always = 3, int lines = 12, WarViewData? war = null) =>
        new(v, war ?? WarViewData.Empty, Nations, tab, page, folded, w, h, corner, always, lines);

    static string Joined(HudModel m, HudRole role) => string.Join(" ", m.Items.Where(i => i.Role == role).Select(i => i.Text));

    static void Digest()
    {
        var fixture = View(0) with
        {
            Sites = [new SiteView(4, "North Pass", Vector3.Zero, null, "normal", null, "normal", 0)],
            News =
            [
                new(4, 9, NewsKind.Skirmish, "Previous day", 4),
                new(5, 8, NewsKind.Skirmish, "Scouts clash", 4),
                new(5, 9, NewsKind.War, "The town falls", 4),
                new(5, 10, NewsKind.Skirmish, "Caravan attack", 4),
                new(5, 11, NewsKind.Skirmish, "Unknown location"),
                new(5, 12, NewsKind.Skirmish, "Another unknown location"),
            ],
        };
        var blocks = HudLayout.Blocks(In(fixture, 3), Fake, 600, 1, 12);
        Check(blocks.Select(b => b.News).SequenceEqual([5, 4, 3, 2, 0]),
            "group only known-site skirmishes on the same day and preserve major news and unknown locations");
        Check(string.Join(" ", blocks[2].Lines).Contains("2 skirmish reports near North Pass", StringComparison.Ordinal),
            "digest identifies the site and reports counted");
        var folded = HudLayout.Build(In(fixture, folded: true), Fake);
        Check(Joined(folded, HudRole.Text).Contains("2 skirmish reports near North Pass", StringComparison.Ordinal),
            "folded highlights also use the digest");
        Check(fixture.News.Count == 6 && fixture.News[1].Text == "Scouts clash", "full news keeps individual reports");
    }

    static void Layout()
    {
        Check(HudLayout.FullPage.SequenceEqual([0, 0, 2, 3, 4]), "Full opens News, News, Towns, Wars, Career for the five tabs");

        // tabs list only their kinds, newest first, every event on exactly one page
        var v = View(300);
        for (int tab = 0; tab < HudLayout.Tabs.Length; tab++)
        {
            var first = HudLayout.Build(In(v, tab), Fake);
            var seen = new List<int>();
            for (int p = 0; p < first.Pages; p++) seen.AddRange(HudLayout.Build(In(v, tab, p), Fake).PageNews[p]);
            var want = Enumerable.Range(0, v.News.Count).Reverse().Where(i => HudLayout.InTab(tab, v.News[i].Kind)).ToList();
            Check(seen.SequenceEqual(want), $"tab {HudLayout.Tabs[tab]}: its events, newest first, each on exactly one page");
            Check(first.Pages >= 1 && first.Page == 0, $"tab {HudLayout.Tabs[tab]}: starts on page 1");
        }
        Check(!HudLayout.InTab(1, NewsKind.Note) && HudLayout.InTab(0, NewsKind.Note), "the opening note is under All only");
        Check(HudLayout.InTab(2, NewsKind.Seen) && HudLayout.InTab(2, NewsKind.Recovery) && !HudLayout.InTab(2, NewsKind.War), "Towns kinds");
        Check(HudLayout.Build(In(v, 0, 9999), Fake).Page == HudLayout.Build(In(v, 0), Fake).Pages - 1, "a page past the last is the last");

        var newsInk = ChronicleView.ColourOf(NewsKind.War);
        Check(newsInk.X > newsInk.Y && newsInk.Y > 0.8f && newsInk.Z < 0.5f &&
            ChronicleView.ColourOf(NewsKind.Skirmish) == newsInk &&
            ChronicleView.ColourOf(NewsKind.Note) != newsInk, "event rows use yellow and the opening note uses ordinary ink");
        var burst = HudLayout.Build(In(View(40, kind: _ => NewsKind.Skirmish), tab: 3), Fake);
        var burstRows = burst.Items.Where(i => i.Role == HudRole.Text).ToList();
        Check(burstRows.Count > 3 && burstRows.All(i => i.Colour == newsInk),
            "skirmish bursts stay yellow in the latest events and Wars list");

        // pages start with a day header and never hold more lines than the box has
        var blocks = HudLayout.Blocks(In(v), Fake, 300, 1, 12);
        var pages = HudLayout.Paginate(blocks, 12);
        Check(pages.All(p => p.Count <= 12 && p[0].Header), "every page starts with a day header and fits its lines");
        Check(pages.SelectMany(p => p).Count(r => !r.Header && r.Time.Length > 0) == blocks.Count, "every event starts exactly once");

        // the always-on part: newest first, at most 2 lines each
        var a = HudLayout.Build(In(View(10), folded: true), Fake);
        var always = a.Items.Where(i => i.Role == HudRole.Text).ToList();
        Check(always.Count > 0 && always[0].Text.StartsWith("Event 9:", StringComparison.Ordinal), "the newest event comes first");
        Check(a.Items.Count(i => i.Role == HudRole.Muted) == 3, "three events always shown by default");
        Check(!a.Items.Any(i => i.Role == HudRole.TabOn), "folded: no tabs");
        var lng = HudLayout.Build(In(View(1, text: string.Concat(Enumerable.Repeat("word ", 120))), lines: 6), Fake);
        var top = lng.Items.Where(i => i.Role == HudRole.Text).ToList();
        Check(top.Count(i => i.Y < lng.Items.First(x => x.Role == HudRole.TabOn).Y) == 2 && top[1].Text.EndsWith("...", StringComparison.Ordinal),
            "an over-long event takes 2 lines above the tabs, cut with ...");
        var listRows = top.Where(i => i.Y > lng.Items.First(x => x.Role == HudRole.TabOn).Y).ToList();
        Check(listRows.Count <= 4 && listRows[^1].Text.EndsWith("...", StringComparison.Ordinal), "and at most 4 lines in the list");

        // empty chronicle
        var e = HudLayout.Build(In(View(0)), Fake);
        Check(e.Items.Count(i => i.Text == "Nothing yet.") == 2 && e.Pages == 1, "an empty chronicle says Nothing yet., above and in the list");

        // the box stays on screen, in the band between FEEDBACK and the speed panel, at every size and corner, open and folded
        foreach (var (w, h) in new[] { (1280f, 720f), (1920f, 1080f), (2560f, 1440f), (3840f, 2160f) })
        foreach (string corner in new[] { "topRight", "topLeft", "bottomLeft", "bottomRight" })
        foreach (bool folded in new[] { false, true })
        foreach (int lines in new[] { 6, 24 })
        {
            var m = HudLayout.Build(In(v, folded: folded, w: w, h: h, corner: corner, lines: lines), Fake);
            var (bandTop, bandBottom) = HudLayout.Band(h, HudLayout.Scale(h));
            string at = $"{w}x{h} {corner} {(folded ? "folded" : "open")} {lines} lines";
            Check(m.X >= 0 && m.X + m.W <= w && m.Y >= bandTop - 0.5f && m.Y + m.H <= bandBottom + 0.5f, $"{at}: inside the band");
            Check(m.Items.All(i => i.X >= -0.5f && i.Y >= -0.5f && i.X + i.W <= m.W + 0.5f && i.Y + i.H <= m.H + 0.5f), $"{at}: every item inside the box");
            Check(corner.StartsWith("top", StringComparison.Ordinal) ? Math.Abs(m.Y - bandTop) < 0.5f : Math.Abs(m.Y + m.H - bandBottom) < 0.5f,
                $"{at}: anchored at its corner");
            Check(corner.EndsWith("Right", StringComparison.Ordinal) ? Math.Abs(m.X + m.W + 8 * HudLayout.Scale(h) - w) < 0.5f : Math.Abs(m.X - 8 * HudLayout.Scale(h)) < 0.5f,
                $"{at}: 8 px from its side");
            if (!folded) Check(m.TabLines >= 4 && m.TabLines <= lines, $"{at}: between 4 and {lines} lines in the tab box");
        }

        // status lines
        var war = new WarViewData([], [], "", 2, 1, [("N1", 120, "Sergeant")], AtWar: 4, Truces: 1, UnderWay: 2);
        Check(Joined(HudLayout.Build(In(v, 3, war: war), Fake), HudRole.Section).Contains("4 wars and 1 truce: 2 towns taken by assault, 1 assault failed, 2 under way",
            StringComparison.Ordinal), "the Wars status line");
        Check(Joined(HudLayout.Build(In(v, 3), Fake), HudRole.Section).Contains("No wars in this world.", StringComparison.Ordinal), "no wars");
        Check(Joined(HudLayout.Build(In(v, 4), Fake), HudRole.Section).Contains("You serve no nation (Full to choose one)", StringComparison.Ordinal),
            "Career, serving no one");
        Check(Joined(HudLayout.Build(In(v, 4, war: war with { Served = "N1" }), Fake), HudRole.Section)
            .Contains("You serve The Shek Kingdom as a Sergeant (120 merit)", StringComparison.Ordinal), "Career, serving");
        Check(Joined(HudLayout.Build(In(v, 0), Fake), HudRole.Section).Contains("189 leaders watched, 0 towns, 2 ruins waiting for settlers",
            StringComparison.Ordinal), "the All status line");
        var sites = new List<SiteView>
        {
            new(0, "A", Vector3.Zero, "F1", "held", "F1", "held", 1),
            new(1, "B", Vector3.Zero, "F2", "held", "F1", "held", 2),
        };
        Check(Joined(HudLayout.Build(In(v with { Sites = sites }, 2), Fake), HudRole.Section).Contains("1 town changed since you last saw it",
            StringComparison.Ordinal), "the Towns status line counts towns changed since seen");

        // switching tabs never moves the pager: the box keeps one height on every tab, whichever status line wraps
        foreach (var (w, h) in new[] { (1280f, 720f), (1920f, 1080f) })
        {
            var heights = Enumerable.Range(0, HudLayout.Tabs.Length).Select(t => HudLayout.Build(In(v, t, w: w, h: h, war: war), Fake).H).Distinct().ToList();
            Check(heights.Count == 1, $"{w}x{h}: the box has one height on all five tabs ({string.Join(", ", heights)})");
        }

        // buttons
        var b = HudLayout.Build(In(v), Fake);
        Check(b.Items.Any(i => i.Action == HudLayout.ActFull && i.Text == "Full") && b.Items.Any(i => i.Action == HudLayout.ActFold && i.Text == "-"),
            "Full and fold buttons");
        Check(b.Items.Count(i => i.Action == HudLayout.ActTab) == 5 && b.Items.Count(i => i.Action == HudLayout.ActPage) == 2, "five tabs and a pager");
        Check(HudLayout.Build(In(v, folded: true), Fake).Items.Any(i => i.Action == HudLayout.ActFold && i.Text == "+"), "folded shows +");
    }

    static void Estimate()
    {
        var w = TextWrap.Estimate("The United Cities have reached Ardenbing and lay siege to it.", 200, 1, 0);
        int per = (int)(200 / (16 * 0.55f));
        Check(w.Lines.Count >= 2 && w.Lines.All(l => l.Length <= per), "the estimate wraps at the width");
        Check(string.Join(" ", w.Lines) == "The United Cities have reached Ardenbing and lay siege to it.", "wrapping loses no word");
        Check(Math.Abs(w.LineHeight - 16 * 1.3f) < 0.01f, "line height 1.3 em");
        Check(TextWrap.Estimate("x", 200, 0.5f, 14).LineHeight > 14, "the game's minimum text size raises small text");
        Check(TextWrap.Estimate("", 200, 1, 0).Lines.Count == 1, "empty text is one empty line");
    }

    static void GameWrap()
    {
        var fit = TextWrap.Fit("aaa bb cc dddddddd e", 6, t => (t.Length, 10f))!.Value;
        Check(fit.Lines.SequenceEqual(["aaa bb", "cc", "dddddddd", "e"]) && fit.LineHeight == 10, "measured text: whole words up to the width, a longer word alone");
        Check(TextWrap.Fit("x", 6, _ => null) is null, "nothing measured yet: no lines, so the estimate is used");
        var f = TextWrap.For(1920, 1080);   // no PlayerInterface in the check: the estimate
        var a = f("The United Cities march on Ardenbing.", 200, 0.82f);
        Check(a.Lines.SequenceEqual(TextWrap.Estimate("The United Cities march on Ardenbing.", 200, 0.82f, 0).Lines), "without the game: the estimate");
        Check(TextWrap.Mode.StartsWith("estimate", StringComparison.Ordinal), "the mode says estimate");
        Check(ReferenceEquals(f("same", 100, 1).Lines, f("same", 100, 1).Lines), "a second wrap of the same text comes from the cache");
        int g = TextWrap.Generation;
        TextWrap.For(1920, 1080);
        Check(TextWrap.Generation == g, "the same screen keeps the wrap generation (the box keeps its model)");
        TextWrap.For(1280, 720);
        Check(TextWrap.Generation != g, "another screen size moves the wrap generation (the box lays itself out again)");
    }

    /// <summary>The game members the wrap reaches by name exist in the game this check is built against (build it with -p:MeitouLayout=Classic, or
    /// -p:GameDir=..., to check the other games): a renamed member would otherwise only show as "estimate" in the game's log.</summary>
    static void GameMembers()
    {
        Type? ui = null;
        try { ui = Type.GetType("Meitou.Game.PlayerInterface, MeitouClient"); }
        catch (Exception e) { Console.WriteLine($"          PlayerInterface not loadable here: {e.Message}"); }
        Check(ui is not null, "the game's PlayerInterface type is found");
        string found;
        try { found = TextWrap.Find(ui); }
        catch (Exception e) { found = $"lookup threw {e.GetType().Name}: {e.Message}"; }
        Check(found == TextWrap.FoundAll, $"the wrap finds every game member it reads ({found})");
        Console.WriteLine($"          game members: {found}");
    }

    /// <summary>(1.4.0) The chronicle key: which press does what, and the game members it and the town hooks reach by name.</summary>
    static void Keys()
    {
        Check(ChronicleKeys.Chosen("N") == Key.N && ChronicleKeys.Chosen("n") == Key.N, "the setting's letter is the key");
        Check(ChronicleKeys.Chosen("Off") is null && ChronicleKeys.Chosen("") is null, "Off: no key");
        Check(ChronicleKeys.Decide(Key.N, false, false, Key.N) == ChronicleKeys.Act.Window, "the key opens or closes the window");
        Check(ChronicleKeys.Decide(Key.N, true, false, Key.N) == ChronicleKeys.Act.Box, "Ctrl and the key hide or show the box");
        Check(ChronicleKeys.Decide(Key.N, false, true, Key.N) == ChronicleKeys.Act.Pass, "typing in a text field: the key is the text's");
        Check(ChronicleKeys.Decide(Key.M, false, false, Key.N) == ChronicleKeys.Act.Pass, "another key: nothing");
        Check(ChronicleKeys.Decide(Key.N, false, false, null) == ChronicleKeys.Act.Pass, "key Off: nothing");
        string keys = ChronicleKeys.Missing(), towns = TownHands.Missing();
        Check(keys.Length == 0, $"the chronicle key finds every interface member it reads ({(keys.Length == 0 ? "all" : "missing " + keys)})");
        Check(towns.Length == 0, $"the town hooks find every engine member they patch ({(towns.Length == 0 ? "all" : "missing " + towns)})");
    }

    static void StateFile()
    {
        string dir = Path.Combine(Path.GetTempPath(), "kuo-hud-check-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        UiState.FilePath = Path.Combine(dir, "KuoLivingWorld.ui.json");
        File.Delete(UiState.FilePath);
        Check(UiState.Load().StartsWith("defaults", StringComparison.Ordinal) && !UiState.Folded && UiState.Tab == 0, "no file: open, tab All");
        UiState.Folded = true;
        UiState.Tab = 3;
        UiState.Save();
        UiState.Folded = false;
        UiState.Tab = 0;
        UiState.Load();
        Check(UiState.Folded && UiState.Tab == 3, "fold and tab come back from the file");
        File.WriteAllText(UiState.FilePath, "{ not json");
        Check(UiState.Load().Contains("unreadable", StringComparison.Ordinal) && !UiState.Folded && UiState.Tab == 0, "a broken file gives the defaults");
        File.WriteAllText(UiState.FilePath, "{\"folded\":false,\"tab\":99}");
        UiState.Load();
        Check(UiState.Tab == 4, "a tab past the last is the last");
        Check(!UiState.Hidden, "a file from 1.3.0 (no hidden entry): the box is shown");
        UiState.Hidden = true;
        UiState.Save();
        UiState.Hidden = false;
        UiState.Load();
        Check(UiState.Hidden, "the box hidden by the key comes back from the file");
        Directory.Delete(dir, true);
    }
}
