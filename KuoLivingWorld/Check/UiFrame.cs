using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using KuoLivingWorld;
using Meitou.Data.Ui;
using Meitou.Game.Ui;

namespace KuoLivingWorldCheck;

/// <summary>
/// The chronicle box and its big window built as the game builds them: the real <see cref="ChronicleWindow"/> registered in the game's own
/// UiHost, frames arranged, every tab of the box and every page and Career section of the window clicked through the host's Dispatch, under
/// the number formats of players' PCs. The host names a style by the text the mod gives it and refuses anything but ASCII letters, digits,
/// '.', '-' and '_' (UiHost.ValidateName); a refused name throws inside the frame's build, and the host then leaves the whole contribution
/// (box and window) out of that frame, every frame. Found from a player report (2026-11-23, "the chronicle box doesn't open, even after
/// changing the key or where it sits"): 1.0.0 to 1.5.1 wrote the colour of a coloured line into its style's name in the PC's own number
/// format, so with a decimal comma (German, French, Russian, Polish, Brazilian Portuguese...) the chronicle never drew. Hud.cs checks the
/// layout without the game; this checks what the game makes of it.
/// </summary>
static class UiFrame
{
    static int failures, passes;

    static void Check(bool ok, string what)
    {
        if (ok) passes++;
        else { failures++; Console.WriteLine($"FAIL  {what}"); }
    }

    /// <summary>English, then formats with a decimal comma, an Arabic and a Persian separator, and Turkish (its own upper and lower case).</summary>
    static readonly string[] Cultures = ["en-US", "de-DE", "fr-FR", "ru-RU", "pl-PL", "pt-BR", "sk-SK", "tr-TR", "ar-SA", "fa-IR", ""];

    internal static int Run()
    {
        var saved = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture, KuoLivingWorldMod.Facts, PoliticsSystem.Current,
            UiState.Tab, UiState.Folded, UiState.Hidden, ChronicleState.Open);
        try
        {
            if (Environment.GetEnvironmentVariable("KUO_FACTION_DLL") is string path)
            {
                var module = Assembly.LoadFrom(path);
                var bridge = module.GetType("KuoMyFaction.Bridge", true)!;
                var view = module.GetType("KuoMyFaction.View", true)!;
                Check(bridge.GetMethod("Init")!.Invoke(null, [typeof(ChronicleView).Assembly]) is true, "Faction bridge");
                var handler = (MethodInfo)bridge.GetField("TabHandler")!.GetValue(null)!;
                new HarmonyLib.Harmony("tests.faction").Patch(handler, prefix: new HarmonyLib.HarmonyMethod(view.GetMethod("TabPrefix")!));
                new HarmonyLib.Harmony("tests.faction").Patch(typeof(ChronicleView).GetMethod("Window", All)!,
                    postfix: new HarmonyLib.HarmonyMethod(view.GetMethod("WindowPostfix")!));
            }
            NewsLayout();
            Fixture();
            foreach (string name in Cultures) Frames(name);
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture, KuoLivingWorldMod.Facts, PoliticsSystem.Current,
                UiState.Tab, UiState.Folded, UiState.Hidden, ChronicleState.Open) = saved;
        }
        Console.WriteLine($"{(failures == 0 ? "PASS" : "FAIL")}      ui: {passes} checks passed, {failures} failed");
        return failures == 0 ? 0 : 1;
    }

    static void NewsLayout()
    {
        var window = new ChronicleView(null!);
        var view = ChronicleViewData.Empty with { News = [
            new(1, 3, NewsKind.Note, "Quiet."),
            new(2, 7, NewsKind.War, string.Concat(Enumerable.Repeat("Una patrulla encontró el camino. ", 12)) +
                "\n" + string.Concat(Enumerable.Repeat("北方🌙e\u0301", 90)))] };
        foreach (var (width, height, scale, pixels) in new[] {
            (1920, 1080, 1f, 14), (800, 480, .75f, 24), (800, 480, .75f, 32), (2560, 1440, 1.33f, 22) })
        {
            float available = Math.Min(900 * scale, width - 40 * scale) - 34 * scale - 2;
            System.Numerics.Vector2 Measure(string t) => new(new StringInfo(t).LengthInTextElements * pixels * .65f, pixels * 1.3f);
            var lines = window.NewsLines(view, available, .88f * scale, Measure("AgMW中"), Measure);
            float h = Math.Min(620 * scale, height - 80 * scale);
            float row = Math.Max(26 * scale, MathF.Ceiling(Measure("Ag").Y) + 2 * scale);
            int count = ChronicleView.NewsRows(h, row, scale);
            Check(lines.All(l => Measure(l.Item1).X <= available), $"news fits at {width} by {height}, {pixels}px");
            Check(lines.Chunk(count).All(page => 90 * scale + page.Length * row <= h - 40 * scale), "news clears the footer");
            string Compact(string t) => string.Concat(t.Where(c => !char.IsWhiteSpace(c)));
            Check(Compact(string.Concat(lines.Select(l => l.Item1))) == Compact($"Day 2, 07:00 {view.News[1].Text} Day 1, 03:00 Quiet."),
                "news keeps the entire report in order");
            Check(lines.Take(lines.Count - 1).All(l => l.Item2 == ChronicleView.ColourOf(NewsKind.War))
                && lines.Last().Item2 == ChronicleView.ColourOf(NewsKind.Note), "news retains event colours");
        }
    }

    const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly Dictionary<string, UiRect> Slots = new() { [UiSlots.Overlay] = new UiRect(0, 0, 1920, 1080) };

    /// <summary>The overhaul's own facts (its nations and their colours for the window) and a chronicle with news: the opening note, a leader's
    /// death and his town's fall (the rules' test town), published as the tick publishes it.</summary>
    static void Fixture()
    {
        string path = Environment.GetEnvironmentVariable("KUO_WORLD") ?? Path.Combine(AppContext.BaseDirectory, "kuo-world.json");
        KuoLivingWorldMod.Facts = Facts.From(FactsFile.Parse(File.ReadAllText(path)));
        var g = new FakeGame();
        var options = new Options();
        var chronicle = new Chronicle(Rules.Facts(), ["T", "OTHER"], () => options);
        chronicle.Step(g);
        g.Set("L", 0);
        for (int i = 0; i < 30; i++)
        {
            g.GameHours += 1;
            chronicle.Step(g);
        }
        var sys = (PoliticsSystem)RuntimeHelpers.GetUninitializedObject(typeof(PoliticsSystem));
        typeof(PoliticsSystem).GetField(nameof(PoliticsSystem.Chronicle), All)!.SetValue(sys, chronicle);
        typeof(PoliticsSystem).GetField(nameof(PoliticsSystem.WarView), All)!.SetValue(sys, WarViewData.Empty);
        PoliticsSystem.Current = sys;
        Check(chronicle.Published.News.Count >= 3, $"the fixture has news (opening note, a death, a town): {chronicle.Published.News.Count}");
    }

    /// <summary>One culture: the box on every tab, then Full, then every page of the window and every Career section; nothing refused and the
    /// news drawn.</summary>
    static void Frames(string name)
    {
        var culture = name.Length == 0 ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(name);
        string label = name.Length == 0 ? "invariant" : name;
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = culture;
        UiState.Tab = 0;
        UiState.Folded = false;
        UiState.Hidden = false;
        ChronicleState.Open = false;

        var host = new UiHost();
        var refused = new List<string>();
        host.Diagnostic += d => refused.Add($"{d.Operation}: {d.Error.GetType().Name}: {d.Error.Message}");
        using var registration = host.Register(new ChronicleWindow());
        var captions = new HashSet<string>(StringComparer.Ordinal);
        IReadOnlyList<UiControl> Arrange()
        {
            var controls = host.Arrange(UiMode.Meitou, 1920, 1080, new UiBindings(), Slots);
            foreach (var c in controls) captions.Add(c.Caption);
            return controls;
        }
        // the box's buttons come first in the frame, the window's after them (it is added last): last = the window's
        bool Click(IReadOnlyList<UiControl> frame, string caption, bool window)
        {
            var buttons = frame.Where(c => c.Caption == caption && c.Action.Length > 0).ToList();
            var button = window ? buttons.LastOrDefault() : buttons.FirstOrDefault();
            return button is not null && host.Dispatch(button);
        }

        var frame = Arrange();
        Check(frame.Any(c => c.Caption.StartsWith("CHRONICLE", StringComparison.Ordinal)), $"{label}: the box is drawn");
        foreach (string tab in HudLayout.Tabs)
        {
            Check(Click(frame, tab, window: false), $"{label}: the box's {tab} tab is there to click");
            frame = Arrange();
        }
        Check(Click(frame, "Full", window: false), $"{label}: the box's Full button is there to click");
        frame = Arrange();
        Check(ChronicleState.Open && frame.Any(c => c.Caption.StartsWith("Chronicle of the Wasteland", StringComparison.Ordinal)),
            $"{label}: Full opens the window");
        if (Environment.GetEnvironmentVariable("KUO_FACTION_DLL") != null)
        {
            Check(Click(frame, "My Faction", true), $"{label}: faction tab present");
            frame = Arrange();
            Check(frame.Any(c => c.Caption.StartsWith("My Faction is not available")), $"{label}: faction page content without world injection");
        }
        foreach (string page in (string[])["News", "Powers", "Towns", "Wars", "Career"])
        {
            Check(Click(frame, page, window: true), $"{label}: the window's {page} page is there to click");
            frame = Arrange();
        }
        Check(frame.Any(c => c.Caption == "Serve" && c.Argument == "shek-kingdom" && c.Action.Length > 0), $"{label}: Career offers Shek service");
        foreach (string section in (string[])["Service", "Call an assault", "War chest", "Alliances", "Other powers", "Earning merit"])
        {
            Check(Click(frame, section, window: true), $"{label}: the Career page's {section} section is there to click");
            frame = Arrange();
        }
        // (3.2.0) every way to earn merit, on one page of the window, each line short enough for its label
        var merit = frame.Where(c => c.Caption.Contains("merit", StringComparison.Ordinal)).Select(c => c.Caption).ToList();
        if (label == "en-US" && Environment.GetEnvironmentVariable("SHOW") == "1")
            foreach (var c in frame.Where(c => c.Caption.Length > 24)) Console.WriteLine($"info      {c.Caption.Length,3}  {c.Caption}");
        Check(merit.Any(c => c.Contains("+40", StringComparison.Ordinal)) && merit.Any(c => c.Contains("Soldier at 40", StringComparison.Ordinal))
            && merit.All(c => c.Length <= 112), $"{label}: Earning merit is drawn whole on one page ({merit.Count} lines, longest {merit.Select(c => c.Length).DefaultIfEmpty().Max()})");
        // (KUO Standalone, Task 5.3) the Service section: one row per nation, none for a nation that has not risen (its wars all wait)
        if (label == "en-US" && KuoLivingWorldMod.Facts is { File.Nations: [var hidden, var shown, ..] } && PoliticsSystem.Current is { } sys)
        {
            var field = typeof(PoliticsSystem).GetField(nameof(PoliticsSystem.WarView), All)!;
            Check(Click(frame, "Service", window: true), $"{label}: the Career page's Service section is there to click again");
            frame = Arrange();
            bool before = frame.Any(c => c.Caption.StartsWith($"{hidden.Name}:", StringComparison.Ordinal));
            field.SetValue(sys, WarViewData.Empty with { Unrisen = [hidden.Key] });
            frame = Arrange();
            bool after = frame.Any(c => c.Caption.StartsWith($"{hidden.Name}:", StringComparison.Ordinal));
            Check(before && !after && frame.Any(c => c.Caption.StartsWith($"{shown.Name}:", StringComparison.Ordinal)) && !frame.Any(c => c.Argument == hidden.Key),
                $"{label}: Service has no row and no Serve button for a nation that has not risen ({hidden.Name}: {before} then {after})");
            // (Task 7.2, review R1 M-3) an imported career can serve a nation that has not risen in the new world: its row and Leave button stay
            field.SetValue(sys, WarViewData.Empty with { Unrisen = [hidden.Key], Served = hidden.Key });
            frame = Arrange();
            Check(frame.Any(c => c.Caption.StartsWith($"{hidden.Name}:", StringComparison.Ordinal) && c.Caption.Contains("(you serve them)", StringComparison.Ordinal))
                && frame.Any(c => c.Caption == "Leave"), $"{label}: Service keeps the row and the Leave button of the nation you serve, even unrisen");
            field.SetValue(sys, WarViewData.Empty);
            frame = Arrange();
        }
        else if (label == "en-US")
            Check(false, $"{label}: the Service section's check could not run (no facts with two nations, or no politics system)");   // (review R1 M-5)
        Check(Click(frame, "News", window: true), $"{label}: back to the window's News page");
        frame = Arrange();
        Check(captions.Any(c => c.Contains("The chronicle begins", StringComparison.Ordinal)), $"{label}: the opening note is drawn");
        Check(captions.Any(c => c.Contains("Lord Lantern", StringComparison.Ordinal)), $"{label}: the leader's news is drawn");
        // (3.1.1) the mod-list warning: drawn whole at the top while there is one, gone after its X, absent without one
        ChronicleState.Open = false;
        Check(!frame.Any(c => c.Caption.Contains("original Kenshi Kaizo", StringComparison.Ordinal)), $"{label}: no mod-list warning when the list is right");
        var problems = DataCheck.Problems(["gamedata.base", "Banner.mod", "Kaizo Expanded.mod", "Universal Wasteland Expansion.mod", "Kaizo.mod",
            "UWE - Kaizo Compatibility Patch.mod", "Kenshi Ultimate Overhaul.mod"], "Kenshi Ultimate Overhaul.mod");
        DataCheck.Warnings = problems;
        DataCheck.Hidden = false;
        try
        {
            frame = Arrange();
            string drawn = string.Join(" ", frame.Select(c => c.Caption));
            Check(problems.Count == 1 && drawn.Contains("original Kenshi Kaizo", StringComparison.Ordinal) && drawn.Contains("UWE - Kaizo Compatibility Patch lists it", StringComparison.Ordinal),
                $"{label}: the mod-list warning is drawn whole (its first and last words)");
            Check(frame.Any(c => c.Caption.StartsWith("CHRONICLE", StringComparison.Ordinal)), $"{label}: the box is still drawn beside the warning");
            Check(Click(frame, "X", window: false), $"{label}: the warning's X is there to click");
            frame = Arrange();
            Check(DataCheck.Hidden && !frame.Any(c => c.Caption.Contains("original Kenshi Kaizo", StringComparison.Ordinal)), $"{label}: X hides the warning");
        }
        finally
        {
            DataCheck.Warnings = [];
            DataCheck.Hidden = false;
        }
        Check(refused.Count == 0, $"{label}: the game refused nothing ({refused.Count} times: {string.Join(" | ", refused.Distinct().Take(3))})");
    }
}
