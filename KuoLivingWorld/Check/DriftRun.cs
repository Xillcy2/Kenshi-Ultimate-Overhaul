using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using KuoLivingWorld;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace KuoLivingWorldCheck;

/// <summary>
/// drift &lt;order.json&gt; (3.15.0): the player reports of 2026-12-23 in a new game with the code mod as it ships, asked of the engine itself
/// (PopulationSystem.CheckOverrides, PlayerRelations.Event). Each rule is run with its setting off first, which must show the reported fault, then on.
/// order.json's <c>after</c> (optional): mods loaded after the overhaul, such as Reactive World.
/// </summary>
static class DriftRun
{
    static World? s_current;
    static int fails, passes;
    static void Line(bool ok, string what) { if (ok) passes++; else fails++; Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}"); }

    internal static int Run(string[] args)
    {
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        LoadOrderEntry Entry(JsonElement m) => new(m.GetProperty("name").GetString()!, Path.GetFullPath(m.GetProperty("path").GetString()!));
        var lo = LoadOrder.BaseGame(install);
        lo.Entries.AddRange(order.GetProperty("mods").EnumerateArray().Append(order.GetProperty("kuo")).Select(Entry));
        if (order.TryGetProperty("after", out var after)) lo.Entries.AddRange(after.EnumerateArray().Select(Entry));
        string kuo = Path.GetFullPath(order.GetProperty("kuo").GetProperty("path").GetString()!);
        var mod = new ModInfo(Path.GetFileName(Path.GetDirectoryName(kuo)!), kuo, ModSource.Local);
        // the data phase as the game runs it (My Faction's records)
        ModHost? host = null;
        var db = GameDatabase.Load(lo, d => { host = ModHost.Prepare([mod]); host.EditData(d, new HashSet<string>(StringComparer.Ordinal) { mod.Name }); });
        var setup = Determinism.SetupFrom(install, lo, db);
        var mods = host!;
        mods.Start(new ModHostOptions([mod], setup.Db, setup.Data, () => s_current));
        foreach (var n in mods.Notices) Console.WriteLine($"mods      {n}");
        if (mods.Mods.Count == 0) { Console.WriteLine("FAIL      the code mod did not load"); return 1; }
        var systems = StandardSystems.Build(setup.Data, setup.Walk, new StandardSystemOptions
        {
            SynchronousPaths = true, Extensions = mods.Simulation, Population = new PopulationSettings { Background = false },
        }).Systems;
        using var w = new World(new WorldSettings { Seed = 1, Threads = 2, MinPartitionSize = 32, PublishSnapshots = false, TickSeconds = 1f / 30 }, setup.Walk, systems);
        s_current = w;
        setup.Data.Relations.Reset();
        NewGame.Begin(w, setup.Db);
        for (int i = 0; i < 3; i++) w.RunTick();

        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        var sys = w.Systems.First(s => s.GetType().FullName == "KuoLivingWorld.PoliticsSystem");
        var optionsType = sys.GetType().Assembly.GetType("KuoLivingWorld.Options")!;
        void Set(string name, bool on)
        {
            optionsType.GetProperty(name, Any)!.SetValue(optionsType.GetField("Live", Any)!.GetValue(null), on);
            optionsType.GetMethod("Take", Any)!.Invoke(null, null);
        }
        var game = sys.GetType().GetProperty("Game", Any)!.GetValue(sys)!;
        var chronicle = sys.GetType().GetField("Chronicle", Any)!.GetValue(sys)!;
        string? Says(int site) => (string?)game.GetType().GetMethod("SiteNext", Any)!.Invoke(game, [site]);
        string? Holder(int site) { var h = chronicle.GetType().GetMethod("HoldingNow", Any)!.Invoke(chronicle, [game, site])!; return (string?)h.GetType().GetProperty("Faction")!.GetValue(h); }

        var pop = w.Systems.OfType<PopulationSystem>().First();
        var facts = Facts.From(FactsFile.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(kuo)!, "kuo-world.json"))), id => setup.Db.Find(id) is not null);
        string Version(int s) => setup.Data.Sites[s].Replacement?.Id ?? setup.Data.Sites[s].Record.Id;
        string Name(string? id) => id is null ? "-" : setup.Db.Find(id)?.Name ?? id;
        var switchable = AccessTools.Method(typeof(PopulationSystem), "Switchable");
        bool Loaded(int s) => !(bool)switchable.Invoke(pop, [w, s, false])!;      // in the world now (the start's own town): the engine leaves it as it is
        // the town as the engine leaves it after its loads: asked until it settles (at most 4), and what the chronicle foretold before the first
        (string Version, bool Settled, bool Agree, string Foretold) Ask(int s)
        {
            string foretold = Says(s) ?? Version(s);
            int n = 0;
            bool first = pop.CheckOverrides(w, s);
            bool agree = Version(s) == foretold;
            while (first && ++n < 4 && pop.CheckOverrides(w, s)) { }
            return (Version(s), n < 4, agree, foretold);
        }
        void Unique(string id, bool dead) { if (dead) w.Uniques.Died(id, byPlayer: true); else w.Uniques.Freed(id); }

        var towns = Enumerable.Range(0, setup.Data.Sites.Count).Where(s => facts.TownsByRecord.ContainsKey(setup.Data.Sites[s].Record.Id)).ToList();
        // My Faction's version of each town, and the marker whose death says the player took it
        var mine = new Dictionary<int, (string Version, string Marker)>();
        foreach (int s in towns)
            foreach (var l in setup.Db.Find(setup.Data.Sites[s].Record.Id)!.GetReferences("override town"))
            {
                if (!l.TargetStringId.Contains("yFaction.mod") || setup.Db.Find(l.TargetStringId) is not { } r) continue;
                foreach (var g in TownData.From(r).WorldState)
                    if (WorldEventStateData.From(setup.Db, setup.Db.Find(g.Id)!) is { NpcIs: [var one, ..] }) mine[s] = (l.TargetStringId, one.Character);
                    else if (WorldEventStateData.From(setup.Db, setup.Db.Find(g.Id)!) is { NpcIsNot: [var isNot, ..] }) mine[s] = (l.TargetStringId, isNot.Character);
            }
        bool Known(int s, string v) => facts.Holdings[setup.Data.Sites[s].Record.Id].ContainsKey(v) || mine.TryGetValue(s, out var m) && m.Version == v;
        Line(mine.Count > 0, $"{towns.Count} towns of the overhaul, {mine.Count} the player can take");

        if (args.Contains("--visit")) return Visit();

        // ---- taken towns stay taken
        var lords = TownKeep.Lords.Values.Where(id => setup.Db.Find(id) is not null).ToList();
        foreach (var l in lords) Unique(l, true);
        foreach (var m in mine.Values) Unique(m.Marker, true);
        w.RunTick();
        var free = mine.Keys.Where(s => !Loaded(s)).ToList();
        Set("TakenStays", false);
        var lost = free.Where(s => !Known(s, Ask(s).Version)).ToList();
        bool other = order.TryGetProperty("after", out _);
        Line(other ? lost.Count > 0 : lost.Count == 0, $"setting off, every town taken by the player, the cannibal lords dead: {lost.Count} of {free.Count} towns turn into another mod's version" + (lost.Count > 0 ? $" ({string.Join(", ", lost.Take(6).Select(s => $"{setup.Data.Sites[s].Record.Name}: {Name(Version(s))}"))})" : ""));
        if (lost.Count > 0)
        {
            var named = lost.Where(s => setup.Db.Find(Version(s))!.GetReferences("faction") is [_, ..]).ToList();
            Set("TakenStays", false);
            Line(named.All(s => Says(s) is not null || Holder(s) == setup.Db.Find(Version(s))!.GetReferences("faction")[0].TargetStringId),
                $"the chronicle and a siege name the people who really hold such a town ({named.Count}; {string.Join(", ", named.Take(3).Select(s => Name(Holder(s))).Distinct())})");
        }
        var before = free.ToDictionary(s => s, Version);
        Set("TakenStays", true);
        w.RunTick();
        var asked = free.ToDictionary(s => s, Ask);
        var not = free.Where(s => asked[s].Version != mine[s].Version).ToList();
        var notBack = lost.Where(not.Contains).ToList();
        Line(notBack.Count == 0, $"setting on: all {lost.Count} of them come back to the player" + (notBack.Count > 0 ? $"; NOT {string.Join(", ", notBack.Select(s => Name(asked[s].Version)))}" : ""));
        Line(not.All(s => Known(s, asked[s].Version) && before[s] == asked[s].Version), $"  the other towns are as with the setting off ({not.Count} not the player's version)" + (not.Count > 0 ? $": {string.Join(", ", not.Take(5).Select(s => $"{setup.Data.Sites[s].Record.Name} {Name(asked[s].Version)}"))}" : ""));
        Line(asked.Values.All(a => a.Settled), "  no town goes back and forth");
        var disagree = free.Where(s => !asked[s].Agree).ToList();
        Line(disagree.Count == 0, $"  the chronicle foretells the same version ({disagree.Count} differ)" + string.Concat(disagree.Select(s => $"; {setup.Data.Sites[s].Record.Name} (site {s}) {Name(before[s])} -> {Name(asked[s].Version)}, foretold {Name(asked[s].Foretold)}")));

        // ---- cannibal tribes and each other's towns (with only the overhaul's own versions)
        foreach (var m in mine.Values) Unique(m.Marker, false);
        foreach (var l in lords) Unique(l, false);
        var tribal = free.Where(s => facts.TownsByRecord[setup.Data.Sites[s].Record.Id].Faction is { } f && TownKeep.Lords.TryGetValue(f, out var l) && lords.Contains(l)).ToList();
        if (!other && lords.Count == 4 && tribal.Count > 0)
        {
            string Holds(int s) => facts.Holdings[setup.Data.Sites[s].Record.Id].TryGetValue(Version(s), out var h) ? h.Faction ?? "ruins" : "?";
            var on = new Dictionary<int, string>(); var off = new Dictionary<int, string>(); var all = new Dictionary<int, string>();
            bool settled = true, agree = true, alive = true;
            void Each(Dictionary<int, string> into, Action<string> kill)
            {
                foreach (var g in tribal.GroupBy(s => TownKeep.Lords[facts.TownsByRecord[setup.Data.Sites[s].Record.Id].Faction!]))
                {
                    foreach (var l in lords) Unique(l, false);
                    kill(g.Key);
                    foreach (int s in g) pop.ApplyTownVersion(w, s, null);
                    w.RunTick();
                    foreach (int s in g) { var a = Ask(s); settled &= a.Settled; agree &= a.Agree; into[s] = Holds(s); }
                }
            }
            Set("TribesInherit", true);
            Each(on, l => Unique(l, true));
            Each(all, l => lords.ForEach(x => Unique(x, true)));
            settled = agree = true;
            Set("TribesInherit", false);
            Each(off, l => Unique(l, true));
            foreach (var l in lords) Unique(l, false);
            foreach (int s in tribal) pop.ApplyTownVersion(w, s, null);
            w.RunTick();
            alive = tribal.All(s => !pop.CheckOverrides(w, s));
            int tribe = on.Values.Count(TownKeep.Lords.ContainsKey);
            Line(tribe > 0, $"setting on (as before), only the town's own lord dead: {tribe} of {tribal.Count} cannibal towns go to another tribe");
            string Own(int s) => facts.TownsByRecord[setup.Data.Sites[s].Record.Id].Faction!;
            var bad = tribal.Where(s => TownKeep.Lords.ContainsKey(off[s]) && off[s] != Own(s)).ToList();
            Line(bad.Count == 0, $"setting off: none does, {off.Count(x => x.Value == Own(x.Key))} stay with a second lord of their own ({string.Join(", ", off.Values.GroupBy(x => x).Select(g => $"{g.Count()} {Name(g.Key)}"))})" + string.Concat(bad.Select(s => $"; NOT {setup.Data.Sites[s].Record.Name}: {Name(Version(s))}")));
            var odd = tribal.Where(s => off[s] != all[s] && off[s] != Own(s)).ToList();
            Line(odd.Count == 0, "  each goes where it goes today once all four lords are gone" + string.Concat(odd.Select(s => $"; {setup.Data.Sites[s].Record.Name}: {Name(off[s])}, not {Name(all[s])}")));
            Line(settled && agree, $"  no town goes back and forth ({settled}), and the chronicle foretells the same ({agree})");
            Line(alive, "  with every lord alive no town changes");
            Set("TribesInherit", true);
        }

        // ---- the Drifters
        var rel = setup.Data.Relations;
        int d = rel.IndexOf(DrifterPeace.Drifters), player = w.Player.Faction;
        void Blows(int victim, int doer) { for (int i = 0; i < 12; i++) PlayerRelations.Event(w, rel, victim, doer, RelationEventKind.Killed, 1, CharacterId.None, CharacterId.None); }
        foreach (var id in new[] { "Tech Hunters", "Skeletons" })
        {
            int f = setup.Data.Factions.ToList().FindIndex(x => x.Name == id);
            if (f < 0) { Console.WriteLine($"          no faction named {id}"); continue; }
            float start = rel.Get(f, d);
            Set("DriftersNeutral", false);
            Blows(f, d);
            float spoiled = rel.Get(f, d);
            Line(rel.IsHostile(f, d), $"setting off: a Drifter escort's kills turn {id} on every Drifter ({start:0} to {spoiled:0})");
            Set("DriftersNeutral", true);
            ((IWorldReady)sys).Ready(w, true);
            Line(rel.Get(f, d) == start, $"setting on: a load puts it right ({rel.Get(f, d):0})");
            Blows(f, d); Blows(d, f);
            PlayerRelations.DeclareWar(w, rel, f, d, CharacterId.None);
            PlayerRelations.Add(w, rel, f, d, -50, new RelationCause(RelationCauseType.Dialogue));
            Line(rel.Get(f, d) == start && !rel.AtWar(f, d), $"  the same kills, words and a war leave it so ({rel.Get(f, d):0})");
            float you = rel.Get(f, player);
            Blows(f, player);
            Line(rel.Get(f, player) < you, $"  the player's own standing with them still falls ({you:0} to {rel.Get(f, player):0})");
        }
        float mineBefore = rel.Get(d, player);
        Blows(d, player);
        float withOn = rel.Get(d, player);
        rel.Set(d, player, mineBefore);
        Set("DriftersNeutral", false);
        Blows(d, player);
        Line(rel.Get(d, player) == withOn, $"  the Drifters' standing with the player is the same with the setting on or off ({withOn:0})");
        Set("DriftersNeutral", true);
        // --visit: the report as it was played. The Meat Lord dead and his town taken; it loads as another mod's version, its people come in; the
        // player leaves, and with the setting on comes back: the town is the player's, and the other mod's people are gone from it.
        int Visit()
        {
            int s = towns.First(x => setup.Data.Sites[x].Record.Name == args[Array.IndexOf(args, "--visit") + 1]);
            var at = setup.Data.Sites[s].Position;
            var you = JailRun.Player(w);
            void Go(System.Numerics.Vector3 to)
            {
                var spot = new System.Numerics.Vector3(to.X, setup.Walk.GroundHeight(to.X, to.Z), to.Z);
                w.Commands.Enqueue(new DebugTeleport(you, spot) { Tick = w.Tick });
                w.Commands.Enqueue(new FocusCommand(spot) { Tick = w.Tick });
            }
            Dictionary<string, int> People()
            {
                var all = new Dictionary<string, int>();
                float r = setup.Data.Sites[s].Town.Radius;
                for (int i = 0; i < w.Characters.HighWater; i++)
                    if (w.Characters.Next[i].Alive && w.Characters.Cold(i) is { IsPlayer: false } c && c.Faction >= 0
                        && System.Numerics.Vector2.Distance(new(w.Characters.Next[i].Position.X, w.Characters.Next[i].Position.Z), new(at.X, at.Z)) <= r)
                        all[setup.Data.Factions[c.Faction].Name] = all.GetValueOrDefault(setup.Data.Factions[c.Faction].Name) + 1;
                return all;
            }
            string Show(Dictionary<string, int> p) => string.Join(", ", p.OrderByDescending(x => x.Value).Take(6).Select(x => $"{x.Value} {x.Key}"));
            Unique(TownKeep.Lords.GetValueOrDefault(facts.TownsByRecord[setup.Data.Sites[s].Record.Id].Faction!, "50519-rebirth.mod"), true);
            Unique(mine[s].Marker, true);
            Set("TakenStays", false);
            w.RunTick();
            var town = at + new System.Numerics.Vector3(setup.Data.Sites[s].Town.Radius * 0.7f, 0, 0);
            Go(town);
            JailRun.Until(w, 1.5, () => false);
            var p1 = People();
            string theirs = setup.Db.Find(TownKeepHolder(Version(s)) ?? "")?.Name ?? "?";
            Line(!Known(s, Version(s)) && p1.GetValueOrDefault(theirs) > 0, $"setting off, the first visit: {Name(Version(s))}, {Show(p1)}");
            Go(new System.Numerics.Vector3(87500, 0, -70000));
            JailRun.Until(w, 1.5, () => false);
            Set("TakenStays", true);
            w.RunTick();
            Go(town);
            JailRun.Until(w, 1.5, () => false);
            var p2 = People();
            Line(Version(s) == mine[s].Version, $"setting on, the next visit: {Name(Version(s))}, {Show(p2)}");
            Line(p2.GetValueOrDefault(theirs) == 0, $"  none of the {theirs} are left in it ({p2.GetValueOrDefault(theirs)})");
            string own = setup.Db.Find(setup.Db.Find(mine[s].Version)!.GetReferences("faction")[0].TargetStringId)!.Name;
            Line(p2.GetValueOrDefault(own) > 0, $"  the player's own garrison is ({p2.GetValueOrDefault(own)} {own})");
            Console.WriteLine($"{(fails == 0 ? "PASS" : "FAIL")}      drift visit: {passes} checks passed, {fails} failed");
            s_current = null;
            return fails == 0 ? 0 : 1;
        }
        string? TownKeepHolder(string v) => setup.Db.Find(v)?.GetReferences("faction") is [var f, ..] ? f.TargetStringId : null;

        Console.WriteLine($"{(fails == 0 ? "PASS" : "FAIL")}      drift: {passes} checks passed, {fails} failed");
        s_current = null;
        return fails == 0 ? 0 : 1;
    }
}
