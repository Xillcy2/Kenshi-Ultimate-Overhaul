using System.Collections;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using KuoLivingWorld;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Gameplay;
using Meitou.Data.Ui;
using Meitou.Data.World;
using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace KuoLivingWorldCheck;

/// <summary>
/// comeback &lt;order.json&gt; [--returns | --banners] (3.18.0): both on the game's data with the code mod as it ships.
/// --returns: the Rebel Farmers and the Anti-Slavers lose every town to the United Cities, and the days pass. --banners: what the renderer lays out
/// on the buildings of every town with a banner, for every holder its table knows, the player's faction and ruins; and that no other reader of the
/// layouts sees a change.
/// </summary>
static class ComebackRun
{
    sealed record Rig(GameInstall Install, LoadOrder Order, Determinism.Setup Setup, World W, Assembly Mine, object Sys);
    static World? s_current;
    static int fails, passes;
    static void Line(bool ok, string what) { if (ok) passes++; else fails++; Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}"); }
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    static Rig? Load(string[] args)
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
        if (host.Mods.Count == 0) { Console.WriteLine("FAIL      the code mod did not load"); return null; }
        var asm = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetType("KuoMyFaction.Conquest") != null);

        var systems = StandardSystems.Build(setup.Data, setup.Walk, new StandardSystemOptions
        {
            SynchronousPaths = true, Extensions = host.Simulation, Population = new PopulationSettings { Background = false },
        }).Systems;
        var w = new World(new WorldSettings { Seed = 1, Threads = 2, MinPartitionSize = 32, PublishSnapshots = false, TickSeconds = 1f / 30 }, setup.Walk, systems);
        s_current = w;
        setup.Data.Relations.Reset();
        NewGame.Begin(w, setup.Db);
        for (int i = 0; i < 3; i++) w.RunTick();
        return new Rig(install, lo, setup, w, asm, w.Systems.First(s => s.GetType().FullName == "KuoLivingWorld.PoliticsSystem"));
    }



    static T P<T>(object o, string name) => (T)(o.GetType().GetProperty(name, Any)?.GetValue(o) ?? o.GetType().GetField(name, Any)?.GetValue(o))!;
    static object? Call(object o, string name, params object?[] a) =>
        o.GetType().GetMethods(Any).First(m => m.Name == name && m.GetParameters().Length == a.Length).Invoke(o, a);

    internal static int Run(string[] args)
    {
        if (Load(args) is not { } r) return 1;
        try
        {
            if (!args.Contains("--banners")) Returns(r);
            if (!args.Contains("--returns")) BannersOf(r);
        }
        finally { s_current = null; }
        Console.WriteLine($"{(fails == 0 ? "PASS" : "FAIL")}      comeback: {passes} checks passed, {fails} failed");
        return fails == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- the two powers of the report

    const string Spring = "52160-Newwworld.mod", Tinfist = "59030-Dialogue.mod";

    static void Returns(Rig r)
    {
        var (w, setup, modAsm) = (r.W, r.Setup, r.Sys.GetType().Assembly);
        var facts = P<object>(r.Sys, "facts");
        var optionsT = modAsm.GetType("KuoLivingWorld.Options")!;
        var live = optionsT.GetField("Live", Any)!.GetValue(null)!;
        void Set(string name, object v) { optionsT.GetProperty(name)!.SetValue(live, v); optionsT.GetMethod("Take", Any)!.Invoke(null, null); }
        double start = w.GameHours;
        var pop = w.Systems.OfType<PopulationSystem>().First();
        // the United Cities' conquests of the two powers' towns, from this edition's own facts (Spring's last). In Standalone no nation can storm Spring.
        var won = P<IEnumerable>(P<object>(facts, "File"), "Conquests").Cast<object>().Where(c => P<string>(c, "Nation") == "united-cities"
            && (string?)Call(P<object>(r.Sys, "War"), "OwnNation", P<string>(c, "Town")) is "rebel-farmers" or "anti-slavers").OrderBy(c => P<string>(c, "Town") == Spring).ToList();
        string[] Markers = [.. won.Select(c => P<string>(c, "Marker"))];
        bool anti = won.Count > 0 && P<string>(won[^1], "Town") == Spring;
        Console.WriteLine($"          {Markers.Length} conquests by the United Cities; Spring can be stormed: {anti}");
        var touched = new HashSet<string>(Markers) { Tinfist };
        var current = AccessTools.Field(r.Sys.GetType(), "Current");

        // a new chronicle and war over the same world: every town of the two powers is the United Cities', as in the report
        object Fresh(bool conquered = true)
        {
            foreach (var c in P<object>(P<object>(facts, "File"), "Conquests") is IEnumerable all ? all.Cast<object>() : []) w.Uniques.Freed(P<string>(c, "Marker"));
            w.Uniques.Freed(Tinfist);
            foreach (var m in Markers) if (conquered) w.Uniques.Died(m, byPlayer: false);
            w.GameHours = start;
            setup.Data.Relations.Reset();
            foreach (var war in P<object>(pop, "Wars") is IEnumerable ws ? ws.Cast<object>() : []) { ((IList)P<object>(war, "Actives")).Clear(); ((IList)P<object>(war, "Requests")).Clear(); }
            var sys = Activator.CreateInstance(r.Sys.GetType(), Any, null, [facts, setup.Data, null], null)!;
            Call(P<object>(sys, "game"), "Use", w);
            current.SetValue(null, sys);
            Call(P<object>(sys, "Chronicle"), "Step", P<object>(sys, "game"));
            return sys;
        }
        int Day() => (int)(w.GameHours / 24);
        object War(object sys) => P<object>(sys, "War");
        object Game(object sys) => P<object>(sys, "game");
        string? Holder(object sys, int site) => (string?)Call(War(sys), "HolderNation", Game(sys), site);
        double Strength(object sys, string n) => (double)Call(War(sys), "Strength", Game(sys), n, optionsT.GetProperty("Snapshot", Any)!.GetValue(null))!;
        int Site(string town) => Enumerable.Range(0, setup.Data.Sites.Count).First(s => setup.Data.Sites[s].Record.Id == town);
        List<string> News(object sys) => ((IEnumerable)P<object>(P<object>(sys, "Chronicle"), "News")).Cast<object>().Select(n => $"day {P<int>(n, "Day")}: {P<string>(n, "Text")}").ToList();
        string[] Towns(object sys, string nation) => [.. Enumerable.Range(0, setup.Data.Sites.Count).Where(s => Call(P<object>(sys, "Chronicle"), "Town", s) is not null && Holder(sys, s) == nation)
            .Select(s => setup.Data.Sites[s].Record.Id)];
        ulong Hash(object sys) { var h = new StateHasher(); object?[] a = [h]; r.Sys.GetType().GetMethod("Hash")!.Invoke(sys, a); return ((StateHasher)a[0]!).Value; }
        byte[] Save(object sys) { var ms = new MemoryStream(); Call(sys, "Write", ms); return ms.ToArray(); }
        // the days pass (the war layer's own hour; no battles: nobody walks), until the test says stop
        int Pass(object sys, int days, Func<bool>? stop = null)
        {
            for (int h = 0; h < days * 24; h++)
            {
                w.GameHours += 1;
                Call(P<object>(sys, "Chronicle"), "Step", Game(sys));
                Call(War(sys), "Watch", Game(sys));          // the armies nobody walks here turn back after their days
                if (h % 24 == 23 && stop?.Invoke() == true) break;
            }
            return Day();
        }
        (int Rebel, int Anti, string RebelTown, string AntiTown) Play(object sys, int from, int days)
        {
            int rebel = 0, antiDay = 0; string rt = "", at = "";
            Pass(sys, days, () =>
            {
                if (rebel == 0 && Towns(sys, "rebel-farmers") is [var t, ..]) (rebel, rt) = (Day() - from, setup.Db.Find(t)!.Name);
                if (antiDay == 0 && Towns(sys, "anti-slavers") is [var u, ..]) (antiDay, at) = (Day() - from, setup.Db.Find(u)!.Name);
                return rebel > 0 && antiDay > 0;
            });
            return (rebel, antiDay, rt, at);
        }

        int day0 = (int)(start / 24);
        var a = Fresh();
        Line(Markers.Length > 0 && Towns(a, "rebel-farmers").Length == 0 && (!anti || Towns(a, "anti-slavers").Length == 0) && Strength(a, "rebel-farmers") == 0 && (!anti || Strength(a, "anti-slavers") == 0),
            "the Rebel Farmers and the Anti-Slavers hold no town: strength 0 and 0");
        var one = Play(a, day0, 90);
        Console.WriteLine($"          state after {News(a).Count} pieces of news: {Hash(a):x16}");      // the same in every process: compare two logs
        foreach (var n in News(a).Where(n => n.Contains("hold no town") || n.Contains("rise in"))) Console.WriteLine("          " + n);
        Line(one.Rebel >= 30 && one.Rebel < 60, $"the Rebel Farmers rise in {one.RebelTown} after {one.Rebel} days");
        if (anti) Line(one.Anti >= 30 && one.Anti < 60, $"the Anti-Slavers rise in {one.AntiTown} after {one.Anti} days");
        Line(Strength(a, "rebel-farmers") > 0 && Strength(a, "anti-slavers") > 0, $"  their strength now: {Strength(a, "rebel-farmers"):0} and {Strength(a, "anti-slavers"):0}");
        Line(News(a).Any(n => n.Contains("The Rebel Farmers hold no town now. While ") || n.Contains("Rebel Farmers hold no town now. While ")) && News(a).Count(n => n.Contains(" rise in ")) == (anti ? 2 : 1), "  told in the chronicle: who waits, and both risings");
        if (anti) Line((bool)Call(War(a), "Shielded", Spring)!, "  Spring is shielded");
        int spring = Site(Spring);
        var b = Fresh();
        var two = Play(b, day0, 90);
        Line(one == two, "a second run in the same process: the same towns on the same days");

        // saved on day 15 and loaded
        var c = Fresh();
        Pass(c, 15);
        byte[] saved = Save(c); ulong mid = Hash(c);
        var c2 = Activator.CreateInstance(r.Sys.GetType(), Any, null, [facts, setup.Data, null], null)!;
        Call(Game(c2), "Use", w); current.SetValue(null, c2);
        Call(c2, "Read", new MemoryStream(saved));
        Line(Hash(c2) == mid, "saved on day 15 and loaded: the same state");
        var three = Play(c2, day0, 90);
        Line(three.Rebel == one.Rebel && (!anti || three.Anti == one.Anti) && three.RebelTown == one.RebelTown, $"  and they rise on the same days ({three.Rebel}, {three.Anti})");

        Set("Comebacks", false);
        var d = Fresh();
        Pass(d, 60);
        Line(Towns(d, "rebel-farmers").Length == 0 && (!anti || Towns(d, "anti-slavers").Length == 0), "setting off: 60 days later neither has a town");
        // a save of 3.17.0: with no clock the block is byte for byte the older version's
        byte[] older = Save(d);
        using (var block = new MemoryStream())
        {
            using (var bw = new BinaryWriter(block, System.Text.Encoding.UTF8, true)) War(d).GetType().GetMethod("Write", Any, [typeof(BinaryWriter)])!.Invoke(War(d), [bw]);
            Line(BitConverter.ToInt32(block.ToArray(), 0) is 8 or 9, $"  its wars block is version {BitConverter.ToInt32(block.ToArray(), 0)}, as 3.17.0 writes it");
        }
        Set("Comebacks", true);
        var d2 = Activator.CreateInstance(r.Sys.GetType(), Any, null, [facts, setup.Data, null], null)!;
        Call(Game(d2), "Use", w); current.SetValue(null, d2);
        Call(d2, "Read", new MemoryStream(older));
        int loadDay = Day();
        var late = Play(d2, loadDay, 90);
        Line(late.Rebel >= 30 && (!anti || late.Anti >= 30), $"  loaded into 3.18.0 the clock starts then: they rise {late.Rebel} and {late.Anti} days after the load");

        var e = Fresh();
        w.Uniques.Died(Tinfist, byPlayer: false);
        var dead = Play(e, day0, 70);
        if (anti) Line(dead.Anti == 0 && dead.Rebel >= 30, $"Tinfist dead: the Anti-Slavers do not return in 70 days (the Rebel Farmers do, after {dead.Rebel})");

        // a town the player's faction holds is never taken; it can be given
        var f = Fresh();
        string mine = (string)r.Mine.GetType("KuoMyFaction.Ids")!.GetField("NationKey", Any)!.GetValue(null)!;
        var target = ((IEnumerable)(r.Mine.GetType("KuoMyFaction.Injector")!.GetProperty("Towns", Any)?.GetValue(null) ?? r.Mine.GetType("KuoMyFaction.Injector")!.GetField("Towns", Any)!.GetValue(null))!)
            .Cast<object>().First(t => P<string>(t, "Town") == Spring);
        Call(War(f), "SetTownConqueror", Game(f), Spring, mine);
        touched.Add(P<string>(target, "Marker"));
        Line(Holder(f, spring) == mine, "Spring is held by the player's faction");
        var yours = Play(f, day0, 70);
        Line(yours.Anti == 0 && Holder(f, spring) == mine, "  70 days later it still is: the Anti-Slavers do not rise in it");
        var api = modAsm.GetType("KuoLivingWorld.RealmApi")!;
        var gifts = (Array)api.GetMethod("Givable", Any)!.Invoke(null, null)!;
        Line(gifts.Length == 1 && ((System.Runtime.CompilerServices.ITuple)gifts.GetValue(0)!)[0] is Spring, "  the My Faction tab can offer it back to them");
        // the button on the My Faction tab, and what pressing it does
        Type T(string n) => r.Mine.GetType("KuoMyFaction." + n)!;
        var choices = Activator.CreateInstance(T("FactionChoices"), true)!;
        choices.GetType().GetProperty("Founded")!.SetValue(choices, true); choices.GetType().GetProperty("CustomName")!.SetValue(choices, "The Test Banner");
        ((IList)P<object>(choices, "Enemies")).Add("anti-slavers");
        T("Faction").GetField("Committed", Any)!.SetValue(null, choices);
        T("Realm").GetMethod("Publish", Any)!.Invoke(null, [w]);
        foreach (var (sw, sh) in new[] { (1920, 1080), (1280, 720) })
        {
            var ui = new UiHost(); var refused = new List<string>(); ui.Diagnostic += x => refused.Add(x.Error.Message);
            using var reg = ui.Register((IUiExtension)Activator.CreateInstance(modAsm.GetType("KuoLivingWorld.ChronicleWindow")!, true)!);
            var slots = new Dictionary<string, UiRect> { [UiSlots.Overlay] = new UiRect(0, 0, sw, sh) };
            IReadOnlyList<UiControl> Draw() => ui.Arrange(UiMode.Meitou, sw, sh, new UiBindings(), slots);
            if (Draw().LastOrDefault(x => x.Caption == "Full" && x.Action.Length > 0) is { } full) ui.Dispatch(full);
            ui.Dispatch(Draw().Last(x => x.Caption == "My Faction" && x.Action.Length > 0));
            var drawn = Draw().ToList(); var win = drawn.OrderByDescending(x => x.Bounds.Width * x.Bounds.Height).First();
            float low = drawn.Where(x => x.Caption.Length > 0).Max(x => x.Bounds.Y + x.Bounds.Height);
            Line(refused.Count == 0 && drawn.Any(x => x.Caption == "Give Spring to the Anti-Slavers" && x.Action.Length > 0) && low <= win.Bounds.Y + win.Bounds.Height + 1,
                $"  {sw}x{sh}: the button \"{drawn.FirstOrDefault(x => x.Caption.StartsWith("Give "))?.Caption}\" is drawn and the tab fits ({low:0} of {win.Bounds.Y + win.Bounds.Height:0})");
        }
        var command = Activator.CreateInstance(T("RealmCommand"))!;
        command.GetType().GetProperty("Verb")!.SetValue(command, "give"); command.GetType().GetProperty("Nation")!.SetValue(command, Spring);
        string why = (string?)T("Realm").GetMethod("Command", Any)!.Invoke(null, [command]) ?? "";
        Line(!((IList)P<object>(choices, "Enemies")).Contains("anti-slavers"), "  pressed while at war with them: the war is over");
        Line(why.Contains("again when its area next loads") && Holder(f, spring) == "anti-slavers" && (bool)Call(War(f), "Shielded", Spring)! && News(f).Any(n => n.Contains("The Test Banner give Spring back")), $"  given: the Anti-Slavers hold Spring, shielded ({why}; {News(f).Last()})");
        Pass(f, 21);
        Line(!(bool)Call(War(f), "Shielded", Spring)!, "  the shield ends after 20 days");

        // the engine itself gives the town back when its area next loads
        if (anti)
        {
        w.Uniques.Died(Markers[^1], byPlayer: false); w.RunTick(); for (int n = 0; n < 4 && pop.CheckOverrides(w, spring); n++) { }
        string held = setup.Data.Sites[spring].Replacement?.Id ?? "";
        w.Uniques.Freed(Markers[^1]); w.RunTick(); for (int n = 0; n < 4 && pop.CheckOverrides(w, spring); n++) { }
        Line(held.Length > 0 && setup.Data.FactionOfSite(spring) == setup.Data.Relations.IndexOf("58229-Dialogue.mod"), $"  the engine's own choice: {setup.Db.Find(held)?.Name} -> {setup.Data.Sites[spring].Town.Name}, {setup.Data.FactionRecord(setup.Data.FactionOfSite(spring)).Name}");
        }

        foreach (var id in touched) w.Uniques.Freed(id);
        w.GameHours = start;
        current.SetValue(null, r.Sys);
    }

    // ---------------------------------------------------------------- the banners

    static void BannersOf(Rig r)
    {
        var (setup, modAsm) = (r.Setup, r.Sys.GetType().Assembly);
        var (db, data) = (setup.Db, setup.Data);
        var facts = P<object>(r.Sys, "facts");
        var fileFacts = Facts.From(FactsFile.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(r.Order.Entries.Last(e => File.Exists(Path.Combine(Path.GetDirectoryName(e.Path)!, "kuo-world.json"))).Path)!, "kuo-world.json"))), id => db.Find(id) is not null);
        var banners = modAsm.GetType("KuoLivingWorld.Banners")!;
        Line((bool)banners.GetField("s_on", Any)!.GetValue(null)!, "the hooks bind to this game's renderer");
        void Step(bool on = true) => banners.GetMethod("Step", Any)!.Invoke(null, [data, facts, on]);
        int Queued() { var q = (ICollection)banners.GetField("Redraw", Any)!.GetValue(null)!; int n = q.Count; q.GetType().GetMethod("Clear")!.Invoke(q, null); return n; }
        var known = banners.GetMethod("Read", Any)!.Invoke(null, [db])!;
        var all = P<HashSet<string>>(known, "All");
        var own = (IDictionary)P<object>(known, "Own");
        HashSet<string> OwnOf(string faction) => own.Contains(faction) ? [.. ((IEnumerable)own[faction]!).Cast<System.Runtime.CompilerServices.ITuple>().Select(t => (string)t[0]!)] : [];

        // the renderer's own objects, over the levels the game reads
        var levels = WorldLevelData.Load(Path.Combine(r.Install.DataDirectory, WorldLevelData.RelativeDirectory), r.Order.Entries, includeInteriors: true);
        var layouts = new BuildingLayouts(db, levels.Interiors);
        levels.ApplyBuildingSwaps(db, layouts);
        ResidentRuins.Apply(db, levels, layouts);        // as the game's own load: the residents name the layouts of their buildings
        var type = AccessTools.TypeByName("Meitou.Game.Rendering.Objects.WorldObjects"); var zoneT = AccessTools.TypeByName("Meitou.Game.Rendering.Objects.ZoneObjects");
        var objects = Activator.CreateInstance(type, nonPublic: true)!;
        void Put(string name, object v) { if (type.GetProperty(name, Any) is { } p) p.SetValue(objects, v); else type.GetField(name, Any)!.SetValue(objects, v); }
        Put("Database", db); Put("Install", r.Install); Put("Levels", levels); Put("Layouts", layouts);
        Put("Towns", Activator.CreateInstance(type.GetProperty("Towns", Any)!.PropertyType, db, levels)!);
        var collisions = type.GetField("_interiorCollisions", Any)!; collisions.SetValue(objects, Activator.CreateInstance(Nullable.GetUnderlyingType(collisions.FieldType) ?? collisions.FieldType, Any, null, [r.Install], null));
        using var map = TerrainHeightmap.Open(r.Install);
        var lay = AccessTools.Method(type, "LayPlacement");
        List<PlacedMesh> Draw(BuildingPlacement b)
        {
            var zone = Activator.CreateInstance(zoneT, nonPublic: true)!;
            zoneT.GetProperty("Zone")!.SetValue(zone, b.Zone);
            lay.Invoke(objects, [zone, b, map]);
            return (List<PlacedMesh>)zoneT.GetProperty("Items")!.GetValue(zone)!;
        }
        var placed = levels.Buildings().ToDictionary(b => b.Key);
        // what every other reader of the layouts gets (the navmesh, the town's contents, the lamps): the same call, outside the renderer
        string Others(IEnumerable<BuildingPlacement> bs) => string.Join("\n", bs.SelectMany(b => new[] { true, false }.SelectMany(ext =>
            db.Find(b.BuildingId) is { } rec && b.LayoutName(b.StateIn(levels), ext) is { Length: > 0 } name && layouts.Find(rec, name, ext) is { } l
                ? layouts.Items(l, b).Select(i => $"{b.Key}/{i.InstanceId}:{i.Building.StringId}@{i.Position}") : [])));

        foreach (var s in data.Sites) if (s.Replacement is not null) data.SetReplacement(s.Index, null);
        Step(); Queued();
        // the towns with a faction banner on a building, as the data files have them
        var withBanner = new Dictionary<int, List<BuildingPlacement>>();
        foreach (var s in data.Sites)
        {
            var list = s.Buildings.Select(b => placed.GetValueOrDefault(b.Key)).OfType<BuildingPlacement>().Where(b => layoutsHave(b)).ToList();
            if (list.Count > 0) withBanner[s.Index] = list;
        }
        bool layoutsHave(BuildingPlacement b) => db.Find(b.BuildingId) is { } rec && b.LayoutName(b.StateIn(levels), true) is { Length: > 0 } name
            && layouts.Find(rec, name, true) is { } l && layouts.Items(l, b).Any(i => all.Contains(i.Building.StringId));
        Console.WriteLine($"          {withBanner.Count} towns with a faction banner on {withBanner.Values.Sum(v => v.Count)} buildings; {all.Count} faction banners, {own.Count} factions with their own");
        var targets = ((IEnumerable)(r.Mine.GetType("KuoMyFaction.Injector")!.GetProperty("Towns", Any)?.GetValue(null) ?? r.Mine.GetType("KuoMyFaction.Injector")!.GetField("Towns", Any)!.GetValue(null))!)
            .Cast<object>().GroupBy(t => P<string>(t, "Town")).ToDictionary(g => g.Key, g => P<string>(g.First(), "Version"));
        string myFaction = (string)r.Mine.GetType("KuoMyFaction.Ids")!.GetField("Faction", Any)!.GetValue(null)!;
        Line(OwnOf(myFaction).Count == 0, "the player's faction has no banner of its own in the data (it had the Holy Nation's)");

        string[] Shown(List<PlacedMesh> items) => [.. items.Where(m => all.Contains(m.Owner.StringId)).Select(m => m.Owner.StringId).Distinct()];
        string Names(IEnumerable<string> ids) => string.Join(", ", ids.Select(i => db.Find(i)!.Name)) is { Length: > 0 } t ? t : "none";
        int states = 0, wrong = 0, moved = 0, others = 0, unqueued = 0, kept = 0;
        var named = new List<string>();
        foreach (var (index, buildings) in withBanner)
        {
            var site = data.Sites[index];
            if (!fileFacts.TownsByRecord.TryGetValue(site.Record.Id, out var town)) continue;
            bool print = town.Name is "Talus" or "Cairn" or "Pillarmont" || (named.Count < 5 && site.Record.Faction == "defaultEmpireFactionSID") || (named.Count < 5 && site.Record.Faction == "11624-Dialogue (10).mod");
            var first = buildings.ToDictionary(b => b.Key, Draw);
            string readers = Others(buildings);
            var line = new List<string> { $"placed ({db.Find(site.Record.Faction ?? "")?.Name}): {Names(first.Values.SelectMany(Shown).Distinct())}" };
            var versions = town.Rows.Select(x => (x.Record, Ruin: x.Condition == "ruined")).Concat(targets.TryGetValue(site.Record.Id, out var v) ? [(v, false)] : []).DistinctBy(x => x.Item1).ToList();
            foreach (var (version, ruin) in versions)
            {
                if (db.Find(version) is not { } rec) continue;
                data.SetReplacement(index, TownData.From(rec));
                Step();
                int f = data.FactionOfSite(index);
                string holder = ruin ? "" : f >= 0 ? data.FactionRecord(f).Id : "";
                bool same = holder == (site.Record.Faction ?? "");
                if (Queued() == 0 && !same && first.Values.Any(m => Shown(m).Length > 0)) { unqueued++; Console.WriteLine($"          no redraw: {town.Name} [{site.Record.Id}] {rec.Name} [{version}] ruin {ruin} holder '{holder}' first '{site.Record.Faction}' mod says {((IDictionary)banners.GetField("Map", Any)!.GetValue(null)!).Count}"); }
                var mine = OwnOf(holder);
                var seen = new List<string>();
                foreach (var b in buildings)
                {
                    states++;
                    var now = Draw(b);
                    var was = first[b.Key];
                    // a building with an owner of its own keeps that owner's banner
                    bool its = levels.FurnitureSwaps!.Value.Owners.TryGetValue(b.Key, out var o) && o != site.Record.Faction;
                    if (its) kept++;
                    var want = same || its ? Shown(was).ToHashSet() : mine;
                    var got = Shown(now);
                    seen.AddRange(got);
                    if (got.Any(g => !want.Contains(g)) || (want.Count > 0 && got.Length == 0 && Shown(was).Length > 0)) { wrong++; Console.WriteLine($"          wrong: {town.Name} {rec.Name} {b.Key}: {Names(got)}, wanted {Names(want)}"); }
                    // every other piece stays as it was, under its own name
                    static string Key(PlacedMesh m) => $"{m.PieceId}|{m.PlacementId}|{m.MeshPath}|{m.Transform}";
                    if (!now.Where(m => !all.Contains(m.Owner.StringId)).Select(Key).SequenceEqual(was.Where(m => !all.Contains(m.Owner.StringId)).Select(Key))) moved++;
                }
                line.Add($"{rec.Name}{(ruin ? " [ruins]" : "")}: {Names(seen.Distinct())}");
                if (Others(buildings) != readers) others++;
                data.SetReplacement(index, null);
                Step(); Queued();
            }
            if (first.Any(p => !Draw(placed[p.Key]).Select(m => m.MeshPath + m.Transform).SequenceEqual(p.Value.Select(m => m.MeshPath + m.Transform)))) wrong++;
            if (!print) continue;
            named.Add(town.Name);
            Console.WriteLine($"          {town.Name}: {string.Join(" / ", line)}");
        }
        bool main = db.Find("18948-Newwworld.mod") is not null && targets.ContainsKey("18948-Newwworld.mod") && withBanner.Keys.Any(i => data.Sites[i].Record.Id == "18948-Newwworld.mod");
        Line((!main || new[] { "Talus", "Cairn", "Pillarmont" }.All(named.Contains)) && named.Count > 3, $"looked at {string.Join(", ", named)} one by one");
        Line(states > (main ? 500 : 250) && wrong == 0, $"{states} drawn buildings over every holder of every such town: each shows its holder's own banner or none, and its first one again when the town goes back ({wrong} wrong; {kept} with an owner of their own kept theirs)");
        Line(moved == 0, $"  every other piece keeps its place and its name ({moved} moved)");
        Line(others == 0, $"  the navmesh's and the simulation's reading of the layouts never changes ({others} did)");
        Line(unqueued == 0, $"  every change asks for its zones to be drawn again ({unqueued} did not)");
        // the setting off
        // Talus in the normal edition; in Standalone the first town of the player's that shows a banner of its first owner
        int talus = withBanner.Keys.First(i => main ? data.Sites[i].Record.Id == "18948-Newwworld.mod" : targets.ContainsKey(data.Sites[i].Record.Id) && withBanner[i].All(b => !levels.FurnitureSwaps!.Value.Owners.ContainsKey(b.Key) || levels.FurnitureSwaps!.Value.Owners[b.Key] == data.Sites[i].Record.Faction) && withBanner[i].SelectMany(b => Shown(Draw(b))).Any());
        string old = main ? "43322-changes_otto.mod" : withBanner[talus].SelectMany(b => Shown(Draw(b))).First();
        data.SetReplacement(talus, TownData.From(db.Find(targets[data.Sites[talus].Record.Id])!));
        Step(on: false);
        Line(withBanner[talus].SelectMany(b => Shown(Draw(b))).Contains(old), $"setting off: {data.Sites[talus].Record.Name} held by the player shows its first owner's banner ({db.Find(old)!.Name}), as before");
        Step(on: true);
        Line(!withBanner[talus].SelectMany(b => Shown(Draw(b))).Any() && Queued() > 0, "  on again: none");
        // the redraw reaches the renderer's own call
        var streamerT = AccessTools.TypeByName("Meitou.Game.Rendering.Objects.ObjectStreamer");
        Line(AccessTools.Method(streamerT, "Update", [typeof(Vector3), typeof(float), typeof(int), typeof(bool)]) is { } u && Harmony.GetPatchInfo(u)?.Postfixes.Count > 0, "  the redraw hangs on ObjectStreamer.Update (not run here: it needs a graphics card)");
        data.SetReplacement(talus, null);
        Step();
    }
}
