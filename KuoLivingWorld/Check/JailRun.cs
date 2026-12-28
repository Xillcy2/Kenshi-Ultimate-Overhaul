using System.Numerics;
using System.Text.Json;
using KuoLivingWorld;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Save;
using Meitou.Data.World;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Crime;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;

namespace KuoLivingWorldCheck;

/// <summary>
/// A player report (2026-11-15): a town leader taken by the player and handed to another faction's jail; the town falls as the tables say, then a day
/// or two later its own people hold it again, the leader is back there and the conqueror's people are still there too. This run follows the player's
/// steps headless with the engine's own orders: the leader knocked out, carried, taken to the jail town and put in a cage there; the player walks away;
/// then (one world) the home town is visited, the jail town, the home town again; and (the other world) the same after a save made right after the
/// walk-away and loaded again. Each step prints the leader's registry entry (state, claimed, in the world), his platoon (home town, kept, from a save,
/// refused) and the home town's record. Nothing is written but the console.
/// </summary>
static partial class JailRun
{
    static World? s_current;

    sealed record Ctx(Determinism.Setup Setup, ModHost Mods, Facts Facts, string Leader, int Home, int Jail, int JailFaction);

    internal static int Run(string[] args)
    {
        if (args.Length < 2) { Console.Error.WriteLine("jail <order.json> <save folder> --leader <record> --home <town record> --jail <town name> [--jailer <faction record>]"); return 2; }
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        string save = Path.GetFullPath(args[1]);
        string leader = "2757496-Bele'coz.mod", homeId = "2757481-Bele'coz.mod", jailName = "Admag", jailer = "11624-Dialogue (10).mod";
        for (int i = 2; i + 1 < args.Length; i++)
        {
            if (args[i] == "--leader") leader = args[++i];
            else if (args[i] == "--home") homeId = args[++i];
            else if (args[i] == "--jail") jailName = args[++i];
            else if (args[i] == "--jailer") jailer = args[++i];
        }
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        var lo = LoadOrder.BaseGame(install);
        lo.Entries.AddRange(order.GetProperty("mods").EnumerateArray().Select(m => new LoadOrderEntry(m.GetProperty("name").GetString()!, m.GetProperty("path").GetString()!)));
        var kuo = order.GetProperty("kuo");
        string kuoPath = kuo.GetProperty("path").GetString()!;
        lo.Entries.Add(new LoadOrderEntry(kuo.GetProperty("name").GetString()!, kuoPath));
        var setup = Determinism.LoadSetup(install, lo);
        var folder = Path.GetDirectoryName(kuoPath)!;
        var mod = new ModInfo(Path.GetFileName(folder), kuoPath, ModSource.Local);
        var mods = ModHost.Load(new ModHostOptions([mod], setup.Db, setup.Data, () => s_current));
        foreach (var notice in mods.Notices) Console.WriteLine($"mods      {notice}");
        if (mods.Mods.Count == 0) { Console.Error.WriteLine("the code mod did not load"); return 1; }
        var facts = Facts.From(FactsFile.Parse(File.ReadAllText(order.GetProperty("facts").GetString()!)), id => setup.Db.Find(id) is not null);

        int home = setup.Data.Sites.FirstOrDefault(s => s.Record.Id == homeId)?.Index ?? -1;
        int jail = setup.Data.Sites.FirstOrDefault(s => s.Record.Name == jailName)?.Index ?? -1;
        int jailFaction = setup.Data.FactionIndex(jailer);
        if (home < 0 || jail < 0 || jailFaction < 0) { Console.Error.WriteLine($"not found: home {home}, jail {jail}, jailer {jailFaction}"); return 2; }
        var ctx = new Ctx(setup, mods, facts, leader, home, jail, jailFaction);
        Console.WriteLine($"case      {Name(setup, leader)} of {setup.Data.Sites[home].Record.Name}, jailed in {setup.Data.Sites[jail].Record.Name} by {setup.Data.Factions[jailFaction].Name}");

        if (args.Contains("--world3"))      // the last part alone (it starts from the save too), to run beside the others
        {
            Broken(ctx, SaveGame.Load(SaveFolder.Open(save)), FactionName(setup.Data, setup.Data.Sites[home].Record.Faction));
            Console.WriteLine($"{(failures == 0 ? "PASS" : "FAIL")}      world 3: {failures} check(s) failed");
            return failures == 0 ? 0 : 1;
        }

        // World 1: the capture, the walk-away, a save of it kept aside, then the visits in the same world (no load).
        var saveGame = SaveGame.Load(SaveFolder.Open(save));
        var (w1, loaded0) = Open(ctx, saveGame, "world 1");
        if (!Capture(ctx, w1)) return 1;
        Away(ctx, w1);
        var s1 = SaveCapture.Capture(w1, setup.Data, new SaveClock((int)(w1.GameHours / 24), (int)(w1.GameHours % 24), 0), loaded0);
        mods.CaptureSaveData(w1, s1.ModData);
        Basetown(ctx, s1, "save 1 (right after the walk-away)");
        Console.WriteLine("---- world 1 goes on without a load");
        string own = FactionName(setup.Data, setup.Data.Sites[home].Record.Faction);
        var v1 = Visits(ctx, w1);
        string taker = FactionName(setup.Data, setup.Data.Sites[home].Town.Faction);
        Check(ctx, "world 1", v1, own, taker);
        Freed(ctx, w1, own, taker);
        w1.Dispose();

        // World 2: the save made after the walk-away, loaded.
        Console.WriteLine("---- world 2: save 1 loaded");
        var (w2, loaded1) = Open(ctx, s1, "world 2");
        Report(ctx, w2, "after the load");
        var v2 = Visits(ctx, w2);
        Check(ctx, "world 2", v2, own, taker);
        var s2 = SaveCapture.Capture(w2, setup.Data, new SaveClock((int)(w2.GameHours / 24), (int)(w2.GameHours % 24), 0), loaded1);
        Basetown(ctx, s2, "save 2 (world 2 at the end)");
        w2.Dispose();

        // World 3: a game broken as in 1.3.0 (both new settings off), saved broken, then loaded with them on: the save is repaired.
        Broken(ctx, saveGame, own);
        Console.WriteLine(failures == 0 ? "PASS      the jailed leader stays jailed, his town stays taken, and the town holds one holder's people (both worlds); set free, he takes it back alone"
                                        : $"FAIL      {failures} check(s) failed");
        return failures == 0 ? 0 : 1;
    }

    static int failures;

    static void SetOption(World w, string name, object value)
    {
        var sys = w.Systems.FirstOrDefault(s => s.GetType().FullName == "KuoLivingWorld.PoliticsSystem");
        var options = sys?.GetType().Assembly.GetType("KuoLivingWorld.Options");
        var live = options?.GetField("Live", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)?.GetValue(null);
        var prop = live?.GetType().GetProperty(name);
        if (prop is null) { Expect(false, $"the mod's setting {name} is reachable"); return; }
        prop.SetValue(live, value);
        options!.GetMethod("Take", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)?.Invoke(null, null);
    }

    /// <summary>1.3.0's flip-back made on purpose (both 1.4.0 settings off), saved while the taker's people stand in the town given back, then
    /// that save loaded with the settings on: the taker's people are gone from the town at its next load.</summary>
    static void Broken(Ctx ctx, SaveGame start, string own)
    {
        Console.WriteLine("---- world 3: a game broken as in 1.3.0, saved, then loaded with 1.4.0's rules");
        var (w, loaded) = Open(ctx, start, "world 3");
        SetOption(w, "CaptivesStay", false);
        SetOption(w, "FreshTowns", false);
        if (!Capture(ctx, w)) { Expect(false, "world 3: the capture"); return; }
        Away(ctx, w);
        var s1 = SaveCapture.Capture(w, ctx.Setup.Data, new SaveClock((int)(w.GameHours / 24), (int)(w.GameHours % 24), 0), loaded);
        ctx.Mods.CaptureSaveData(w, s1.ModData);
        w.Dispose();
        var (wb, loadedB) = Open(ctx, s1, "world 3b");
        SetOption(wb, "CaptivesStay", false);
        SetOption(wb, "FreshTowns", false);
        var v = Visits(ctx, wb);
        string taker = FactionName(ctx.Setup.Data, ctx.Setup.Data.Sites[ctx.Home].Town.Faction);
        Console.WriteLine($"info      the 1.3.0 rules gave: {Name(ctx.Setup, v.Again.Record)} with {string.Join(", ", v.Again.People.Select(x => $"{x.Key} {x.Value}"))}");
        var broken = SaveCapture.Capture(wb, ctx.Setup.Data, new SaveClock((int)(wb.GameHours / 24), (int)(wb.GameHours % 24), 0), loadedB);
        ctx.Mods.CaptureSaveData(wb, broken.ModData);
        string? kept = v.Again.People.Keys.FirstOrDefault(k => !k.EndsWith(")", StringComparison.Ordinal) && k != taker && !Neutral(k) && v.Again.People[k] >= 10);
        wb.Dispose();
        var (wc, _) = Open(ctx, broken, "world 3c");
        SetOption(wc, "CaptivesStay", true);
        SetOption(wc, "FreshTowns", true);
        var data = ctx.Setup.Data;
        Go(ctx, wc, Player(wc), data.Sites[ctx.Home].Position);
        Until(wc, 3, () => false);
        var fixedSeen = Report(ctx, wc, "the broken save loaded with 1.4.0, home visited");
        string holder = FactionName(data, data.Sites[ctx.Home].Town.Faction);
        if (kept is null) { Console.WriteLine($"info      the broken game had no second holder's people at home to repair (record {Name(ctx.Setup, v.Again.Record)})"); }
        else Expect(fixedSeen.People.GetValueOrDefault(kept) == 0,
            $"world 3: the broken save's {kept} people ({v.Again.People[kept]} in the broken game) are gone from {holder}'s town ({fixedSeen.People.GetValueOrDefault(kept)})");
        wc.Dispose();
    }

    static void Expect(bool ok, string what)
    {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")}      {what}");
        if (!ok) failures++;
    }

    /// <summary>The town people every record of these towns has (traders, drifters, guards for hire): not a holder.</summary>
    static bool Neutral(string faction) => faction is "Tech Traders" or "Drifters" or "Vagrants" or "Shinobi Thieves" or "Mercenary Guild" or "Trade Ninjas";

    static string FactionName(PopulationData data, string? id) =>
        id is not null && data.FactionIndex(id) is var f and >= 0 ? data.Factions[f].Name : "(none)";

    /// <summary>After the visits: the leader still jailed (and in his cage when the jail town was loaded), his town still the taker's, no copy of him
    /// at home, and none of the town's former holder's people there.</summary>
    static void Check(Ctx ctx, string world, (Seen Home, Seen Jail, Seen Again) v, string own, string taker)
    {
        foreach (var s in new[] { v.Home, v.Jail, v.Again })
            Expect(s.State == UniqueState.Imprisoned, $"{world}, {s.When}: the leader is still jailed ({s.State?.ToString() ?? "no entry"})");
        Expect(v.Jail.Caged, $"{world}, jail town visited: the leader is in his cage there");
        Expect(v.Again.Record == v.Home.Record && v.Home.Record != ctx.Setup.Data.Sites[ctx.Home].Record.Id,
            $"{world}: the town changed hands once and stayed so ({Name(ctx.Setup, v.Home.Record)}, then {Name(ctx.Setup, v.Again.Record)})");
        Expect(v.Home.CopiesAtHome == 0 && v.Again.CopiesAtHome == 0, $"{world}: no free copy of the leader at home ({v.Home.CopiesAtHome}, {v.Again.CopiesAtHome})");
        foreach (var s in new[] { v.Home, v.Again })
        {
            Expect(s.People.GetValueOrDefault(own) == 0, $"{world}, {s.When}: none of the former holder's people ({own}) at home with {taker} ({s.People.GetValueOrDefault(own)})");
            // the earlier record's other people (its prisoners let out when the zone is made fresh) are gone too, as after a load
            var stray = s.People.Where(x => x.Key != taker && !x.Key.EndsWith(")", StringComparison.Ordinal) && !Neutral(x.Key)).ToList();
            Expect(stray.Count == 0, $"{world}, {s.When}: no other faction's people of the town's earlier record ({(stray.Count == 0 ? "none" : string.Join(", ", stray.Select(x => $"{x.Key} {x.Value}")))})");
        }
    }

    /// <summary>(world 1) The leader set free from his cage and back home: the town is his people's again, with none of the taker's people, and
    /// he is there once.</summary>
    static void Freed(Ctx ctx, World w, string own, string taker)
    {
        var data = ctx.Setup.Data;
        Console.WriteLine("---- world 1: the leader set free");
        Go(ctx, w, Player(w), data.Sites[ctx.Jail].Position);
        if (!Until(w, 2, () => Live(w, ctx.Leader) is { } id && Cold(w, id)?.IsImprisoned == true)) { Expect(false, "the leader is in the world in his cage to be set free"); return; }
        var lead = Live(w, ctx.Leader)!.Value;
        // The engine's own release (the cage unlocked, him put in front of it), then home: his walk home is not what this checks.
        Expect(w.Fixtures.Release(w, lead), "released from the cage");
        w.Commands.Enqueue(new DebugWake([lead]) { Tick = w.Tick });
        Until(w, 0.05, () => false);
        var spot = data.Sites[ctx.Home].Position;
        Go(ctx, w, Player(w), spot);
        w.Commands.Enqueue(new DebugTeleport([lead], new Vector3(spot.X + 30, ctx.Setup.Walk.GroundHeight(spot.X + 30, spot.Z), spot.Z)) { Tick = w.Tick });
        Until(w, 1, () => w.Uniques.Find(ctx.Leader)?.State == UniqueState.Alive);
        var free = Report(ctx, w, "freed and at home");
        Expect(free.State == UniqueState.Alive, $"set free and home, the leader reads as free ({free.State?.ToString() ?? "no entry"})");
        Go(ctx, w, Player(w), new Vector3(87500, 0, -70000));
        Until(w, 1, () => false);
        Go(ctx, w, Player(w), spot);
        Until(w, 3, () => false);
        var back = Report(ctx, w, "home visited after he came back");
        Expect(back.Record != free.Record, $"the town is his people's again ({Name(ctx.Setup, back.Record)})");
        Expect(back.People.GetValueOrDefault(taker) == 0, $"none of {taker}'s people stay at home ({back.People.GetValueOrDefault(taker)})");
        Expect(back.Copies == 1 && back.CopiesAtHome == 1, $"the leader is there once ({back.Copies} in the world, {back.CopiesAtHome} at home)");
    }

    static (World World, LoadedSave Loaded) Open(Ctx ctx, SaveGame save, string label)
    {
        var systems = StandardSystems.Build(ctx.Setup.Data, ctx.Setup.Walk, new StandardSystemOptions
        {
            SynchronousPaths = true, Extensions = ctx.Mods.Simulation, Population = new PopulationSettings { Background = false },
        }).Systems;
        var settings = new WorldSettings { Seed = 1, Threads = 2, MinPartitionSize = 32, PublishSnapshots = false, TickSeconds = 1f / 30 };
        var world = new World(settings, ctx.Setup.Walk, systems);
        s_current = world;
        ctx.Setup.Data.Relations.Reset();
        var loaded = SaveLoader.Load(world, save, ctx.Setup.Data, new SaveLoadOptions { Appearances = ctx.Setup.Data.Appearances });
        ctx.Mods.RestoreSaveData(world, save.ModData);
        Console.WriteLine($"{label,-9} loaded at day {Math.Floor(world.GameHours / 24)} {world.GameHours % 24:0.0} h, {world.Characters.Count} characters");
        return (world, loaded);
    }

    /// <summary>
    /// rescue &lt;order.json&gt; &lt;save&gt; [--leader ..] [--home ..] [--jail ..] [--jailer ..] (3.14.0): the leader's rescue raid, asked of the engine's own gate
    /// (PopulationSystem.WorldStatesPass) while nobody holds him, while a player character carries him, once he sits in another faction's jail, and in a
    /// cage of the player's; each with RescueGate's setting on and off. Runs without KUO's code mod: only the gate under test is installed.
    /// </summary>
    internal static int Rescue(string[] args)
    {
        string Arg(string name, string or) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : or;
        string leader = Arg("--leader", "2757496-Bele'coz.mod"), homeId = Arg("--home", "2757481-Bele'coz.mod"), jailName = Arg("--jail", "Admag"), jailer = Arg("--jailer", "11624-Dialogue (10).mod");
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        var lo = LoadOrder.BaseGame(install);
        lo.Entries.AddRange(order.GetProperty("mods").EnumerateArray().Append(order.GetProperty("kuo"))
            .Select(m => new LoadOrderEntry(m.GetProperty("name").GetString()!, Path.GetFullPath(m.GetProperty("path").GetString()!))));
        var setup = Determinism.LoadSetup(install, lo);
        var mods = ModHost.Load(new ModHostOptions([], setup.Db, setup.Data, () => s_current));
        int Site(Func<Meitou.Simulation.Population.TownSite, bool> f) => setup.Data.Sites.FirstOrDefault(f)?.Index ?? -1;
        var ctx = new Ctx(setup, mods, null!, leader, Site(s => s.Record.Id == homeId), Site(s => s.Record.Name == jailName), setup.Data.FactionIndex(jailer));
        if (ctx.Home < 0 || ctx.Jail < 0 || ctx.JailFaction < 0) { Console.Error.WriteLine($"not found: {ctx.Home} {ctx.Jail} {ctx.JailFaction}"); return 2; }
        var harmony = new HarmonyLib.Harmony("kuo.check.rescue");
        Console.WriteLine($"gate      {RescueGate.Install(harmony, setup.Db)}, {RescueGate.Leaders.Count} raids");
        int failed = 0;
        void Say(World w, string when, bool on, bool off)
        {
            bool Ask(bool setting) { Options.Live.RescuesNeedCaptive = setting; Options.Take(); return EaseRun.GateSays(w, setup.Db, leader); }
            var e = w.Uniques.Find(leader);
            bool gotOn = Ask(true), gotOff = Ask(false);
            bool ok = gotOn == on && gotOff == off;
            if (!ok) failed++;
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}      {when}: rescue may come {gotOn} (setting off: {gotOff}); registry {e?.State}, the player's doing {e?.Player}");
        }
        var (w, _) = Open(ctx, SaveGame.Load(SaveFolder.Open(Path.GetFullPath(args[1]))), "rescue");
        Say(w, "a new day, nobody took him", false, false);
        CarriedStep = () => { Until(w, 0.2, () => false); Say(w, "carried by a player character", true, true); };
        try { if (!Capture(ctx, w)) return 1; }
        finally { CarriedStep = null; }
        Say(w, "handed to another faction's jail", false, true);
        // the same cage, now the player's own
        var lead = Live(w, leader)!.Value;
        var cage = w.Fixtures.Find(Cold(w, lead)!.InWhat!)!;
        int owner = cage.Owner;
        cage.Owner = w.Player.Faction;
        Say(w, "in a cage the player owns", true, true);
        cage.Owner = owner;
        Away(ctx, w);
        Say(w, "his jail town unloaded", false, true);
        Console.WriteLine($"{(failed == 0 ? "PASS" : "FAIL")}      rescue raids need their leader held");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>Run by <see cref="Capture"/> while the player character carries the leader (the rescue check).</summary>
    static Action? CarriedStep;

    /// <summary>Knocks the leader out at home, a player character picks him up, carries him to the jail town and puts him in a cage of the jailer there.</summary>
    static bool Capture(Ctx ctx, World w)
    {
        var people = Player(w);
        if (people.Count == 0) { Console.WriteLine("FAIL      no player character"); return false; }
        var carrier = people[0];
        Go(ctx, w, people, ctx.Setup.Data.Sites[ctx.Home].Position);
        if (!Until(w, 6, () => Live(w, ctx.Leader) is not null)) { Console.WriteLine("FAIL      the leader never came into the world at home"); Report(ctx, w, "home"); return false; }
        var lead = Live(w, ctx.Leader)!.Value;
        Report(ctx, w, "the leader in the world at home");
        // (3.14.0) both to an empty stretch of land: at home his guards beat the carrier and carry him off
        var empty = new Vector3(87500, ctx.Setup.Walk.GroundHeight(87500, -70000), -70000);
        for (int k = 0; k < 12 && (k == 0 || Cold(w, lead)?.Medical?.Incapacitated != true || Cold(w, carrier)?.Medical?.Incapacitated == true || Vector3.Distance(Pos(w, lead), Pos(w, carrier)) > 10); k++)
        {
            w.Commands.Enqueue(new DebugKnockOut([lead], 200000) { Tick = w.Tick });
            w.Commands.Enqueue(new DebugTeleport([lead], empty) { Tick = w.Tick });
            Go(ctx, w, people, empty + new Vector3(1.5f, 0, 0));
            w.Commands.Enqueue(new DebugHeal(people) { Tick = w.Tick });
            Until(w, 0.02, () => false);
            Console.WriteLine($"step      try {k + 1}: leader down {Cold(w, lead)?.Medical?.Incapacitated} at {Pos(w, lead)}, carrier down {Cold(w, carrier)?.Medical?.Incapacitated} at {Pos(w, carrier)}");
        }
        w.Commands.Enqueue(new PickUpOrder([carrier], lead) { Tick = w.Tick });
        if (!Until(w, 0.5, () => Cold(w, carrier)?.Carrying == lead)) { foreach (var m in w.TakeMessages()) Console.WriteLine($"message   {m}"); Console.WriteLine($"FAIL      the player character did not pick the leader up: carrier down {Cold(w, carrier)?.Medical?.Incapacitated}, dead {Cold(w, carrier)?.Medical?.Dead}, at {Pos(w, carrier)}, leader down {Cold(w, lead)?.Medical?.Incapacitated}, at {Pos(w, lead)}"); return false; }
        Console.WriteLine($"step      {Cold(w, carrier)!.Name} carries {Cold(w, lead)!.Name}");
        CarriedStep?.Invoke();
        // The rest of the player's people stay at home a moment (as a player walks off with the body); then all go to the jail town.
        Go(ctx, w, people, ctx.Setup.Data.Sites[ctx.Jail].Position);
        Until(w, 1, () => false);
        Fixture? chosen = null;
        Until(w, 2, () => (chosen = FreeCage(ctx, w)) is not null);
        if (chosen is null) { Console.WriteLine("FAIL      no free cage of the jailer in the jail town"); return false; }
        foreach (var m in w.TakeMessages()) Console.WriteLine($"message   {m}");
        Console.WriteLine($"step      cage {chosen.Id} in {chosen.Building} (owner {ctx.Setup.Data.Factions[chosen.Owner].Name}); carrier still carrying the leader: " +
                          $"{Cold(w, carrier)!.Carrying == lead}, leader {Vector3.Distance(Pos(w, lead), Pos(w, carrier)):0.0} from the carrier");
        // The put-in step as the engine's put-in task makes it at the cage (ArrestSystem.StepCaging, its AtCage branch: let go, Imprison with the game's
        // prison time, the bounty claim, the deed), the walk up to the cage left out: headless worlds have no building floors to walk up to it on.
        var carry = w.Systems.OfType<Meitou.Simulation.Carrying.CarrySystem>().First();
        var arrest = w.Systems.OfType<ArrestSystem>().First();
        w.Characters.TryResolveNext(carrier, out int cs);
        w.Characters.TryResolveNext(lead, out int ls);
        carry.LetGo(w, cs);
        bool put = w.Fixtures.Imprison(w, lead, chosen, ctx.Setup.Data.Bodies.Constants.PrisonTime, carrier);
        int paid = put ? arrest.Claim(w, cs, lead, chosen) : 0;
        if (put) arrest.Deeds?.Caged(w, cs, ls);
        Until(w, 0.05, () => false);
        foreach (var m in w.TakeMessages()) Console.WriteLine($"message   {m}");
        if (!put || Cold(w, lead)?.IsImprisoned != true) { Console.WriteLine("FAIL      the leader was not caged"); return false; }
        Console.WriteLine($"step      bounty paid {paid}");
        var c = Cold(w, lead)!;
        Console.WriteLine($"step      caged in {c.InWhat}: sentence {c.SentenceLength:0} h, money now {w.Player.Money}");
        Until(w, 0.2, () => false);
        Report(ctx, w, "caged");
        return true;
    }

    /// <summary>The player's people go far from every town and stay there two game hours (the jail town and the home town unload).</summary>
    static void Away(Ctx ctx, World w)
    {
        Go(ctx, w, Player(w), new Vector3(87500, 0, -70000));
        Until(w, 2, () => false);
        Report(ctx, w, "after the walk-away");
    }

    /// <summary>Home town (until its record changes, at most 6 h), the jail town (2 h), the home town again (3 h).</summary>
    static (Seen Home, Seen Jail, Seen Again) Visits(Ctx ctx, World w)
    {
        var data = ctx.Setup.Data;
        string? before = data.Sites[ctx.Home].Replacement?.Id;
        Go(ctx, w, Player(w), data.Sites[ctx.Home].Position);
        Until(w, 6, () => data.Sites[ctx.Home].Replacement?.Id != before);
        Until(w, 0.5, () => false);
        var home = Report(ctx, w, "home visited");
        Go(ctx, w, Player(w), data.Sites[ctx.Jail].Position);
        Until(w, 2, () => false);
        var jail = Report(ctx, w, "jail town visited");
        Go(ctx, w, Player(w), new Vector3(87500, 0, -70000));
        Until(w, 1, () => false);
        Go(ctx, w, Player(w), data.Sites[ctx.Home].Position);
        Until(w, 3, () => false);
        var again = Report(ctx, w, "home visited again");
        return (home, jail, again);
    }

    sealed record Seen(string When, UniqueState? State, int Copies, int CopiesAtHome, bool Caged, string Record, Dictionary<string, int> People);

    static Seen Report(Ctx ctx, World w, string when)
    {
        var data = ctx.Setup.Data;
        var e = w.Uniques.Find(ctx.Leader);
        string entry = e is null ? "NO ENTRY (reads as alive, free to be made again)" : $"state {e.State}, claimed {e.Claimed}, player {e.Player}, in the world {!e.Handle.IsNone}";
        Console.WriteLine($"at        day {Math.Floor(w.GameHours / 24)} {w.GameHours % 24:00.0} h: {when}");
        Console.WriteLine($"  leader  {entry}");
        int copies = 0, copiesAtHome = 0;
        bool caged = false;
        for (int i = 0; i < w.Characters.HighWater; i++)
        {
            if (!w.Characters.Next[i].Alive || w.Characters.Cold(i) is not { } c || c.RecordId != ctx.Leader) continue;
            copies++;
            var at = w.Characters.Next[i].Position;
            if (Nearest(data, at) == data.Sites[ctx.Home].Record.Name && !c.IsImprisoned) copiesAtHome++;
            if (c.IsImprisoned && c.InWhat is not null && Nearest(data, at) == data.Sites[ctx.Jail].Record.Name) caged = true;
            var sq = w.Squads.Find(c.SquadId);
            var p = sq is null ? null : w.Platoons.Find(sq.PlatoonId);
            Console.WriteLine($"  copy    {c.Name} at {at.X:0},{at.Z:0} ({Nearest(data, at)}), imprisoned {c.IsImprisoned} in {c.InWhat ?? "-"}, carried {!c.CarriedBy.IsNone}, " +
                              $"squad {c.SquadId} {Platoon(data, p)}");
        }
        foreach (var p in w.Platoons.All.Where(p => p.TemplateId.Length > 0 && Holds(p, ctx.Leader)))
            Console.WriteLine($"  platoon {Platoon(data, p)} state {p.State}");
        Console.WriteLine($"  copies  {copies} in the world");
        var site = data.Sites[ctx.Home];
        Console.WriteLine($"  home    {site.Record.Name}: record {site.Replacement?.Id ?? "(its own)"} {(site.Replacement is { } r ? Name(ctx.Setup, r.Id) : "")}, faction {site.Town.Faction}");
        var near = new Dictionary<string, int>();
        var tmpl = new Dictionary<string, int>();
        for (int i = 0; i < w.Characters.HighWater; i++)
        {
            if (!w.Characters.Next[i].Alive || w.Characters.Cold(i) is not { IsPlayer: false } c) continue;
            var at = w.Characters.Next[i].Position;
            if (Vector2.Distance(new(at.X, at.Z), new(site.Position.X, site.Position.Z)) > 2500) continue;
            string f = c.Faction >= 0 && c.Faction < data.Factions.Count ? data.Factions[c.Faction].Name : "?";
            // the town's own people (a squad of this town, or a platoon whose home it is); the rest pass by
            var sq = w.Squads.Find(c.SquadId);
            int origin = sq is null ? -1 : sq.Town >= 0 ? sq.Town : w.Platoons.Find(sq.PlatoonId)?.Origin ?? -1;
            if (origin != ctx.Home) f += " (passing)";
            else if (c.IsImprisoned) f += " (jailed here)";
            near[f] = near.GetValueOrDefault(f) + 1;
            if (origin == ctx.Home && !c.IsImprisoned && sq is not null)
            {
                var pl = w.Platoons.Find(sq.PlatoonId);
                string key = $"{f}: squad template {sq.TemplateId} ({Name(ctx.Setup, sq.TemplateId)}), platoon {(pl is null ? "none" : $"{pl.Id} template {pl.TemplateId} saved {pl.Saved is not null}")}";
                tmpl[key] = tmpl.GetValueOrDefault(key) + 1;
            }
        }
        string holderName = FactionName(data, site.Town.Faction);
        foreach (var (k, n) in tmpl.Where(x => !x.Key.StartsWith(holderName + ":", StringComparison.Ordinal) && !Neutral(x.Key[..x.Key.IndexOf(':')]))
                     .OrderByDescending(x => x.Value)) Console.WriteLine($"  tmpl    {n} x {k}");
        Console.WriteLine($"  people  at home: {(near.Count == 0 ? "none loaded" : string.Join(", ", near.OrderByDescending(x => x.Value).Select(x => $"{x.Key} {x.Value}")))}");
        return new Seen(when, e?.State, copies, copiesAtHome, caged, site.Replacement?.Id ?? site.Record.Id, near);
    }

    static void Basetown(Ctx ctx, SaveGame s, string label)
    {
        foreach (var p in s.Platoons)
            foreach (var c in p.Characters)
                if (c.RecordId == ctx.Leader)
                    Console.WriteLine($"save      {label}: platoon '{p.Name}' basetown {p.Record.Strings.GetValueOrDefault("basetown", "(unset)")} " +
                                      $"({Name(ctx.Setup, p.Record.Strings.GetValueOrDefault("basetown", ""))}), meitou basetown {p.Record.Bools.GetValueOrDefault(SavedPlatoon.BaseTownKey)}");
        Console.WriteLine($"save      {label}: home town record in the save: {ctx.Setup.Data.Sites[ctx.Home].Replacement?.Id ?? "(its own)"}");
    }

    static bool Holds(Platoon p, string leader) =>
        p.Saved?.Members.Any(m => m.Source.RecordId == leader) == true || p.Stored?.Members.Any(m => m.Cold.RecordId == leader) == true;

    static string Platoon(PopulationData data, Platoon? p) => p is null ? "(no platoon)" :
        $"platoon {p.Id} of {(p.Origin >= 0 && p.Origin < data.Sites.Count ? data.Sites[p.Origin].Record.Name : "none")}, persistent {p.Persistent}, pinned {p.Pinned}, " +
        $"from a save {p.Saved is not null}, stored {p.Stored is not null}, refused (home replaced) {p.ReplacedHome}, imprisoned {p.Imprisoned}";

    static Fixture? FreeCage(Ctx ctx, World w)
    {
        var at = ctx.Setup.Data.Sites[ctx.Jail].Position;
        return w.Fixtures.All.Where(f => f.Kind == FixtureKind.Cage && f.Owner == ctx.JailFaction && FixtureRegistry.IsFree(w.Characters, f))
            .OrderBy(f => Vector2.Distance(new(f.Position.X, f.Position.Z), new(at.X, at.Z))).FirstOrDefault();
    }

    static string Nearest(PopulationData data, Vector3 at) =>
        data.Sites.OrderBy(s => Vector2.Distance(new(s.Position.X, s.Position.Z), new(at.X, at.Z))).First().Record.Name;

    static string Name(Determinism.Setup s, string id) => s.Db.Find(id)?.Name ?? id;

    internal static List<CharacterId> Player(World w)
    {
        var people = new List<CharacterId>();
        for (int i = 0; i < w.Characters.HighWater; i++)
            if (w.Characters.Next[i].Alive && w.Characters.Cold(i) is { IsPlayer: true }) people.Add(w.Characters.IdOf(i));
        return people;
    }

    static CharacterId? Live(World w, string leader) => w.Uniques.Find(leader) is { Handle.IsNone: false } e ? e.Handle : null;

    static CharacterCold? Cold(World w, CharacterId id) => w.Characters.TryResolveNext(id, out int s) ? w.Characters.Cold(s) : null;

    static Vector3 Pos(World w, CharacterId id) => w.Characters.TryResolveNext(id, out int s) ? w.Characters.Next[s].Position : Vector3.Zero;

    static void Go(Ctx ctx, World w, List<CharacterId> people, Vector3 to)
    {
        var spot = new Vector3(to.X, ctx.Setup.Walk.GroundHeight(to.X, to.Z), to.Z);
        w.Commands.Enqueue(new DebugTeleport(people, spot) { Tick = w.Tick });
        w.Commands.Enqueue(new FocusCommand(spot) { Tick = w.Tick });
    }

    /// <summary>Runs ticks for at most <paramref name="hours"/> game hours, or until <paramref name="done"/>; engine faults are printed and skipped.</summary>
    internal static bool Until(World w, double hours, Func<bool> done)
    {
        double end = w.GameHours + hours;
        int faults = 0;
        while (w.GameHours < end)
        {
            try { w.RunTick(); }
            catch (Exception e)
            {
                var inner = e is AggregateException ae ? ae.Flatten().InnerExceptions[0] : e.InnerException ?? e;
                if (++faults <= 3) Console.WriteLine($"fault     {inner.GetType().Name}: {inner.Message} {inner.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}");
                if (faults > 50) return false;
            }
            if (done()) return true;
        }
        return done();
    }
}
