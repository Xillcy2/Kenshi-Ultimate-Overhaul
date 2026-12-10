using System.Numerics;
using System.Text.Json;
using HarmonyLib;
using KuoLivingWorld;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace KuoLivingWorldCheck;

/// <summary>
/// (3.10.1, a Discord report of 2026-12-08: "the Skeletons in the Skeleton Enforcer HQ get aggressive immediately, which makes it hard to turn in
/// bounties") The real residents of towns UWE builds with open buildings whose housemates are marked private (HomeStrangers.cs), on the real
/// engine with the overhaul's data. Black Desert City is made twice, the game's rule and ours; the other towns with ours, the game's answer for each
/// squad being its own template's <c>public day</c> (what <c>AiSystem.Attach</c> gives it). For every resident squad with a home: the game lets its
/// private squads throw visitors out of open buildings (the report: the Enforcers' barracks guards); ours opens exactly those whose building is open
/// by its owner's flag, or whose home the engine chose itself, and closes nothing. (Throwing a visitor out needs the game's rooms, which this engine
/// run does not load: that is the live run's, live-cases.sh strangers.)
/// </summary>
static class StrangersRun
{
    static int fails, passes;

    static void Line(bool ok, string what)
    {
        if (ok) passes++; else fails++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}");
    }

    /// <summary>One resident squad: its template, home, whether the town gave it that home, its template's flag, the building's flag, its AI's.</summary>
    sealed record Resident(string Template, string Name, string Home, bool Given, bool Own, bool? Building, bool Board);

    const string Enforcers = "2758391-Minor Factions Expansion.mod";              // the Skeleton Enforcers' house (public by day)
    const string BarracksEnforcer = "2758711-Minor Factions Expansion.mod";       // its barracks guards (private)

    internal static int Run(string[] args)
    {
        if (args.Length < 1) { Console.Error.WriteLine("strangers <order.json>"); return 2; }
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        var lo = LoadOrder.BaseGame(install);
        lo.Entries.AddRange(order.GetProperty("mods").EnumerateArray().Select(m => new LoadOrderEntry(m.GetProperty("name").GetString()!, m.GetProperty("path").GetString()!)));
        var kuo = order.GetProperty("kuo");
        lo.Entries.Add(new LoadOrderEntry(kuo.GetProperty("name").GetString()!, kuo.GetProperty("path").GetString()!));
        var setup = Determinism.LoadSetup(install, lo);
        var clock = System.Diagnostics.Stopwatch.StartNew();

        // the rule itself, every case
        Line(HomeStrangers.PublicHome(own: true, given: true, building: false) && HomeStrangers.PublicHome(own: false, given: false, building: null)
             && HomeStrangers.PublicHome(own: false, given: true, building: true) && !HomeStrangers.PublicHome(own: false, given: true, building: false)
             && !HomeStrangers.PublicHome(own: false, given: true, building: null),
            "the rule: open by its own template, by a home the engine chose, by the given building's flag; never closes one; a building no setup wrote keeps the template's");

        // Black Desert City by the game's rule (no hook): the report
        var bdc = setup.Data.Sites.First(s => s.Record.Name == "Black Desert City");
        var before = Residents(setup, bdc);
        var guards = before.Where(r => r.Template == BarracksEnforcer).ToList();
        Line(guards.Count > 0 && guards.All(r => !r.Board && r.Given && r.Building == true),
            $"the game's rule, Black Desert City: {guards.Count} squads of Skeleton Barracks Enforcers live in an open building ({Names(guards)}) and count it as private (they throw visitors out)");
        Line(before.Any(r => r.Template == Enforcers && r.Board), "the game's rule: the Skeleton Enforcers themselves count their house as open");
        Line(before.All(r => r.Board == r.Own), $"the game's rule: every squad takes its own template's flag ({before.Count} squads with a home)");

        var harmony = new Harmony("kuo.check.strangers");
        string on = HomeStrangers.Install(harmony);
        Line(on == "on", $"the hook installs on the engine ({on})");
        try
        {
            int openedAll = 0;
            foreach (string town in new[] { "Black Desert City", "Iron Pass", "Mud Town", "Stoat" })
            {
                var site = setup.Data.Sites.FirstOrDefault(s => s.Record.Name == town);
                if (site is null) { Line(false, $"{town}: not in the data"); continue; }
                int start = HomeStrangers.Opened;
                var after = Residents(setup, site);
                int opened = HomeStrangers.Opened - start;
                openedAll += opened;
                // the game's answer for each squad is its own template's flag (shown above for Black Desert City)
                var wrong = after.Where(r => r.Board != (r.Own || !r.Given || r.Building == true)).ToList();
                var closed = after.Where(r => r.Own && !r.Board).ToList();
                var shut = after.Where(r => !r.Board && (!r.Given || r.Building == true)).ToList();
                var changed = after.Where(r => r.Board != r.Own).ToList();
                Line(wrong.Count == 0 && closed.Count == 0 && shut.Count == 0 && changed.Count == opened,
                    $"{town}: {after.Count} squads with a home; ours opened {opened} ({Names(changed)}), closed none, none left private in an open building " +
                    $"or an engine-chosen home; still private: {after.Count(r => !r.Board)} (their own building is private)  [{clock.Elapsed.TotalSeconds:0} s]");
                if (town == "Black Desert City")
                {
                    var g = after.Where(r => r.Template == BarracksEnforcer).ToList();
                    Line(g.Count == guards.Count && g.All(r => r.Board), $"ours, Black Desert City: the {g.Count} squads of Skeleton Barracks Enforcers count their house as open");
                    static IEnumerable<(string, string)> Keys(List<Resident> rs) => rs.Select(r => (r.Template, r.Home)).Order();
                    Line(Keys(after).SequenceEqual(Keys(before)), $"ours, Black Desert City: the same {after.Count} squads in the same homes as the game's run");
                }
            }
            Line(openedAll > 0, $"ours opened {openedAll} squads' homes in these towns");
        }
        finally { harmony.UnpatchAll("kuo.check.strangers"); }
        Console.WriteLine($"{(fails == 0 ? "PASS" : "FAIL")}  strangers: {passes} checks passed, {fails} failed");
        return fails == 0 ? 0 : 1;
    }

    /// <summary>
    /// <c>strangers-scan &lt;order.json&gt; &lt;town&gt;...</c>: for any data (the Standalone edition too), each town's squads that count their home
    /// private although their building is open or the engine chose it (they throw visitors out), by the game's rule, then with the hook.
    /// </summary>
    internal static int Scan(string[] args)
    {
        if (args.Length < 2) { Console.Error.WriteLine("strangers-scan <order.json> <town>..."); return 2; }
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        var lo = LoadOrder.BaseGame(install);
        lo.Entries.AddRange(order.GetProperty("mods").EnumerateArray().Select(m => new LoadOrderEntry(m.GetProperty("name").GetString()!, m.GetProperty("path").GetString()!)));
        var kuo = order.GetProperty("kuo");
        lo.Entries.Add(new LoadOrderEntry(kuo.GetProperty("name").GetString()!, kuo.GetProperty("path").GetString()!));
        var setup = Determinism.LoadSetup(install, lo);
        int found = 0;
        foreach (string town in args.Skip(1))
        {
            var site = setup.Data.Sites.FirstOrDefault(s => s.Record.Name == town);
            if (site is null) { Console.WriteLine($"{town}: not in the data"); continue; }
            var before = Residents(setup, site);
            var shut = before.Where(r => !r.Board && (!r.Given || r.Building == true)).ToList();
            found += shut.Count;
            Console.WriteLine($"{town}, the game's rule: {before.Count} squads with a home; private in an open building or an engine-chosen home: {shut.Count} ({Names(shut)})");
            var harmony = new Harmony("kuo.check.strangers-scan");
            HomeStrangers.Install(harmony);
            try
            {
                var after = Residents(setup, site);
                var still = after.Where(r => !r.Board && (!r.Given || r.Building == true)).ToList();
                Console.WriteLine($"{town}, with the hook: {after.Count} squads; still private there: {still.Count}; opened: {after.Count(r => r.Board != r.Own)}");
            }
            finally { harmony.UnpatchAll("kuo.check.strangers-scan"); }
        }
        Console.WriteLine($"scan: {found} squads throw visitors out by the game's rule");
        return 0;
    }

    static string Names(IEnumerable<Resident> rs) => string.Join(", ", rs.GroupBy(r => r.Name).Select(g => $"{g.Key} x{g.Count()}"));

    /// <summary>A fresh world with the player standing off the town, settled until the town is made and its people's AI attached; its residents.</summary>
    static List<Resident> Residents(Determinism.Setup setup, TownSite site)
    {
        var systems = StandardSystems.Build(setup.Data, setup.Walk, new StandardSystemOptions { SynchronousPaths = true, Population = new PopulationSettings { Background = false } }).Systems;
        using var w = new World(new WorldSettings { Seed = 1, Threads = 2, MinPartitionSize = 8, PublishSnapshots = false, TickSeconds = 1f / 30 }, setup.Walk, systems);
        setup.Data.Relations.Reset();
        w.Systems.OfType<PopulationSystem>().Single().StartPlayer(w, NewGameStart.From(setup.Db.Find("1980-gamedata.base")!));
        w.Player.InCreation = false;
        var people = new List<CharacterId>();
        for (int i = 0; i < w.Characters.HighWater; i++)
            if (w.Characters.Next[i].Alive && w.Characters.Cold(i) is { IsPlayer: true }) people.Add(w.Characters.IdOf(i));
        var spot = new Vector3(site.Position.X + site.Town.Radius + 900, 0, site.Position.Z);
        spot.Y = setup.Walk.GroundHeight(spot.X, spot.Z);
        w.Commands.Enqueue(new DebugTeleport(people, spot) { Tick = w.Tick });
        w.Commands.Enqueue(new FocusCommand(new Vector3(site.Position.X, setup.Walk.GroundHeight(site.Position.X, site.Position.Z), site.Position.Z)) { Tick = w.Tick });
        for (int i = 0; i < 30 * 20; i++) w.RunTick();
        var near = new Vector2(site.Position.X, site.Position.Z);
        var out_ = new List<Resident>();
        foreach (var sq in w.Squads.All)
        {
            if (sq.Ai is not { OwnHome: { } home } board || sq.Faction == w.Player.Faction) continue;
            if (Vector2.Distance(new(home.Position.X, home.Position.Z), near) > site.Town.Radius + 300) continue;
            var rec = setup.Db.Find(sq.TemplateId);
            bool own = rec is not null && SquadTemplate.From(rec).PublicDay;
            out_.Add(new Resident(sq.TemplateId, rec?.Name ?? sq.TemplateId, home.Key, sq.HomeBuilding is not null, own, w.Fixtures.PublicDayOf(home.Key), board.HomePublic));
        }
        return out_;
    }
}
