using System.Numerics;
using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using KuoLivingWorld;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Save;
using Meitou.Data.World;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;

namespace KuoLivingWorldCheck;

/// <summary>
/// fray &lt;order.json&gt; [--town Admag] [--then stay|away|load] [--days 3] (3.22.0, a player: "I can just pull Seta into the fray and the sheks will take
/// care of him ... both stack and bad teeth have been retaken by HN ... Seta should've been in their prison tho"): a new game; High Inquisitor Seta is put,
/// awake, among the Shek of a town and they deal with him by themselves. Then the player stays, leaves, or saves, loads and leaves, and every change of
/// his state, his cage and his two towns is printed with the hour, and the chronicle's news at the end.
/// </summary>
static partial class JailRun
{
    internal static int Fray(string[] args)
    {
        string Arg(string name, string or) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : or;
        string town = Arg("--town", "Admag"), then = Arg("--then", "away"), leader = Arg("--leader", "59164-Dialogue.mod");
        double days = double.Parse(Arg("--days", "3"), System.Globalization.CultureInfo.InvariantCulture);
        string[] names = Arg("--homes", "Stack,Bad Teeth").Split(',');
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
        host!.Start(new ModHostOptions([mod], setup.Db, setup.Data, () => s_current));
        if (host.Mods.Count == 0) { Console.WriteLine("FAIL      the code mod did not load"); return 1; }
        World Make(float tick)
        {
            var systems = StandardSystems.Build(setup.Data, setup.Walk, new StandardSystemOptions
            { SynchronousPaths = true, Extensions = host!.Simulation, Population = new PopulationSettings { Background = false } }).Systems;
            var made = new World(new WorldSettings { Seed = ulong.Parse(Arg("--seed", "1")), Threads = 2, MinPartitionSize = 32, PublishSnapshots = false, TickSeconds = tick }, setup.Walk, systems);
            s_current = made;
            setup.Data.Relations.Reset();
            return made;
        }
        LoadedSave? loaded = null;
        var w = Make(1f / 30);
        NewGame.Begin(w, setup.Db);
        for (int i = 0; i < 3; i++) w.RunTick();
        int Site(string n) => setup.Data.Sites.First(s => s.Record.Name == n).Index;
        var homes = names.Select(Site).ToArray(); int jail = Site(town);
        var ctx = new Ctx(setup, host, null!, leader, homes[0], jail, setup.Data.FactionIndex("11624-Dialogue (10).mod"));
        string Version(int s) => Name(setup, setup.Data.Sites[s].Replacement?.Id ?? setup.Data.Sites[s].Record.Id) + $" ({setup.Data.FactionRecord(setup.Data.FactionOfSite(s)).Name})";
        string last = "";
        void Look(string when = "")
        {
            var e = w.Uniques.Find(leader);
            string s = $"registry {e?.State.ToString() ?? "no entry"}";
            if (Live(w, leader) is { } id && Cold(w, id) is { } c)
            {
                string by = c.CarriedBy.IsNone ? "" : $", carried by {(Cold(w, c.CarriedBy) is { } k ? $"{k.Name} of {setup.Data.FactionRecord(k.Faction).Name}" : "?")}";
                s += $"; {(c.Medical?.Dead == true ? "dead" : c.Medical?.Incapacitated == true ? "down" : "up")}{by}, {(c.IsImprisoned ? $"in a cage of {(w.Fixtures.Find(c.InWhat ?? "") is { Owner: >= 0 } f ? setup.Data.FactionRecord(f.Owner).Name : "nobody")}, sentence {c.SentenceLength:0} h" : "not caged")}, near {Nearest(setup.Data, Pos(w, id))}";
            }
            else s += "; not in the world";
            s += "; " + string.Join(", ", homes.Select(Version));
            if (s == last && when.Length == 0) return;
            last = s;
            Console.WriteLine($"  day {Math.Floor(w.GameHours / 24)} {w.GameHours % 24:00.0} h  {(when.Length > 0 ? when + ": " : "")}{s}");
        }
        void Pass(double hours) { double end = w.GameHours + hours, next = 0; while (w.GameHours < end) Until(w, end - w.GameHours, () => { if (w.GameHours < next) return false; next = w.GameHours + 0.05; Look(); return false; }); }
        var g = setup.Db.Find(leader)!;
        Console.WriteLine($"case      {g.Name}: bounty {g.GetInt("bounty amount", 0)} ({g.GetInt("bounty chance", 0)} %) for {string.Join(", ", g.GetReferences("bounty factions").Select(r => Name(setup, r.TargetStringId)))}; taken by the people of {town}, then {then}");
        const BindingFlags Hidden = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        void News()
        {
            var ps = w.Systems.First(x => x.GetType().FullName == "KuoLivingWorld.PoliticsSystem");
            var ch = ps.GetType().GetField("Chronicle", Hidden)!.GetValue(ps)!;
            foreach (var n in (System.Collections.IEnumerable)ch.GetType().GetProperty("News", Hidden)!.GetValue(ch)!)
                if (n.ToString() is { } t && (names.Any(t.Contains) || t.Contains(g.Name.Split(' ')[^1]))) Console.WriteLine($"  news    {t}");
        }
        // --war: only the war: he is jailed (by nobody in sight), the player far away, the days pass in big steps
        if (args.Contains("--war"))
        {
            w.Dispose(); w = Make(0.25f); NewGame.Begin(w, setup.Db); for (int i = 0; i < 3; i++) w.RunTick();
            Go(ctx, w, Player(w), new Vector3(87500, 0, -70000));
            if (!args.Contains("--free")) w.Uniques.Captured(leader, false);
            int fell = 0, back = 0; var was = homes.Select(Version).ToArray();
            for (int d = 1; d <= days; d++)
            {
                Until(w, 24, () => false);
                var game = w.Systems.First(x => x.GetType().FullName == "KuoLivingWorld.PoliticsSystem"); var gm = game.GetType().GetProperty("Game", Hidden)!.GetValue(game)!;
                for (int i = 0; i < homes.Length; i++)
                {
                    string now = Name(setup, (string?)gm.GetType().GetMethod("SiteNext", Hidden)!.Invoke(gm, [homes[i]]) ?? (string)gm.GetType().GetMethod("SiteCurrent", Hidden)!.Invoke(gm, [homes[i]])!);
                    if (now == was[i]) continue;
                    Console.WriteLine($"  war     day {Math.Floor(w.GameHours / 24)}: {names[i]}: {was[i]} -> {now}, registry {w.Uniques.Find(leader)?.State}"); was[i] = now;
                    if (now.Contains("again by The Holy") || now.Contains("restored")) back++; else fell++;
                }
            }
            News();
            Console.WriteLine($"info      {days} days, seed {Arg("--seed", "1")}: {fell} falls, {back} back with the Holy Nation; he is {w.Uniques.Find(leader)?.State}");
            return 0;
        }
        if (args.Contains("--keep")) SetOption(w, "FreshTowns", false);
        var you = Player(w);
        Go(ctx, w, you, setup.Data.Sites[homes[0]].Position);
        if (!Until(w, 6, () => Live(w, leader) is { } l0 && Cold(w, l0) is not null)) { Console.WriteLine("FAIL      he never came into the world"); return 1; }
        var lead = Live(w, leader)!.Value;
        Look("at home");
        foreach (var b in Cold(w, lead)!.Bounties is { } book ? [book.ToString()!] : Array.Empty<string>()) Console.WriteLine($"          bounties {b}");
        // into the town: the player a little way off, Seta awake in the middle of it
        var at = setup.Data.Sites[jail].Position;
        // both at once, so he does not stay behind with his town when it unloads; he is held at the gate until the town has come in
        var spot = at + new Vector3(300, 0, 300); spot = new Vector3(spot.X, setup.Walk.GroundHeight(spot.X, spot.Z), spot.Z);
        for (int k = 0; k < 10; k++)
        {
            Go(ctx, w, you, spot + new Vector3(60, 0, 60));
            w.Commands.Enqueue(new DebugTeleport([lead], spot) { Tick = w.Tick });
            w.Commands.Enqueue(new DebugHeal(you) { Tick = w.Tick });
            Until(w, 0.01, () => false);
        }
        if (Cold(w, lead) is null) { Look("lost on the way"); return 1; }
        Look("at the town");
        w.Commands.Enqueue(new DebugTeleport([lead], new Vector3(at.X, setup.Walk.GroundHeight(at.X, at.Z), at.Z)) { Tick = w.Tick });
        double limit = w.GameHours + 5;
        while (w.GameHours < limit && w.Uniques.Find(leader)?.State == UniqueState.Alive)
        {
            Until(w, 0.02, () => w.Uniques.Find(leader)?.State != UniqueState.Alive);
            Look();
            if (Cold(w, lead) is null) { Look("gone from the world"); return 1; }
        }
        Look("the fray is over");
        var taken = homes.Select(Version).ToArray();
        if (args.Contains("--caged"))
        {
            // the guard's last step, as ArrestSystem.StepCaging makes it (headless worlds have no floors to walk up to the cage on: see Capture)
            var cage = FreeCage(ctx, w); var guard = Cold(w, lead)!.CarriedBy;
            if (cage is null || guard.IsNone || !w.Characters.TryResolveNext(guard, out int gs)) { Console.WriteLine($"FAIL      no cage or no guard ({cage?.Id}, {guard})"); return 1; }
            w.Systems.OfType<Meitou.Simulation.Carrying.CarrySystem>().First().LetGo(w, gs);
            bool put = w.Fixtures.Imprison(w, lead, cage, setup.Data.Bodies.Constants.PrisonTime, guard);
            Until(w, 0.02, () => false);
            Look($"put in a cage ({put})");
        }
        if (then == "load")
        {
            var s1 = SaveCapture.Capture(w, setup.Data, new SaveClock((int)(w.GameHours / 24), (int)(w.GameHours % 24), 0), loaded);
            host.CaptureSaveData(w, s1.ModData);
            w.Dispose();
            w = Make(1f / 30);
            loaded = SaveLoader.Load(w, s1, setup.Data, new SaveLoadOptions { Appearances = setup.Data.Appearances });
            host.RestoreSaveData(w, s1.ModData);
            you = Player(w);
            for (int i = 0; i < 5; i++) w.RunTick();
            Look("saved and loaded");
        }
        var far = new Vector3(87500, 0, -70000);
        void Where()
        {
            foreach (var p in w.Platoons.All.Where(p => p.TemplateId.Length > 0 && Holds(p, leader))) Console.WriteLine($"          {Platoon(setup.Data, p)}, template {Name(setup, p.TemplateId)}, state {p.State}, near {Nearest(setup.Data, new Vector3(p.Position.X, 0, p.Position.Y))}");
        }
        if (then != "stay") Go(ctx, w, you, far);
        Pass(0.3); Look("a while later"); Where();
        if (!args.Contains("--short")) foreach (int h in homes) { Go(ctx, w, you, setup.Data.Sites[h].Position); Pass(0.3); Look($"{setup.Data.Sites[h].Record.Name} visited"); Where(); }
        if (!args.Contains("--short")) { Go(ctx, w, you, at + new Vector3(400, 0, 400)); Pass(0.4); Look($"{town} visited"); Where(); }
        Go(ctx, w, you, far);
        void Reload(float tick)
        {
            var sg = SaveCapture.Capture(w, setup.Data, new SaveClock((int)(w.GameHours / 24), (int)(w.GameHours % 24), 0), loaded);
            host!.CaptureSaveData(w, sg.ModData);
            w.Dispose();
            w = Make(tick);
            loaded = SaveLoader.Load(w, sg, setup.Data, new SaveLoadOptions { Appearances = setup.Data.Appearances });
            host.RestoreSaveData(w, sg.ModData);
            you = Player(w);
            for (int i = 0; i < 5; i++) w.RunTick();
        }
        if (days > 0)
        {
            Reload(0.25f); Go(ctx, w, you, far); Look("loaded with big steps");
            for (int d = 1; d <= days; d++) { Pass(24); Look($"{d} day(s) on"); Where(); }
            Reload(1f / 30); Go(ctx, w, you, far); Look("loaded with the game's steps");
        }
        Pass(0.2);
        Go(ctx, w, you, setup.Data.Sites[homes[0]].Position); Pass(0.3); Look($"{names[0]} visited again"); Where();
        Go(ctx, w, you, at + new Vector3(3500, 0, 0)); Pass(0.15); Look($"{town} visited last"); Where();
        bool cell = Live(w, leader) is { } inCell && Cold(w, inCell) is { IsImprisoned: true };
        var end = w.Uniques.Find(leader)?.State;
        bool held = cell && end == UniqueState.Imprisoned && homes.Select(Version).SequenceEqual(taken);
        Console.WriteLine($"{(held ? "PASS" : "FAIL")}      {then}{(args.Contains("--caged") ? ", caged" : ", on the guard's shoulder")}: he sits in a cell and his towns stay taken");
        News();
        return held ? 0 : 1;
    }
}
