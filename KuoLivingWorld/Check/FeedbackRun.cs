using Meitou.Data.Gameplay.Ai;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using KuoLivingWorld;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.World
;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Dialogue;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Items;
using Meitou.Simulation.Population;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Production;

namespace KuoLivingWorldCheck;

/// <summary>feedback &lt;order.json&gt; (3.25.0): the player reports of 2026-12-28/30 in a new game with the code mod as it ships, asked of the engine itself.
/// Each rule runs with its setting off first, which must show the report, then on.</summary>
static class FeedbackRun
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
        string kuo = Path.GetFullPath(order.GetProperty("kuo").GetProperty("path").GetString()!);
        var mod = new ModInfo(Path.GetFileName(Path.GetDirectoryName(kuo)!), kuo, ModSource.Local);
        ModHost? host = null;
        var db = GameDatabase.Load(lo, d => { host = ModHost.Prepare([mod]); host.EditData(d, new HashSet<string>(StringComparer.Ordinal) { mod.Name }); });
        var setup = Determinism.SetupFrom(install, lo, db);
        var mods = host!;
        mods.Start(new ModHostOptions([mod], setup.Db, setup.Data, () => s_current));
        foreach (var n in mods.Notices) Console.WriteLine($"mods      {n}");
        if (mods.Mods.Count == 0) { Console.WriteLine("FAIL      the code mod did not load"); return 1; }
        var systems = StandardSystems.Build(setup.Data, setup.Walk, new StandardSystemOptions
        { SynchronousPaths = true, Extensions = mods.Simulation, Population = new PopulationSettings { Background = false } }).Systems;
        using var w = new World(new WorldSettings { Seed = 1, Threads = 2, MinPartitionSize = 32, PublishSnapshots = false, TickSeconds = 1f / 30 }, setup.Walk, systems);
        s_current = w;
        var rel = setup.Data.Relations;
        rel.Reset();
        NewGame.Begin(w, setup.Db);
        for (int i = 0; i < 3; i++) w.RunTick();

        var sys = w.Systems.First(s => s.GetType().FullName == "KuoLivingWorld.PoliticsSystem");
        var options = sys.GetType().Assembly.GetType("KuoLivingWorld.Options")!;
        void Set(string name, object v) { options.GetProperty(name, Any)!.SetValue(options.GetField("Live", Any)!.GetValue(null), v); options.GetMethod("Take", Any)!.Invoke(null, null); }
        var game = sys.GetType().GetProperty("Game", Any)!.GetValue(sys)!;
        var pop = w.Systems.OfType<PopulationSystem>().First();
        var facts = Facts.From(FactsFile.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(kuo)!, "kuo-world.json"))), id => setup.Db.Find(id) is not null);
        string Rec(int s) => setup.Data.Sites[s].Record.Id;
        string Version(int s) => setup.Data.Sites[s].Replacement?.Id ?? Rec(s);
        string? Foretold(int s) => (string?)game.GetType().GetMethod("SiteNext", Any)!.Invoke(game, [s]);
        int Site(string rec) => Enumerable.Range(0, setup.Data.Sites.Count).First(s => Rec(s) == rec);
        string Holder(int s) => facts.HoldingOf(facts.TownsByRecord[Rec(s)], Version(s)) is var h ? facts.NationOf(h.Faction)?.Key ?? h.Faction ?? "ruins" : "?";
        void Settle(int s) { int n = 0; while (n++ < 4 && pop.CheckOverrides(w, s)) { } }
        string Leader(string name) => facts.File.Leaders.First(l => l.Name == name).Id;
        string ctxId = JsonDocument.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(kuo)!, "meitou.json"))).RootElement.GetProperty("id").GetString()!;
        bool main = setup.Db.Find("5030388-Universal Wasteland Expansion.mod") is not null;

        if (args.Contains("--block")) { Block(w, setup, pop, rel, Set); return fails == 0 ? 0 : 1; }
        if (main)
        {
            // ---- "Stumble Inn switched hands from the HNO to Flotsam Ninja's while I was sieging Stack with the HNO"
            int inn = Site("44424-rebirth.mod");
            string[] theirs = [Leader("Harenga the Loud"), .. facts.File.Leaders.Where(l => l.Name.Contains("Seta", StringComparison.Ordinal)).Select(l => l.Id)];
            string first = Holder(inn);
            // the Flotsam Ninjas inherit the inn only where the player is their ally and no ally of the Shek (UWE's own conditions)
            int us = w.Player.Faction, ninjas = rel.IndexOf("49377-rebirth.mod");
            var (was, wasBack) = (rel.Get(us, ninjas), rel.Get(ninjas, us));
            rel.Set(us, ninjas, 100); rel.Set(ninjas, us, 100);
            foreach (var l in theirs) w.Uniques.Died(l, byPlayer: false);
            w.RunTick();
            Set("FriendsWait", false);
            string off = Foretold(inn) ?? "";
            Line(off != "" && facts.NationOf(facts.Holdings[Rec(inn)][off].Faction)?.Key == "flotsam-ninjas", $"setting off (the report): the Outlaws' two leaders of the Stumble Inn dead, held by {first}, it goes to {facts.Holdings[Rec(inn)].GetValueOrDefault(off).Faction}");
            Set("FriendsWait", true);
            string? said = Foretold(inn);
            Settle(inn);
            Line(said is null && Holder(inn) == first, $"  setting on: it stays with {Holder(inn)}, and the chronicle foretells the same");
            // every other town answers as with the setting off, but for those of the same rule
            int moved = 0, others = 0;
            for (int s = 0; s < setup.Data.Sites.Count; s++)
            {
                if (!facts.TownsByRecord.ContainsKey(Rec(s)) || s == inn) continue;
                Set("FriendsWait", false); var a = Foretold(s); Set("FriendsWait", true); var b = Foretold(s);
                others++; if (a != b) { moved++; Console.WriteLine($"          also waits: {setup.Data.Sites[s].Record.Name}"); }
            }
            Line(moved <= 3, $"  of the {others} other towns {moved} answer differently");
            foreach (var l in theirs) w.Uniques.Freed(l);
            rel.Set(us, ninjas, was); rel.Set(ninjas, us, wasBack);
            w.RunTick();
        }

        // ---- "the Dust Bandits, Hill Marauders and Black Dragon Ninja's retake their towers when I import the game"
        foreach (var (tower, record, king) in new[] { ("Dust King Tower", "44853-rebirth.mod", "Dust King"), ("Hill Marauder King Tower", "2757418-Hill Bandits.mod", "Hill Marauder King"), ("Tower Of Ninjas", "44884-rebirth.mod", "Dimak") })
        {
            if (!facts.TownsByRecord.ContainsKey(record)) continue;
            int s = Site(record);
            // the leaders whose jail alone turns the tower
            string home = Version(s);
            if (facts.File.Leaders.All(l => l.Name != king)) { Console.WriteLine($"          {tower}: no {king} in this edition"); continue; }
            var kings = facts.File.Leaders.Where(l => l.Name == king).Select(l => l.Id).ToList();
            foreach (var k in kings) w.Uniques.Captured(k, true);
            w.RunTick(); Settle(s);
            string jailed = Version(s);
            // the save, then the import: the engine drops everyone who is only jailed
            string dir = Path.Combine(Path.GetTempPath(), "kuo-feedback-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Path.Combine(dir, "meitou-mods"));
                sys.GetType().GetMethod("Inputs", Any)!.Invoke(sys, [w, Array.Empty<SimCommand>()]);
                var ms = new MemoryStream();
                var c = sys.GetType().GetField("Chronicle", Any)?.GetValue(sys) ?? sys.GetType().GetProperty("Chronicle", Any)!.GetValue(sys)!;
                var leaders = (System.Collections.IDictionary)c.GetType().GetField("leaders", Any)!.GetValue(c)!;
                foreach (var k in leaders.Keys.Cast<string>().ToList()) leaders[k] = ((byte)(kings.Contains(k) ? 2 : 1), kings.Contains(k));       // as its next hour writes them
                sys.GetType().GetMethod("Write", Any, [typeof(Stream)])!.Invoke(sys, [ms]);
                using (var f = new BinaryWriter(File.Create(Path.Combine(dir, "meitou-mods", ctxId + ".dat")))) { f.Write(0x444D544Du); f.Write(1); f.Write(1); f.Write("kuo politics"); f.Write((int)ms.Length); f.Write(ms.ToArray()); }
                typeof(World).GetProperty("Start", Any)!.SetValue(w, new WorldStart(WorldStartKind.Import, dir));
                bool Back(bool on)
                {
                    Set("JailedImport", on);
                    foreach (var k in kings) w.Uniques.Release(k);
                    ((IWorldReady)sys).Ready(w, true);
                    w.RunTick(); Settle(s);
                    return Version(s) != jailed;
                }
                Line(jailed != home, $"{tower}: its king jailed, it is {setup.Db.Find(jailed)?.Name}");
                Line(Back(false), $"  setting off (the report): after the import it is {setup.Db.Find(Version(s))?.Name}");
                foreach (var k in kings) w.Uniques.Captured(k, true);
                w.RunTick(); Settle(s);
                Line(!Back(true) && kings.All(k => w.Uniques.StateOf(k) == UniqueState.Imprisoned), $"  setting on: {setup.Db.Find(Version(s))?.Name}, and {kings.Count} leader(s) are prisoners");
            }
            finally { Directory.Delete(dir, true); typeof(World).GetProperty("Start", Any)!.SetValue(w, default(WorldStart)); }
            foreach (var k in kings) w.Uniques.Release(k);
            w.RunTick(); Settle(s);
        }

        if (main)
        {
            // ---- "Mist Ghouls will attack your settlement even when you're at 30 opinion with them"
            int mist = rel.IndexOf("1535107-Mist Ghouls.mod"), me = w.Player.Faction;
            var known = AccessTools.Method(typeof(PopulationSystem), "CampaignOf");
            var find = AccessTools.Method(typeof(PopulationSystem), "FindTarget");
            var owners = (IList<int>)setup.Data.GetType().GetProperty("SiteFactions", Any)!.GetValue(setup.Data)!;
            // the start's own town (the game raids only where the world is awake) is the player's, and the town nearest to it theirs
            var campaign = (CampaignData)known.Invoke(pop, ["1536241-Mist Ghouls.mod"])!;
            var kept = owners.ToArray();
            int hub = Site("18919-Newwworld.mod");
            int near = Enumerable.Range(0, setup.Data.Sites.Count).Where(s => s != hub && setup.Data.Sites[s].Town.Type is not (TownType.NestMarker or TownType.Null))
                .MinBy(s => Vector3.Distance(setup.Data.Sites[s].Position, setup.Data.Sites[hub].Position));
            (owners[hub], owners[near]) = (me, mist);
            campaign = campaign with { RangeFar = 0 };
            bool Raid() { object?[] a = [w, mist, campaign, me, null, null]; return (bool)find.Invoke(pop, a)!; }
            foreach (var (v, on, want) in new[] { (30f, false, true), (30f, true, false), (0f, true, true), (-100f, true, true) })
            {
                rel.Set(mist, me, v); rel.Set(me, mist, v); Set("FriendsDontRaid", on);
                bool r = Raid();
                Line(r == want, $"the Mist Ghouls at {v:0}, setting {(on ? "on" : "off")}: {(r ? "a raid finds the player's town" : "no raid")}");
            }
            for (int s = 0; s < kept.Length; s++) owners[s] = kept[s];
            rel.Reset();

            // ---- "Every fogman shows a dialogue box but will only yield 'has nothing to say'"
            Fog(w, setup, pop, rel, Set);
            Block(w, setup, pop, rel, Set);

            // ---- "make this Armory Ruins building in Rusted Ridge purchasable", the start's peoples, the merchant's armour
            Line(setup.Db.Find("2758191-Minor Factions Expansion.mod")!.GetBool("sell home"), "the Armory Ruins of Rusted Ridge are for sale");
            var races = NewGameStart.From(setup.Db.Find("5030384-Universal Wasteland Expansion.mod")!).ForceRace.Select(r => setup.Db.Find(r.Id)!).ToList();
            Line(races.Count == 5 && races.All(r => r.GetPath("editor limits").Length > 0), $"Wrath of the Fog: {string.Join(", ", races.Select(r => r.Name.Trim()))}");
            var stock = setup.Db.Find("5033845-Universal Wasteland Expansion.mod")!.GetReferences("vendors").Concat(setup.Db.Find("5033841-Universal Wasteland Expansion.mod")!.GetReferences("vendors"))
                .Select(v => setup.Db.Find(v.TargetStringId)!).Where(v => v.Name == "Fog Bone Merchant").ToList();
            Line(stock.Count > 0 && stock.All(v => new[] { "1535112", "1535146", "1535252" }.All(a => v.GetReferences("clothing").Any(c => c.TargetStringId.StartsWith(a, StringComparison.Ordinal)))), $"the Fog Bone Merchant's {stock.Count} lists sell bone armour, leggings and the helmet");
        }

        // ---- "Stack needs some love after it changes hands": how full each conquest leaves a town
        // households as the engine houses them (ResidentHomes.Entries: the faction's own too), a squad counted as often as it comes, only with people in it
        bool Lived(string id) => setup.Db.Find(id) is { } q && new[] { "leader", "squad", "squad2", "choosefrom list" }.Any(l => q.GetReferences(l).Count > 0);
        int Homes(string rec)
        {
            var t = TownData.From(setup.Db.Find(rec)!);
            var f = setup.Db.Find(rec)!.GetReferences("faction") is [var one, ..] && setup.Db.Find(one.TargetStringId) is { } fr ? FactionData.From(fr) : null;
            return ResidentHomes.Entries(t, f).Where(e => Lived(e.Id)).Sum(e => e.V0) + t.BarSquads.Where(e => Lived(e.Id)).Sum(e => Math.Max(1, e.V0));
        }
        var held = facts.File.Conquests.Where(c => !c.Settles).Select(c => (c, Now: Homes(c.Record), Was: Homes(c.Town))).ToList();
        var bare = held.Where(h => h.Now < 0.4 * h.Was).ToList();
        Line(bare.Count == 0, $"{held.Count} conquests: {bare.Count} leave a town with under 40% of its households" + string.Concat(bare.Take(14).Select(h => $"; {h.c.Name} by {h.c.Nation} {h.Now} of {h.Was}")));
        var stack = held.FirstOrDefault(h => h.c is { Name: "Stack", Nation: "holy-nation-outlaws" });
        Line(stack.Now >= 15, $"  Stack held by the Outlaws: {stack.Now} households (as placed {stack.Was})");
        var rebirth = facts.File.Conquests.Where(c => c.Town == "18921-Newwworld.mod").Select(c => c.Nation).ToList();
        Line(rebirth.Count > 0 && facts.File.Spoils.Count == 1, $"Rebirth can be taken by {string.Join(", ", rebirth)}");
        Console.WriteLine($"{(fails == 0 ? "PASS" : "FAIL")}      feedback: {passes} checks passed, {fails} failed");
        return fails == 0 ? 0 : 1;
    }

    /// <summary>(3.26.0) The Butcher's Block and the bench: the real job of corpse disposal, from the body on the ground to the goods in the bag.</summary>
    static void Block(World w, Determinism.Setup setup, PopulationSystem pop, FactionRelations rel, Action<string, object> set)
    {
        if (setup.Db.Find(Butchery.Block) is null) return;
        var build = w.Systems.OfType<ConstructionSystem>().Single();
        var production = w.Systems.OfType<ProductionSystem>().Single();
        CharacterCold? Cold(CharacterId id) => w.Characters.TryResolveNext(id, out int slot) ? w.Characters.Cold(slot) : null;
        int Has(CharacterId id, string rec) => Cold(id)?.Inventory?.Searched(false).Where(i => i.Record == rec).Sum(i => i.Quantity) ?? 0;
        int Lying(string rec) => w.GroundItems.All.Where(i => i.Item.Record == rec).Sum(i => i.Item.Quantity);
        int n = 0;
        (bool Gone, int Bones, int Meat, int BonesDown, int MeatDown) Feed(string body, int percent, bool full, string? other = null)
        {
            var at = new Vector2(-140000, -150000 + 900 * n++);
            var man = pop.SpawnSandbox(w, "510-gamedata.base", at, player: true, faction: null);
            var dead = pop.SpawnSandbox(w, body, at + new Vector2(25, 0), player: false, faction: rel.IndexOf("51707-rebirth.mod"));
            for (int i = 0; i < 5; i++) w.RunTick();
            set("BodyYield", percent);
            for (int i = 0; full && i < 200 && Cold(man)!.Inventory!.Add(new ItemInstance { Record = "50567-rebirth.mod", Quantity = 1 }); i++) { }
            int had = Has(man, Butchery.Meat), bones0 = Lying(Butchery.Bones), meat0 = Lying(Butchery.Meat);
            w.Commands.Enqueue(new DebugKill([dead]) { Tick = w.Tick });
            for (int i = 0; i < 5; i++) w.RunTick();
            w.Characters.TryResolveNext(man, out int slot);
            var p = w.Characters.Next[slot].Position;
            var site = build.PlaceSites(w, [new PlannedBuilding(other ?? Butchery.Block, p + new Vector3(0, 0, 18), Quaternion.Identity)], complete: true)[0];
            if (site is null) { Console.WriteLine("          the block could not be placed"); return default; }
            for (int i = 0; i < 5; i++) w.RunTick();
            w.Commands.Enqueue(new AddJob([man], TaskType.DeadGuysGoInThePot, site.Id) { Tick = w.Tick });
            bool told = false;
            for (int i = 0; i < 900 && Cold(dead) is not null; i++)
            {
                w.RunTick();
                // the job picks the body up; nobody walks in this bare world, so the block stands within reach
                if (!told && i > 200 && !Cold(man)!.Carrying.IsNone) { told = true; w.Commands.Enqueue(new DisposeCorpseOrder([man], site.Id) { Tick = w.Tick }); }
                if (Environment.GetEnvironmentVariable("KUO_TRACE") is not null && i % 300 == 0 && w.Characters.TryResolveNext(man, out int m) && w.Characters.TryResolveNext(dead, out int x))
                    Console.WriteLine($"          {i}: at {w.Characters.Next[m].Position}, body {w.Characters.Next[x].Position}, block {site.Position} done {site.Complete} owner {site.Owner}, carries {!Cold(man)!.Carrying.IsNone}, alive {Cold(dead)!.Medical is not { Dead: true }}, me {Cold(man)!.Faction} goal {w.Characters.Next[m].Task}; machine {w.Machines.Find(site.Id)?.Data.Function}");
            }
            for (int i = 0; i < 3; i++) w.RunTick();
            return (Cold(dead) is null, Has(man, Butchery.Bones), Has(man, Butchery.Meat) - had, Lying(Butchery.Bones) - bones0, Lying(Butchery.Meat) - meat0);
        }
        const string person = "510-gamedata.base";
        string robot = setup.Db.OfType(FcsRecordType.Character).First(c => !c.GetBool("unique") && c.GetReferences("race") is [var r, ..] && setup.Db.Find(r.TargetStringId)?.GetBool("is robot") == true).StringId;
        var z = Feed(person, 100, false, "3962-gamedata.base"); Line(z is (true, 0, 0, 0, 0), $"the base game's Corpse Furnace, to compare: {z}");
        var a = Feed(person, 100, false); Line(a is (true, 2, 4, 0, 0), $"the Butcher's Block, one body: {a}");
        var b = Feed(person, 200, false); Line(b.Gone && b.Bones + b.BonesDown == 4 && b.Meat + b.MeatDown == 8, $"  at 200 percent: {b}");
        var c = Feed(person, 0, false); Line(c is (true, 0, 0, 0, 0), $"  at 0 it only clears the body away: {c}");
        var d = Feed(person, 100, true); Line(d.Gone && d.Meat == 0 && d.MeatDown == 4 && d.Bones + d.BonesDown == 2, $"  with full pockets it lies on the ground: {d}");
        var e = Feed(robot, 100, false); Line(e is (true, 0, 0, 0, 0), $"  a Skeleton gives nothing: {e}");
        var data = production.Data(Bench);
        var made = data?.Craft?.Options.Select(o => data.Craft.Recipe(setup.Db, setup.Data.Items.Constants, o, data.Inputs)).ToList() ?? [];
        Line(made.Count == 3 && data!.PowerOutput == 0 && made.All(m => m.Inputs.Any(i => i.Item == Butchery.Bones && i.PerItem > 0)),
            $"the Bone Armour Bench, power {data?.PowerOutput}: {string.Join("; ", made.Select(m => $"{m.Name} from {string.Join(" + ", m.Inputs.Select(i => $"{i.PerItem:0.0} {setup.Db.Find(i.Item)?.Name}"))} in {m.Hours:0.0} h"))}");
        foreach (string start in new[] { "5030384-Universal Wasteland Expansion.mod", "5030212-Universal Wasteland Expansion.mod" })
        {
            var known = setup.Db.Find(start)!.GetReferences("research").SelectMany(r => setup.Db.Find(r.TargetStringId)?.GetReferences("enable buildings") ?? []).Select(r => r.TargetStringId).ToHashSet();
            Line(known.Contains(Butchery.Block) && known.Contains(Bench), $"  {setup.Db.Find(start)!.Name} knows both buildings from the start");
        }
    }
    const string Bench = "588065436-Kenshi Ultimate Overhaul.mod";

    static void Fog(World w, Determinism.Setup setup, PopulationSystem pop, FactionRelations rel, Action<string, object> set)
    {
        var talk = w.Systems.OfType<DialogueSystem>().Single();
        int fog = rel.IndexOf(Fogmen.Faction);
        CharacterCold? Cold(CharacterId id) => w.Characters.TryResolveNext(id, out int slot) ? w.Characters.Cold(slot) : null;
        var people = setup.Db.OfType(FcsRecordType.Character).Where(c => !c.GetBool("unique") && c.GetReferences("dialogue package").Any(p => p.TargetStringId == "42043-rebirth.mod")).ToList();
        string? Of(string race) => people.FirstOrDefault(c => c.GetReferences("race") is [var r] && r.TargetStringId == race)?.StringId;
        var kinds = new[] { ("worker", Fogmen.Worker), ("soldier", Fogmen.Soldier), ("prince", Fogmen.Prince), ("praetorian", Fogmen.Praetorian) };
        Console.WriteLine($"          {people.Count} kinds of fogmen speak UWE's words");
        int n = 0;
        ConversationView? View() => talk.PublishConversation();
        void Tick(int k) { for (; k > 0; k--) w.RunTick(); }
        var at0 = new Vector2(-150000, -150000);
        foreach (var (kind, race) in kinds)
        {
            var at = at0 + new Vector2(0, 600 * n++);
            var man = pop.SpawnSandbox(w, "510-gamedata.base", at, player: true, faction: null);
            var him = pop.SpawnSandbox(w, Of(race) ?? people[0].StringId, at + new Vector2(14, 0), player: false, faction: fog, race: race);
            rel.Set(fog, w.Player.Faction, 0); rel.Set(w.Player.Faction, fog, 0);
            Tick(5);
            string? notice = null;
            ConversationView? Talk()
            {
                w.Commands.Enqueue(new EndConversation { Tick = w.Tick });
                Tick(2);
                w.Commands.Enqueue(new TalkOrder(man, him) { Tick = w.Tick });
                for (int i = 0; i < 200 && View() is null; i++) Tick(1);
                return View();
            }
            ConversationView? Choose(string starts)
            {
                var v = View();
                int i = v is null ? -1 : Enumerable.Range(0, v.Choices.Count).FirstOrDefault(k => v.Choices[k].StartsWith(starts, StringComparison.Ordinal), -1);
                if (i < 0) return null;
                w.Commands.Enqueue(new DialogueChoice(i) { Tick = w.Tick });
                Tick(2);
                return View();
            }
            bool Mine() => Cold(him) is { } c && c.Faction == w.Player.Faction;
            _ = notice;
            void Give(string rec, int q) => Cold(man)!.Inventory!.Add(new ItemInstance { Record = rec, Quantity = q });
            int price = Cold(him) is { } h ? Fogmen.Price(h) : -1;
            var stranger = Talk();
            Line(stranger is null || !stranger.Text.Contains("meat", StringComparison.OrdinalIgnoreCase), $"a {kind}, a stranger without bones: \"{stranger?.Text ?? "a line without an answer"}\"");
            Give(Fogmen.Bones, 1);
            var v0 = Talk();
            Line(v0 is not null && v0.Choices.Any(c => c.StartsWith("How much meat", StringComparison.Ordinal)) && !v0.Choices.Any(c => c.StartsWith("Wree. Eat", StringComparison.Ordinal)), $"  with Ornamental Bones and no meat: \"{v0?.Text}\" -> {string.Join(" | ", v0?.Choices ?? [])}");
            var v1 = Choose("How much meat");
            Line(v1 is not null && v1.Text.Contains($" {price} ", StringComparison.Ordinal), $"  he names his price: \"{v1?.Text}\" ({price})");
            Give(Fogmen.Meat[0], 1); Give(Fogmen.Meat[1], price);
            var v2 = Talk();
            Choose("Wree. Eat");
            Tick(60);
            int left = Fogmen.Carried(Cold(man)!);
            Line(Mine() && left == 1, $"  with {price + 1} pieces of meat: -> {string.Join(" | ", v2?.Choices ?? [])}; he joins ({Mine()}), {left} left");
            if (kind == "soldier")
            {
                set("FogmenMeat", false);
                var other = pop.SpawnSandbox(w, Of(race) ?? people[0].StringId, at + new Vector2(-14, 0), player: false, faction: fog, race: race);
                him = other; Tick(5);
                var o = Talk();
                Line(o is null || !o.Choices.Any(c => c.Contains("meat")), $"  setting off: UWE's rule, \"{o?.Text ?? "a line without an answer"}\"");
                set("FogmenMeat", true);
            }
        }
        rel.Reset();
    }
}
