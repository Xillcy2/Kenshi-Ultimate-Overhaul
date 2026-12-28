using System.Collections;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using KuoLivingWorld;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace KuoLivingWorldCheck;

/// <summary>
/// settle &lt;order.json&gt; --scan | --rules | --play &lt;n&gt; (3.16.0, "is there a way to settle ruined structures?"): settling ruins with the player's own
/// faction, with the code mod as it ships. --scan: every town that can lie in ruins is put there by its own table, then settled: the engine must
/// give each to the player. --rules: the clock alone (Conquest.Step). --play: one ruin from the button to the garrison, through the mod's system.
/// </summary>
static class SettleRun
{
    static World? s_current;
    static int fails, passes;
    static void Line(bool ok, string what) { if (ok) passes++; else fails++; Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}"); }
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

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
        ModHost? host = null;
        var db = GameDatabase.Load(lo, d => { host = ModHost.Prepare([mod]); host.EditData(d, new HashSet<string>(StringComparer.Ordinal) { mod.Name }); });
        var setup = Determinism.SetupFrom(install, lo, db);
        host!.Start(new ModHostOptions([mod], setup.Db, setup.Data, () => s_current));
        if (host.Mods.Count == 0) { Console.WriteLine("FAIL      the code mod did not load"); return 1; }
        var asm = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetType("KuoMyFaction.Conquest") != null);
        Type T(string n) => asm.GetType("KuoMyFaction." + n)!;
        if (args.Contains("--rules")) return Rules(T);

        var systems = StandardSystems.Build(setup.Data, setup.Walk, new StandardSystemOptions
        {
            SynchronousPaths = true, Extensions = host.Simulation, Population = new PopulationSettings { Background = false },
        }).Systems;
        using var w = new World(new WorldSettings { Seed = 1, Threads = 2, MinPartitionSize = 32, PublishSnapshots = false, TickSeconds = 1f / 30 }, setup.Walk, systems);
        s_current = w;
        setup.Data.Relations.Reset();
        NewGame.Begin(w, setup.Db);
        for (int i = 0; i < 3; i++) w.RunTick();

        var sys = w.Systems.First(s => s.GetType().FullName == "KuoLivingWorld.PoliticsSystem");
        var game = sys.GetType().GetProperty("Game", Any)!.GetValue(sys)!;
        var chronicle = sys.GetType().GetField("Chronicle", Any)!.GetValue(sys)!;
        var pop = w.Systems.OfType<PopulationSystem>().First();
        var facts = Facts.From(FactsFile.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(kuo)!, "kuo-world.json"))), id => setup.Db.Find(id) is not null);
        string Version(int s) => setup.Data.Sites[s].Replacement?.Id ?? setup.Data.Sites[s].Record.Id;
        string Name(int s) => facts.TownsByRecord[setup.Data.Sites[s].Record.Id].Name;
        // (Standalone 1.6.0) a ruin that names its lost people is nobody's too, when none of their fighters live there: the mod's own rule
        var nobodys = T("Conquest").GetMethod("NobodysRuin", Any);
        bool Nobodys(string record, string? faction) => faction is null || nobodys is null || (bool)nobodys.Invoke(null, [setup.Db, record, faction])!;
        bool InRuins(int s) => facts.HoldingOf(facts.TownsByRecord[setup.Data.Sites[s].Record.Id], Version(s)) is { Condition: "ruined" } h && Nobodys(Version(s), h.Faction);
        void Unique(string id, int state) { if (state == 0) w.Uniques.Died(id, byPlayer: true); else if (state == 1) w.Uniques.Freed(id); }
        void Settle(int s) { int n = 0; while (n++ < 4 && pop.CheckOverrides(w, s)) { } }

        var targets = ((IEnumerable)T("Injector").GetProperty("Towns", Any)?.GetValue(null)! ?? (IEnumerable)T("Injector").GetField("Towns", Any)!.GetValue(null)!)
            .Cast<object>().GroupBy(t => P<string>(t, "Town")).ToDictionary(g => g.Key, g => g.First());
        var sites = Enumerable.Range(0, setup.Data.Sites.Count).Where(s => targets.ContainsKey(setup.Data.Sites[s].Record.Id)
            && facts.TownsByRecord.ContainsKey(setup.Data.Sites[s].Record.Id)).ToList();
        // the unique people a ruin version of the town asks for, in the states it asks
        Dictionary<string, int>? Gate(string version)
        {
            var need = new Dictionary<string, int>();
            foreach (var g in TownData.From(setup.Db.Find(version)!).WorldState)
            {
                if (setup.Db.Find(g.Id) is not { } r) continue;
                var d = WorldEventStateData.From(setup.Db, r);
                bool yes = g.V0 != 0;
                foreach (var (c, st) in d.NpcIs) need[c] = yes ? st : st == 1 ? 0 : 1;
                foreach (var (c, st) in d.NpcIsNot) need[c] = yes ? (st == 1 ? 0 : 1) : st;
            }
            return need;
        }
        bool Ruin(int s, List<string> touched)
        {
            var town = facts.TownsByRecord[setup.Data.Sites[s].Record.Id];
            if (InRuins(s)) return true;
            foreach (var row in town.Rows.Where(r => r is { Condition: "ruined" } && setup.Db.Find(r.Record) is not null && Nobodys(r.Record, r.Faction)))
            {
                var need = Gate(row.Record)!;
                foreach (var (c, st) in need) { Unique(c, st); touched.Add(c); }
                w.RunTick();
                Settle(s);
                if (InRuins(s)) return true;
                foreach (var c in need.Keys) Unique(c, 1);
            }
            return false;
        }

        if (args.Contains("--ruins"))
        {
            foreach (var t in facts.File.Towns) foreach (var r in t.Rows.Where(r => r.Condition == "ruined"))
                Console.WriteLine($"   {(Nobodys(r.Record, r.Faction) ? "nobody's " : "garrison ")} {t.Name}: {r.Name} ({facts.FactionName(r.Faction)})");
            return 0;
        }
        if (args.Contains("--beaten")) return Beaten();
        if (args.Contains("--giveback")) return GiveBacks();
        if (args.Contains("--outpost")) return Outpost();
        if (args.Contains("--visit")) return Visit(args[Array.IndexOf(args, "--visit") + 1]);
        if (args.Contains("--scan")) return Scan();
        if (args.Contains("--take")) return Take(args[Array.IndexOf(args, "--take") + 1]);
        return Play(args[Array.IndexOf(args, "--play") + 1].Replace('_', ' '));

        // (Standalone 1.6.2, "taken every holy nation outpost and they are still sending massive raids to my base") --beaten: the engine's own search for
        // a raid's target and home, for the Holy Nation's rescue of Phoenix on a town of the player's: while they hold towns, once every one is taken
        // (the setting off = the report), and after one is given back.
        int Beaten()
        {
            const string HN = "1083-gamedata.base", Phoenix = "17225-Dialogue.mod", Hub = "18919-Newwworld.mod";
            var asmW = sys.GetType().Assembly; var optT = asmW.GetType("KuoLivingWorld.Options")!; var liveO = optT.GetField("Live", Any)!.GetValue(null)!;
            void Set(bool v) { optT.GetProperty("BeatenNationsStop")?.SetValue(liveO, v); optT.GetMethod("Take", Any)!.Invoke(null, null); }
            var war = P<object>(sys, "War"); int hn = setup.Data.FactionIndex(HN), me = P<int>(game, "PlayerFaction");
            int hub = Enumerable.Range(0, setup.Data.Sites.Count).First(s => setup.Data.Sites[s].Record.Id == Hub);
            var owners = (IList<int>)P<object>(setup.Data, "SiteFactions"); owners[hub] = me;        // the player's town
            string raid = RescueGate.Read(setup.Db).First(r => r.Value == Phoenix).Key;
            var find = AccessTools.Method(typeof(PopulationSystem), "FindTarget");
            var known = AccessTools.Method(typeof(PopulationSystem), "CampaignOf");
            string? Home(int faction, string campaign)
            {
                object?[] a = [w, faction, known.Invoke(pop, [campaign]), me, null, null];
                if (!(bool)find.Invoke(pop, a)!) return null;
                int site = P<int>(a[5]!, "Site");
                return $"{setup.Data.Sites[site].Record.Name} (now {setup.Db.Find(Version(site))?.Name})";
            }
            bool Holds() => (bool)war.GetType().GetMethod("HoldsTown", Any)!.Invoke(war, [game, "holy-nation"])!;
            Set(true);
            Line(Holds() && Home(hn, raid) is not null, $"the Holy Nation holds towns: its raid may come, from {Home(hn, raid)}");
            // every town of theirs is taken by the player's power, by the call Conquest.Capture makes
            var mine = T("Ids").GetField("NationKey", Any)!.GetValue(null); var taken = new List<int>();
            for (int s = 0; s < setup.Data.Sites.Count; s++)
            {
                if (setup.Data.FactionOfSite(s) != hn || !targets.ContainsKey(setup.Data.Sites[s].Record.Id)) continue;
                war.GetType().GetMethod("SetTownConqueror", Any)!.Invoke(war, [game, setup.Data.Sites[s].Record.Id, mine]);
                w.RunTick(); Settle(s); taken.Add(s);
            }
            var left = Enumerable.Range(0, setup.Data.Sites.Count).Where(s => setup.Data.FactionOfSite(s) == hn).ToList();
            Console.WriteLine($"          {taken.Count} places taken; the map still names the Holy Nation at {left.Count}: {string.Join(", ", left.Select(s => setup.Data.Sites[s].Record.Name).Distinct())}");
            Line(!Holds(), "the chronicle: the Holy Nation holds no town");
            Set(false); Line(Home(hn, raid) is not null || left.Count == 0, $"  setting off (the report; nothing to see when the map names them nowhere): its raid still comes, from {Home(hn, raid)}");
            Set(true); Line(Home(hn, raid) is null, "  setting on: no raid");
            var other = setup.Data.Relations.Factions.Select((f, i) => (f, i)).Where(x => facts.NationOf(x.f.Id) is null && x.i != me)
                .Select(x => (x.f.Name, On: Home(x.i, raid))).Where(x => x.On is not null).ToList();
            Set(false); var before = other.Count; var off = setup.Data.Relations.Factions.Select((f, i) => (f, i)).Count(x => facts.NationOf(x.f.Id) is null && x.i != me && Home(x.i, raid) is not null);
            Set(true); Line(before > 10 && before == off, $"  the {before} other peoples with a place to march from keep the game's rule ({off} with the setting off)");
            foreach (int t in taken.Take(4))
            {
                string rec = setup.Data.Sites[t].Record.Id; var next = game.GetType().GetMethod("SiteNext", Any)!;
                war.GetType().GetMethod("SetTownConqueror", Any)!.Invoke(war, [game, rec, null]);
                string? now = (string?)next.Invoke(game, [t]);
                Console.WriteLine($"          {setup.Data.Sites[t].Record.Name}: no conqueror -> {(now is null ? "no change" : $"{setup.Db.Find(now)?.Name} [{now}]")}; site faction {setup.Data.SiteFactions[t]}, you {me}");
                if (args.Contains("--why")) Why(t);
                war.GetType().GetMethod("SetTownConqueror", Any)!.Invoke(war, [game, rec, mine]);
            }
            // the first town that can be theirs again (some have a table that keeps them from it)
            int back = taken.FirstOrDefault(t => (bool)war.GetType().GetMethod("GiveBack", Any)!.Invoke(war, [game, "holy-nation", t, setup.Data.Sites[t].Record.Id])!, taken[0]);
            w.RunTick(); Settle(back);
            Set(false); string? game0 = Home(hn, raid); Set(true);
            Console.WriteLine($"          given back: {Name(back)} is now {setup.Db.Find(Version(back))?.Name} [{Version(back)}], faction {setup.Data.FactionRecord(setup.Data.FactionOfSite(back)).Name}, holds {Holds()}; the game alone: from {game0 ?? "nowhere"}");
            Line(Holds() && Home(hn, raid) is not null, $"  {Name(back)} is theirs again: raids may come again, from {Home(hn, raid)}");
            return End("beaten");
        }

        // (Standalone 1.6.2, "this beast is slaughtering the band of bones in Tora's exile camp") --visit "town": the player's people watch the place from
        // its edge for four hours; who of whom stands, lies unconscious or is dead, by faction and by the overhaul's own people there.
        int Visit(string name)
        {
            name = name.Replace('_', ' ');
            int s = Enumerable.Range(0, setup.Data.Sites.Count).First(x => setup.Data.Sites[x].Record.Name == name);
            var you = JailRun.Player(w); var at = setup.Data.Sites[s].Position; float r = Math.Max(500, setup.Data.Sites[s].Town.Radius) * 1.3f;
            var spot = at + new Vector3(r + 900, 0, 0); spot = new Vector3(spot.X, setup.Walk.GroundHeight(spot.X, spot.Z), spot.Z);
            w.Commands.Enqueue(new DebugTeleport(you, spot) { Tick = w.Tick }); w.Commands.Enqueue(new FocusCommand(at) { Tick = w.Tick });
            for (int h = 0; h <= 8; h++)
            {
                // two squads of the computer react to each other only on the player's screen (SightSystem.Gates): look at the place all the while
                JailRun.Until(w, h == 0 ? 0.05 : 0.5, () => { typeof(World).GetProperty("ViewPosition", Any)!.SetValue(w, at); return false; });
                var rows = new Dictionary<string, (int Up, int Down)>(); var ours = new List<string>();
                for (int i = 0; i < w.Characters.HighWater; i++)
                {
                    if (!w.Characters.Next[i].Alive || w.Characters.Cold(i) is not { IsPlayer: false } c) continue;
                    var p = w.Characters.Next[i].Position; if (Vector2.Distance(new(p.X, p.Z), new(at.X, at.Z)) > r) continue;
                    string f = setup.Data.FactionRecord(c.Faction).Name; bool down = c.Medical is { } m && (m.Incapacitated || m.Dead);
                    var x = rows.GetValueOrDefault(f); rows[f] = down ? (x.Up, x.Down + 1) : (x.Up + 1, x.Down);
                    if (c.Name is "Disata Broken-Horn" or "Karok Long-Stride" or "Tora The Fearless") ours.Add($"{c.Name}{(down ? " (down)" : "")}");
                }
                Console.WriteLine($"   {h * 0.5:0.0} h  " + string.Join("; ", rows.OrderBy(x => x.Key).Select(x => $"{x.Key}: {x.Value.Up} up, {x.Value.Down} down")) + $"  | {string.Join(", ", ours)}");
            }
            return End("visit");
        }

        // (3.22.0, "They recently took Narko's Trap. I came to check it out, but got attacked") --outpost: a rival takes a closed military post, and the
        // player, on good terms with it (30: a friend, not an ally), stands among its guards for an hour and a half. Who of them turns on the player?
        int Outpost()
        {
            var war = P<object>(sys, "War"); int s = Enumerable.Range(0, setup.Data.Sites.Count).First(x => setup.Data.Sites[x].Record.Name == "Narko's Trap");
            string rec = setup.Data.Sites[s].Record.Id, shek = "11624-Dialogue (10).mod";
            war.GetType().GetMethod("SetTownConqueror", Any)!.Invoke(war, [game, rec, "shek-kingdom"]); w.RunTick(); Settle(s);
            Line(setup.Db.Find(Version(s))?.Name.Contains("Shek") == true, $"the Shek hold it: {setup.Db.Find(Version(s))?.Name}, open to visitors: {setup.Db.Find(Version(s))?.GetBool("is public")}");
            var you = JailRun.Player(w); var at = setup.Data.Sites[s].Position;
            int sf = Enumerable.Range(0, setup.Data.Relations.Count).First(f => setup.Data.Relations.Factions[f].Id == shek), pf = Enumerable.Range(0, w.Characters.HighWater).Where(i => w.Characters.Next[i].Alive && w.Characters.Cold(i) is { IsPlayer: true }).Select(i => w.Characters.Cold(i)!.Faction).First();
            setup.Data.Relations.Set(pf, sf, 30); setup.Data.Relations.Set(sf, pf, 30);
            w.Commands.Enqueue(new DebugTeleport(you, new Vector3(at.X, setup.Walk.GroundHeight(at.X, at.Z), at.Z)) { Tick = w.Tick }); w.Commands.Enqueue(new FocusCommand(at) { Tick = w.Tick });
            int Gate() => Enumerable.Range(0, w.Characters.HighWater).FirstOrDefault(i => w.Characters.Next[i].Alive && w.Characters.Cold(i) is { IsPlayer: false } c && c.Faction == sf && c.RecordId is { } id && setup.Db.Find(id)?.Name.StartsWith("Gate Guard") == true && Vector3.Distance(w.Characters.Next[i].Position, at) < 3000, -1);
            JailRun.Until(w, 0.3, () => { typeof(World).GetProperty("ViewPosition", Any)!.SetValue(w, at); return false; }); bool met = false;
            if (Gate() is >= 0 and var gg) { met = true; var gp = w.Characters.Next[gg].Position; w.Commands.Enqueue(new DebugTeleport(you, gp + new Vector3(15, 0, 0)) { Tick = w.Tick }); Console.WriteLine($"          beside {w.Characters.Cold(gg)!.Name}, {Vector3.Distance(gp, at):0} from the centre"); }
            Line(met, "the visitor stands beside the gate guard");
            var sim = typeof(World).Assembly; var rule = sim.GetTypes().First(x => x.Name == "SightCrimes").GetMethod("TownIntruder", Any)!; int seen = 0, asked = 0; int gate = Gate();
            var foes = new SortedSet<string>(); int guards = 0; double first = -1, t0 = w.GameHours;
            JailRun.Until(w, 1.5, () =>
            {
                typeof(World).GetProperty("ViewPosition", Any)!.SetValue(w, at); int near = 0;
                for (int i = 0; i < w.Characters.HighWater; i++)
                {
                    if (!w.Characters.Next[i].Alive || w.Characters.Cold(i) is not { IsPlayer: false } c || c.Faction != sf) continue;
                    var p = w.Characters.Next[i].Position; if (Vector2.Distance(new(p.X, p.Z), new(at.X, at.Z)) < 1500) near++;
                    if (c.InCombat && you.Any(y => w.Characters.TryResolveNext(y, out int m) && (w.Characters.Cold(m)!.InCombat || w.Characters.Cold(m)!.Medical is { Incapacitated: true }))) { foes.Add(c.Name); if (first < 0) first = w.GameHours - t0; }
                }
                if (gate >= 0 && w.Characters.TryResolveNext(you[0], out int me)) { asked++; if ((bool)rule.Invoke(null, [w, setup.Data, gate, w.Characters.Cold(gate), me, w.Characters.Cold(me)])!) seen++; }
                guards = Math.Max(guards, near); return false;
            });
            Line(guards > 0, $"{guards} Shek are there");
            Line(asked > 0 && seen == 0, $"the gate guard never takes the visitor for an intruder ({seen} of {asked} looks)");
            Line(foes.Count == 0, $"none of them attacks a friend ({foes.Count} did{(first < 0 ? "" : $", the first after {first:0.00} h")}: {string.Join(", ", foes)})");
            return End("outpost");
        }

        int Scan()
        {
            var can = sites.Where(s => InRuins(s) || facts.TownsByRecord[setup.Data.Sites[s].Record.Id].Rows.Any(r => r is { Condition: "ruined" } && setup.Db.Find(r.Record) is not null && Nobodys(r.Record, r.Faction))).ToList();
            var never = new List<string>(); var wrong = new List<string>(); var done = 0; var stuck = new List<string>();
            var switchable = AccessTools.Method(typeof(PopulationSystem), "Switchable");
            foreach (int s in can)
            {
                if (!(bool)switchable.Invoke(pop, [w, s, false])!) { stuck.Add(Name(s)); continue; }       // loaded now: the engine leaves it
                var touched = new List<string>();
                string before = Version(s);
                if (!Ruin(s, touched)) never.Add(Name(s));
                else
                {
                    var t = targets[setup.Data.Sites[s].Record.Id];
                    // the very call Conquest.Capture makes
                    var war = sys.GetType().GetField("War", Any)?.GetValue(sys) ?? sys.GetType().GetProperty("War", Any)!.GetValue(sys)!;
                    war.GetType().GetMethod("SetTownConqueror", Any)!.Invoke(war, [game, setup.Data.Sites[s].Record.Id, T("Ids").GetField("NationKey", Any)!.GetValue(null)]);
                    w.RunTick();
                    string? foretold = (string?)game.GetType().GetMethod("SiteNext", Any)!.Invoke(game, [s]);
                    Settle(s);
                    if (Version(s) != P<string>(t, "Version")) Explain(s);
                    if (Version(s) != P<string>(t, "Version") || (foretold ?? Version(s)) != Version(s)) wrong.Add($"{Name(s)} -> {setup.Db.Find(Version(s))?.Name} (foretold {setup.Db.Find(foretold ?? "")?.Name})");
                    else done++;
                    Unique(P<string>(t, "Marker"), 1);
                }
                foreach (var c in touched) Unique(c, 1);
                pop.ApplyTownVersion(w, s, before == setup.Data.Sites[s].Record.Id ? null : before);
                w.RunTick();
            }
            Console.WriteLine($"          {can.Count} places can lie in ruins; not reached by their own table here: {never.Count} ({string.Join(", ", never)}); loaded now: {stuck.Count}");
            Line(done > 20, $"{done} towns put in ruins by their own table, then settled");
            Line(wrong.Count == 0, $"  the engine gives every one of them to the player, as the chronicle foretells ({wrong.Count} not: {string.Join("; ", wrong)})");
            return End("scan");
        }

        // (3.22.0) --giveback: every town of three nations is taken by the player's power (its area loaded, so the version changes), then asked and given
        // back: with every leader free, and again with each town's own rulers gone. What the button says (CanRetake) must be what giving it back does,
        // asking must change nothing, and the engine must put its own people there.
        int GiveBacks()
        {
            var war = P<object>(sys, "War"); var mine = T("Ids").GetField("NationKey", Any)!.GetValue(null);
            object? W(string n, params object?[] a) => war.GetType().GetMethod(n, Any)!.Invoke(war, a);
            var leaders = facts.File.Leaders;
            foreach (string nation in new[] { "holy-nation", "shek", "united-cities" })
            {
                var n = facts.NationsByKey.Values.First(x => x.Key.StartsWith(nation.Split('-')[0]));
                var own = Enumerable.Range(0, setup.Data.Sites.Count).Where(s => facts.TownsByRecord.TryGetValue(setup.Data.Sites[s].Record.Id, out var t)
                    && t.Faction is { } f && n.Factions.Contains(f) && targets.ContainsKey(t.Town) && !InRuins(s)).GroupBy(s => setup.Data.Sites[s].Record.Id).Select(x => x.First()).ToList();
                foreach (bool gone in new[] { false, true })
                {
                    if (gone) foreach (var l in leaders.Where(l => l.Faction is { } f && n.Factions.Contains(f)).Skip(1)) Unique(l.Id, 0);
                    int yes = 0, no = 0; var wrong = new List<string>(); var refused = new List<string>();
                    foreach (int s in own)
                    {
                        string rec = setup.Data.Sites[s].Record.Id;
                        W("SetTownConqueror", game, rec, mine); w.RunTick(); Settle(s);
                        if (Version(s) != P<string>(targets[rec], "Version")) { wrong.Add($"{Name(s)}: not taken ({setup.Db.Find(Version(s))?.Name})"); continue; }
                        long v = w.Uniques.Version;
                        bool said = (bool)W("CanRetake", game, rec, n.Key)!;
                        if (w.Uniques.Version != v) wrong.Add($"{Name(s)}: asking changed the world");
                        bool did = (bool)W("GiveBack", game, n.Key, s, rec)!;
                        w.RunTick(); Settle(s);
                        bool theirs = setup.Data.FactionRecord(setup.Data.FactionOfSite(s)).Id is var now && n.Factions.Contains(now);
                        if (said != did || did != theirs) wrong.Add($"{Name(s)}: offered {said}, given {did}, theirs {theirs} ({setup.Db.Find(Version(s))?.Name})");
                        if (did) yes++; else { no++; refused.Add(Name(s)); }
                        W("SetTownConqueror", game, rec, null); w.RunTick(); Settle(s);
                    }
                    Line(wrong.Count == 0 && (gone || no == 0), $"{n.Name}, {(gone ? "all but one leader gone" : "every leader free")}: {own.Count} towns taken, {yes} given back, {no} refused and not offered{(wrong.Count > 0 ? "; WRONG " + string.Join("; ", wrong) : "")}{(no > 0 && !gone ? ": " + string.Join(", ", refused) : "")}");
                    if (gone) foreach (var l in leaders.Where(l => l.Faction is { } f && n.Factions.Contains(f)).Skip(1)) Unique(l.Id, 1);
                }
            }
            return End("giveback");
        }

        // --why: what the version in place can turn into, and for each the conditions that fail now
        void Why(int s)
        {
            string from = Version(s);
            Console.WriteLine($"            from {setup.Db.Find(from)!.Name} [{from}]");
            foreach (var l in setup.Db.Find(from)!.GetReferences("override town"))
            {
                if (setup.Db.Find(l.TargetStringId) is not { } r) continue;
                var gates = TownData.From(r).WorldState.DistinctBy(g => g.Id).ToList(); var bad = new List<string>();
                foreach (var g in gates)
                {
                    if (setup.Db.Find(g.Id) is not { } wr) continue;
                    var d = WorldEventStateData.From(setup.Db, wr);
                    int Now(string c) => (int?)w.Uniques.Find(c)?.State ?? 1;
                    bool holds = d.NpcIs.All(c => Now(c.Character) == c.State) && d.NpcIsNot.All(c => Now(c.Character) != c.State);
                    if (holds == (g.V0 == 1)) continue;
                    string C(IReadOnlyList<(string Character, int State)> x, string op) => string.Concat(x.Select(c => $" {setup.Db.Find(c.Character)?.Name}{op}{c.State}(now {Now(c.Character)})"));
                    bad.Add($"({g.V0}:{d.Name}{C(d.NpcIs, "=")}{C(d.NpcIsNot, "!=")})");
                }
                Console.WriteLine($"              -> {r.Name} [{l.TargetStringId}] {gates.Count} conditions, not met {bad.Count}: {string.Join(" & ", bad)}");
            }
        }

        // every version of a town, its conditions and which hold now (printed for a town that goes to the wrong people)
        void Explain(int s)
        {
            foreach (var from in new[] { setup.Data.Sites[s].Record.Id }.Concat(facts.TownsByRecord[setup.Data.Sites[s].Record.Id].Rows.Where(r => r.Condition == "ruined" && setup.Db.Find(r.Record) is not null).Select(r => r.Record)))
            foreach (var l in setup.Db.Find(from)!.GetReferences("override town").Where(l => from != setup.Data.Sites[s].Record.Id || true))
            {
                if (setup.Db.Find(l.TargetStringId) is not { } r) continue;
                Console.WriteLine($"            {setup.Db.Find(from)!.Name} -> {r.Name} [{l.TargetStringId}]: " + string.Join(" & ", TownData.From(r).WorldState.Select(g =>
                {
                    var d = setup.Db.Find(g.Id) is { } wr ? WorldEventStateData.From(setup.Db, wr) : null;
                    string C(IReadOnlyList<(string Character, int State)>? x, string op) => string.Concat((x ?? []).Select(c => $" {setup.Db.Find(c.Character)?.Name}{op}{c.State}(now {(int?)w.Uniques.Find(c.Character)?.State ?? 1})"));
                    return $"({g.V0}:{d?.Name}{C(d?.NpcIs, "=")}{C(d?.NpcIsNot, "!=")})";
                })));
            }
        }

        // (Standalone 1.6.0) --take "name[#place][|name...]": each place from walking in to the garrison: at its nth place on the map, its fighters
        // knocked out, held, taken; every other place of the record changes too, and your people live there when you come back.
        int Take(string names)
        {
            var conquest = T("Conquest"); var faction = T("Faction");
            var choices = Activator.CreateInstance(T("FactionChoices"), true)!;
            choices.GetType().GetProperty("Founded")!.SetValue(choices, true); choices.GetType().GetProperty("CustomName")!.SetValue(choices, "Settler Banner");
            faction.GetField("Committed", Any)!.SetValue(null, choices);
            T("Injector").GetMethod("ApplyChoices", Any)!.Invoke(null, [choices]);
            var mf = w.Systems.First(s => s.GetType().FullName == "KuoMyFaction.MyFactionSystem");
            mf.GetType().GetMethod("Relations", Any)!.Invoke(mf, null); mf.GetType().GetMethod("Enlist", Any)!.Invoke(mf, null);
            IList Sieges() => (IList)P<object>(faction.GetField("Conquests", Any)!.GetValue(null)!, "Sieges");
            var you = JailRun.Player(w);
            w.Player.Money = 1000000;
            void Go(Vector3 to)
            {
                var spot = new Vector3(to.X, setup.Walk.GroundHeight(to.X, to.Z), to.Z);
                w.Commands.Enqueue(new DebugTeleport(you, spot) { Tick = w.Tick });
                w.Commands.Enqueue(new FocusCommand(spot) { Tick = w.Tick });
            }
            int mine = setup.Data.Relations.IndexOf((string)T("Ids").GetField("Faction", Any)!.GetValue(null)!);
            // your squad is healed all the while: this asks what a siege does, not who wins the fight
            bool Wait(double hours, Func<bool> done)
            {
                for (double h = 0; h < hours; h += 0.01) { w.Commands.Enqueue(new DebugHeal(you, true) { Tick = w.Tick }); if (JailRun.Until(w, 0.01, done)) return true; }
                return done();
            }
            List<int> Folk(int s, Func<CharacterCold, bool> who)
            {
                var l = new List<int>(); var at = setup.Data.Sites[s].Position; float r = setup.Data.Sites[s].Town.Radius;
                for (int i = 0; i < w.Characters.HighWater; i++)
                    if (w.Characters.Next[i].Alive && w.Characters.Cold(i) is { IsPlayer: false } c && who(c)
                        && Vector2.Distance(new(w.Characters.Next[i].Position.X, w.Characters.Next[i].Position.Z), new(at.X, at.Z)) <= r) l.Add(i);
                return l;
            }
            foreach (var spec in names.Split('|'))
            {
                var part = spec.Replace('_', ' ').Split('#'); string name = part[0]; int nth = part.Length > 1 && part[1].Length > 0 ? int.Parse(part[1]) : 0;
                var all = sites.Where(x => Name(x) == name).ToList(); int s = all[nth]; string town = setup.Data.Sites[s].Record.Id; var target = targets[town];
                bool ruin = facts.TownsByRecord[town].Rows.Any(r => r.Condition == "ruined" && setup.Db.Find(r.Record) is not null && Nobodys(r.Record, r.Faction)) && part.Length > 2;
                if (ruin) Line(Ruin(s, []), $"{name}: put in ruins ({setup.Db.Find(Version(s))?.Name})");
                bool nobody = InRuins(s); // the squad has one man: a bigger town's holding force is the rules' check
                { var live = P<object>(sys, "FactsNow"); ((IDictionary)P<object>(P<object>(live, "File"), "Defence"))[town] = 1; }
                var away = setup.Data.Sites[s].Position + new Vector3(60000, 0, 60000);
                Go(setup.Data.Sites[s].Position);
                if (nobody)
                {
                    bool offered = Wait( 0.5, () => conquest.GetProperty("Offer", Any)!.GetValue(null) is { } o && P<string>(o, "Name") == name);
                    Line(offered, $"{name}, place {nth + 1} of {all.Count}: nobody's, settling is offered");
                    if (!offered) { Go(away); Wait( 0.5, () => false); continue; }
                    var c = Activator.CreateInstance(T("RealmCommand"))!;
                    c.GetType().GetProperty("Verb")!.SetValue(c, "settle"); c.GetType().GetProperty("Nation")!.SetValue(c, town); c.GetType().GetProperty("Tick")!.SetValue(c, w.Tick);
                    w.Commands.Enqueue((SimCommand)c);
                    for (int i = 0; i < 3; i++) w.RunTick();
                }
                Wait( 0.5, () => Sieges().Count > 0);
                object? siege = Sieges().Cast<object>().FirstOrDefault(x => P<string>(x, "Town") == town);
                Line(siege is not null, $"{name}, place {nth + 1} of {all.Count}: {(nobody ? "the settling" : "your people inside: the siege")} begins ({(siege is null ? "NOTHING" : $"{P<int>(siege, "Standing")} standing, {P<int>(siege, "Holders")} of yours, {P<int>(siege, "Need")} needed")})");
                if (siege is null) { Go(away); Wait( 0.5, () => false); continue; }
                Wait( 0.3, () => false);
                int beaten = 0;
                for (int round = 0; round < 6; round++)
                {
                    foreach (int i in Folk(s, c => c.Faction != mine)) { w.Characters.Cold(i)!.Medical?.KnockOut(100000); beaten++; }
                    Wait( 0.1, () => P<bool>(siege, "Broken"));
                    if (P<bool>(siege, "Broken") || Sieges().Count == 0) break;
                }
                Line(P<bool>(siege, "Broken"), $"  the defence is broken ({beaten} knocked out; {P<int>(siege, "Standing")} standing of {P<int>(siege, "Peak")}, {P<int>(siege, "Holders")} yours of {P<int>(siege, "Need")})");
                siege.GetType().GetProperty("Progress")!.SetValue(siege, P<double>(siege, "Hours") - 0.05);
                bool ended = Wait( 0.6, () => Sieges().Count == 0);
                Line(ended && w.Uniques.Find(P<string>(target, "Marker"))?.State == 0, "  held and taken");
                Go(away); Wait( 0.6, () => false);
                Go(setup.Data.Sites[s].Position); Wait( 0.6, () => Folk(s, c => c.Faction == mine).Count > 0); Wait( 0.2, () => false);
                int own = Folk(s, c => c.Faction == mine).Count;
                Line(Version(s) == P<string>(target, "Version") && own > 0, $"  back again: {setup.Db.Find(Version(s))?.Name}, {own} of your faction's people ({string.Join(", ", Folk(s, c => c.Faction == mine).GroupBy(i => w.Characters.Cold(i)!.Name).OrderByDescending(g => g.Count()).Take(4).Select(g => $"{g.Count()} {g.Key}"))}); others: {string.Join(", ", Folk(s, c => c.Faction != mine).GroupBy(i => setup.Data.FactionRecord(w.Characters.Cold(i)!.Faction).Name).Select(g => $"{g.Count()} {g.Key}"))}");
                foreach (int o in all.Where(x => x != s)) Settle(o);
                if (all.Count > 1) Line(all.All(x => Version(x) == P<string>(target, "Version")), $"  all {all.Count} places are yours");
                Go(away); Wait( 0.5, () => false);
            }
            return End("take");
        }

        int Play(string name)
        {
            var conquest = T("Conquest"); var faction = T("Faction"); var injector = T("Injector");
            var choices = Activator.CreateInstance(T("FactionChoices"), true)!;
            choices.GetType().GetProperty("Founded")!.SetValue(choices, true); choices.GetType().GetProperty("CustomName")!.SetValue(choices, "Settler Banner");
            faction.GetField("Committed", Any)!.SetValue(null, choices);
            injector.GetMethod("ApplyChoices", Any)!.Invoke(null, [choices]);
            var mf = w.Systems.First(s => s.GetType().FullName == "KuoMyFaction.MyFactionSystem");
            mf.GetType().GetMethod("Relations", Any)!.Invoke(mf, null); mf.GetType().GetMethod("Enlist", Any)!.Invoke(mf, null);
            object? Offer() => conquest.GetProperty("Offer", Any)!.GetValue(null);
            IList Sieges() => (IList)P<object>(faction.GetField("Conquests", Any)!.GetValue(null)!, "Sieges");
            IList Views() => ((IEnumerable)conquest.GetProperty("Assaults", Any)!.GetValue(null)!).Cast<object>().ToList();
            string Notice() => (string?)T("View").GetField("Notice", Any)!.GetValue(null) ?? "";
            void Send(string verb, int s)
            {
                var c = Activator.CreateInstance(T("RealmCommand"))!;
                c.GetType().GetProperty("Verb")!.SetValue(c, verb); c.GetType().GetProperty("Nation")!.SetValue(c, setup.Data.Sites[s].Record.Id);
                c.GetType().GetProperty("Tick")!.SetValue(c, w.Tick);
                w.Commands.Enqueue((SimCommand)c);
                for (int i = 0; i < 3; i++) w.RunTick();
            }
            var you = JailRun.Player(w);
            void Go(Vector3 to)
            {
                var spot = new Vector3(to.X, setup.Walk.GroundHeight(to.X, to.Z), to.Z);
                w.Commands.Enqueue(new DebugTeleport(you, spot) { Tick = w.Tick });
                w.Commands.Enqueue(new FocusCommand(spot) { Tick = w.Tick });
            }
            int Own(int s)
            {
                int n = 0, mine = setup.Data.Relations.IndexOf((string)T("Ids").GetField("Faction", Any)!.GetValue(null)!);
                var at = setup.Data.Sites[s].Position; float r = setup.Data.Sites[s].Town.Radius;
                for (int i = 0; i < w.Characters.HighWater; i++)
                    if (w.Characters.Next[i].Alive && w.Characters.Cold(i) is { IsPlayer: false } c && c.Faction == mine
                        && Vector2.Distance(new(w.Characters.Next[i].Position.X, w.Characters.Next[i].Position.Z), new(at.X, at.Z)) <= r) n++;
                return n;
            }
            int s = sites.First(x => Name(x) == name);
            Line(Ruin(s, []), $"{name} lies in ruins ({setup.Db.Find(Version(s))?.Name})");
            var api = sys.GetType().Assembly.GetType("KuoLivingWorld.RealmApi")!; string key = (string)T("Ids").GetField("NationKey", Any)!.GetValue(null)!;
            double Strength() => (double)api.GetMethod("Strength", Any)!.Invoke(null, [key])!;
            string Tab() => string.Join(" | ", P<IEnumerable<string>>(T("Realm").GetProperty("Shown", Any)!.GetValue(null)!, "Notes"));
            double weak = Strength();
            var away = setup.Data.Sites[s].Position + new Vector3(60000, 0, 60000);
            w.Player.Money = 1000;
            Go(setup.Data.Sites[s].Position);
            JailRun.Until(w, 0.3, () => Offer() is not null);
            var o = Offer();
            Line(o is not null && P<string>(o!, "Name") == name && P<string>(o!, "Why").Contains("you have 1000"), $"your people are there, 1000 cats: \"{(o is null ? "no offer" : P<string>(o, "Why"))}\"");
            if (o is null) return End("play");
            long price = P<long>(o, "Price");
            Send("settle", s);
            Line(Sieges().Count == 0 && w.Player.Money == 1000, $"  pressed anyway: refused, nothing paid ({Notice()})");
            w.Player.Money = price + 777;
            JailRun.Until(w, 0.3, () => P<string>(Offer()!, "Why") == "");
            Line(Sieges().Count == 0 && P<string>(Offer()!, "Why") == "" && !P<bool>(Offer()!, "Active"), $"with {price + 777} cats the button is offered for {price}; without a click nothing begins");
            Send("settle", s);
            Line(Sieges().Count == 1 && w.Player.Money == price + 777 && P<bool>(Offer()!, "Active"), $"the button: {Notice()}");
            if (Sieges().Count == 0) return End("play");
            // the same in the window as the player sees it: drawn by the mod, pressed through the game's interface host
            {
                var klw = sys.GetType().Assembly;
                var ui = new UiHost(); var refused = new List<string>(); ui.Diagnostic += d => refused.Add(d.Error.Message);
                using var reg = ui.Register((IUiExtension)Activator.CreateInstance(klw.GetType("KuoLivingWorld.ChronicleWindow")!, true)!);
                var slots = new Dictionary<string, UiRect> { [UiSlots.Overlay] = new UiRect(0, 0, 1920, 1080) };
                IReadOnlyList<UiControl> Draw() => ui.Arrange(UiMode.Meitou, 1920, 1080, new UiBindings(), slots);
                void Press(string caption) { var c = Draw().LastOrDefault(x => x.Caption == caption && x.Action.Length > 0); if (c is null) { Line(false, $"  no button \"{caption}\""); return; } ui.Dispatch(c); }
                Press("Full"); Press("My Faction");
                foreach (var c in Draw().Where(c => c.Caption.Contains(name))) Console.WriteLine($"          drawn: {c.Caption} ({c.Bounds.Width:0} wide)");
                Press($"Stop settling {name}");
                for (int i = 0; i < 3; i++) w.RunTick();
                Line(Sieges().Count == 0, "  the window's Stop button stops it");
                Press($"Settle the ruins of {name} ({price} cats, 6 h)");
                for (int i = 0; i < 3; i++) w.RunTick();
                Line(Sieges().Count == 1 && refused.Count == 0, $"  the window's Settle button begins it again ({string.Join("; ", refused)})");
                foreach (var c in Draw().Where(c => c.Caption.Contains("ettl") || c.Caption.StartsWith("Your people there") || c.Caption.StartsWith("Paid"))) Console.WriteLine($"          drawn: {c.Caption}");
            }
            Send("unsettle", s);
            Line(Sieges().Count == 0 && w.Player.Money == price + 777, $"  stop: {Notice()}");
            Send("settle", s);
            var siege = Sieges()[0]!;
            int need = P<int>(siege, "Need");
            JailRun.Until(w, 0.5, () => false);
            Console.WriteLine($"          {P<int>(siege, "Holders")} of yours there, {need} needed, {P<int>(siege, "Standing")} hostile standing; held {P<double>(siege, "Progress"):0.00} h");
            if (P<int>(siege, "Holders") < need)
            {
                Line(P<double>(siege, "Progress") == 0, "  too few of yours: the clock does not run");
            }
            // the save in the middle
            var state = T("Realm").GetField("State", Any)!.GetValue(null);
            var blob = (byte[])faction.GetMethod("WriteSave", Any)!.Invoke(null, [choices, faction.GetField("Conquests", Any)!.GetValue(null), state])!;
            var back = (System.Runtime.CompilerServices.ITuple)faction.GetMethod("ReadSave", Any)!.Invoke(null, [blob])!;
            var saved = ((IList)P<object>(back[1]!, "Sieges"))[0]!;
            Line(P<bool>(saved, "Settling") && P<long>(saved, "Price") == price && P<double>(saved, "Hours") == 6, "  a save in the middle keeps the settling and its price");
            // the wait shortened: 6 h are the rules' check; here only its beginning and end are played
            if (need > you.Count)
            {
                Console.WriteLine($"          this squad has {you.Count}, {need} are needed: choose a smaller ruin");
                return End("play");
            }
            JailRun.Until(w, 0.6, () => false);
            Line(P<double>(siege, "Progress") > 0.4, $"  the clock runs ({P<double>(siege, "Progress"):0.00} h); the panel shows {P<double>(Views()[0]!, "Left"):0.00} h left, {P<long>(Views()[0]!, "Price")} cats");
            siege.GetType().GetProperty("Progress")!.SetValue(siege, 5.7);
            bool ended = JailRun.Until(w, 1.0, () => Sieges().Count == 0);
            Line(ended && w.Player.Money == 777, $"held: the {price} cats are paid once ({w.Player.Money} left)");
            JailRun.Until(w, 0.3, () => false);
            Line(w.Player.Money == 777 && Sieges().Count == 0 && Offer() is null, "  staying on starts nothing again and costs nothing more");
            Go(away);
            JailRun.Until(w, 1.0, () => false);
            Go(setup.Data.Sites[s].Position);
            JailRun.Until(w, 1.0, () => Own(s) > 0);
            JailRun.Until(w, 0.2, () => false);
            Line(Version(s) == P<string>(targets[setup.Data.Sites[s].Record.Id], "Version") && Own(s) > 0, $"back again: {setup.Db.Find(Version(s))?.Name}, {Own(s)} of your faction's people live there");
            Line(((IEnumerable)P<object>(chronicle, "Published").GetType().GetProperty("News")!.GetValue(P<object>(chronicle, "Published"))!).Cast<object>().Any(n => P<string>(n, "Text").Contains($"settles the ruins of {name}")), "  told in the chronicle");
            Line(weak == 0 && Strength() > 0 && Tab().Contains($"Strength {Strength():0}:"), $"the settled town counts: strength {weak:0} before, {Strength():0} now; the tab: {Tab()}");
            foreach (var (sw, sh) in new[] { (1920, 1080), (1600, 900), (1280, 720) })
            {
                var ui = new UiHost(); var refused = new List<string>(); ui.Diagnostic += d => refused.Add(d.Error.Message);
                using var reg = ui.Register((IUiExtension)Activator.CreateInstance(sys.GetType().Assembly.GetType("KuoLivingWorld.ChronicleWindow")!, true)!);
                var slots = new Dictionary<string, UiRect> { [UiSlots.Overlay] = new UiRect(0, 0, sw, sh) };
                IReadOnlyList<UiControl> Draw() => ui.Arrange(UiMode.Meitou, sw, sh, new UiBindings(), slots);
                ui.Dispatch(Draw().Last(x => x.Caption == "Full" && x.Action.Length > 0)); ui.Dispatch(Draw().Last(x => x.Caption == "My Faction" && x.Action.Length > 0));
                var all = Draw().ToList(); var win = all.OrderByDescending(c => c.Bounds.Width * c.Bounds.Height).First();
                var low = all.Where(c => c.Caption.Length > 0).OrderByDescending(c => c.Bounds.Y + c.Bounds.Height).First();
                Line(refused.Count == 0 && all.Any(c => c.Caption.StartsWith("Strength ")) && low.Bounds.Y + low.Bounds.Height <= win.Bounds.Y + win.Bounds.Height + 1,
                    $"{sw}x{sh}: the strength line is drawn and the lowest text ends at {low.Bounds.Y + low.Bounds.Height:0} of {win.Bounds.Y + win.Bounds.Height:0} (\"{low.Caption}\")");
            }
            foreach (var row in facts.TownsByRecord[setup.Data.Sites[s].Record.Id].Rows.Where(r => r is { Condition: "ruined" } && setup.Db.Find(r.Record) is not null)) foreach (var c in Gate(row.Record)!.Keys) Unique(c, 1);
            Go(away);
            JailRun.Until(w, 1.0, () => false);
            Settle(s);
            Line(Version(s) == P<string>(targets[setup.Data.Sites[s].Record.Id], "Version"), $"its old leaders are free again: still {setup.Db.Find(Version(s))?.Name}");
            return End("play");
        }
    }

    static int Rules(Func<string, Type> T)
    {
        var conquest = T("Conquest"); var step = conquest.GetMethod("Step", Any)!; var seenT = conquest.GetNestedType("Seen", Any)!;
        object Seen(int inside, int hostile, bool ruin = true, bool eligible = true, bool loaded = true, string holder = "", int need = 3) =>
            seenT.GetConstructors().First(c => c.GetParameters().Length > 5).Invoke([eligible, eligible ? "" : "gone", loaded, inside, hostile, holder, "x", false, false, need, ruin]);
        object New(int peak) { var s = Activator.CreateInstance(T("SiegeState"), true)!; foreach (var (k, v) in new (string, object)[] { ("Town", "t"), ("Settling", true), ("Price", 5000L), ("Peak", peak) }) s.GetType().GetProperty(k)!.SetValue(s, v); return s; }
        (object? S, string What) Do(object? s, object seen, double now) { var r = (System.Runtime.CompilerServices.ITuple)step.Invoke(null, [s, "t", seen, now])!; return (r[0], r[1]!.ToString()!); }
        // plays from hour 0 until something ends it; the hour and how
        (double Hour, string How) Until(object s, Func<double, object> seen)
        {
            for (int i = 1; i < 2000; i++) { double h = i * 0.05; var (n, what) = Do(s, seen(h), h); if (n is null || what == "Captured") return (h, what); }
            return (-1, "never");
        }
        Line(Do(null, Seen(5, 0), 1) is (null, "None"), "people walking into a ruin begin nothing");
        Line(Until(New(0), _ => Seen(3, 0)) is ( > 5.9 and < 6.2, "Captured"), $"empty, 3 of 3 needed: settled after 6 hours");
        Line(Until(New(0), _ => Seen(2, 0)) is (-1, _), "2 of 3 needed: never");
        Line(Until(New(8), _ => Seen(5, 8)) is (-1, _), "8 hostile stand: never");
        Line(Until(New(8), h => Seen(5, h < 2 ? 8 : 2)) is ( > 7.9 and < 8.3, "Captured"), "beaten down to 2 of 8 after 2 hours: settled 6 hours later");
        Line(Until(New(0), h => Seen(h < 3 ? 3 : 0, 0)) is ( > 3.9 and < 4.2, "Abandoned"), "everyone leaves after 3 hours: given up an hour later");
        Line(Until(New(0), h => h < 3 ? Seen(3, 0) : Seen(3, 9, ruin: false, holder: "Reavers")) is ( > 2.9 and < 3.1, "Lifted"), "others come to live there: ended, not taken from them");
        Line(Until(New(0), h => Seen(3, 0, eligible: h < 3)) is ( > 2.9 and < 3.1, "Lifted"), "the cats are gone: ended");
        var siege = New(4); siege.GetType().GetProperty("Settling")!.SetValue(siege, false); siege.GetType().GetProperty("Holder")!.SetValue(siege, "H");
        Line(Until(siege, _ => Seen(3, 0, ruin: false, holder: "H")) is ( > 2.9 and < 3.2, "Captured"), "a siege still takes 3 hours");
        var price = conquest.GetMethod("SettlePrice", Any)!;
        long Price(int f) => (long)price.Invoke(null, [f, 5000L])!;
        Line((Price(0), Price(1), Price(3), Price(12)) is (5000, 5000, 15000, 20000), "price by size: 5000, 15000 at 3, never over 20000");
        return End("rules");
    }

    static int End(string what)
    {
        Console.WriteLine($"{(fails == 0 ? "PASS" : "FAIL")}      settle {what}: {passes} checks passed, {fails} failed");
        s_current = null;
        return fails == 0 ? 0 : 1;
    }

    static TV P<TV>(object o, string name) => (TV)(o.GetType().GetProperty(name, Any)?.GetValue(o) ?? o.GetType().GetField(name, Any)?.GetValue(o))!;
}
