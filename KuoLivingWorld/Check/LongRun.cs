using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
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
/// The roadmap's Phase 10 milestone, "long headless runs: towns change hands only after assaults". Loads a save headless with the overhaul's load order
/// and its code mod (KuoCode, as it ships: the mod's own copy of KuoLivingWorld runs in its own load context), runs the real simulation (the engine's
/// population, war managers, campaigns and the mod's politics system) for many game days, and watches every town of the facts from outside the mod:
/// its holder is read every tenth of a game hour with this check's own WorldGame (the engine's override choice over the live unique table, where the
/// conquest markers are). Every change of holder must be explained: by an assault the war layer recorded as won at that town (its ledger, read by
/// reflection from the mod's system), or by a registry leader's change of state (a death in a loaded fight: succession, not war). A change with neither
/// fails the run. Also counted: assaults started, won and lost, the engine's own campaign log lines for the war assaults, and the time per game day.
/// (KUO Standalone, Task 5.4, F11) <c>--fresh</c> runs a new game instead of a save (<see cref="NewGame"/>; no save is opened), <c>--fall id,id</c>
/// starts with those leaders of the facts dead (read before the starting holders), and every run lists its flips (a town back with a holder it
/// lost less than <see cref="FlipDays"/> before); <c>--max-flips n</c> fails it on more. The log names the code mod's DLL and facts hashes.
/// </summary>
static class LongRun
{
    static World? s_current;

    internal const string Usage = "longrun <order.json> <save folder|--fresh> [--days n] [--tick-seconds s] [--intensity x] [--report file] [--away x,z] " +
                                  "[--probe faction] [--fall id,id] [--max-flips n] [--threads n] [--profile hours]";

    /// <summary>(Task 5.4, F11) A town that goes back to a holder it lost less than this many game days before flips.</summary>
    internal const double FlipDays = 8;

    /// <summary>The run's arguments. <see cref="Save"/> null: <c>--fresh</c>, a new game (<see cref="NewGame"/>), no save read. <see cref="Fall"/>:
    /// leaders set dead at the start. <see cref="MaxFlips"/> null: flips are only listed (the normal KUO's runs as before).</summary>
    internal sealed record RunArgs(string Order, string? Save, double Days, double Intensity, float TickSeconds, string? Report, (float X, float Z)? Away,
                                   string? Probe, IReadOnlyList<string> Fall, int? MaxFlips, int Threads = 4, double? ProfileHours = null);

    /// <summary>The arguments, or an <see cref="ArgumentException"/> that says what is wrong: an unknown option, one without its value or given twice,
    /// a number that isn't one, an empty or repeated <c>--fall</c> id (ids hold spaces: only commas split them), a negative flip limit.</summary>
    internal static RunArgs Parse(string[] args)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (args.Length < 2) throw new ArgumentException(Usage);
        if (args[1].StartsWith("--", StringComparison.Ordinal) && args[1] != "--fresh")
            throw new ArgumentException($"the second argument is a save folder or --fresh, not {args[1]}: {Usage}");
        string? save = args[1] == "--fresh" ? null : args[1];
        double days = 30, intensity = 1;
        float tickSeconds = 1f / 30;
        string? report = null, probe = null;
        (float X, float Z)? away = null;
        List<string> fall = [];
        int? maxFlips = null;
        int threads = 4;
        double? profile = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 2; i < args.Length; i++)
        {
            string name = args[i];
            if (!seen.Add(name)) throw new ArgumentException($"{name} is given twice");
            if (i + 1 >= args.Length) throw new ArgumentException($"{name} needs a value: {Usage}");
            string value = args[++i];
            double Number() => double.TryParse(value, System.Globalization.NumberStyles.Float, inv, out var d) && double.IsFinite(d) ? d
                : throw new ArgumentException($"{name} takes a number, not {value}");
            switch (name)
            {
                case "--days": days = Number(); break;
                case "--tick-seconds": tickSeconds = (float)Number(); break;
                case "--intensity": intensity = Number(); break;
                case "--report": report = value; break;
                case "--probe": probe = value; break;   // a faction: its campaigns' leaders every half game hour (diagnosis)
                case "--away":
                    var xz = value.Split(',');
                    if (xz.Length != 2 || !float.TryParse(xz[0], System.Globalization.NumberStyles.Float, inv, out float ax)
                        || !float.TryParse(xz[1], System.Globalization.NumberStyles.Float, inv, out float az))
                        throw new ArgumentException($"--away takes x,z, not {value}");
                    away = (ax, az);
                    break;
                case "--fall":
                    fall = [.. value.Split(',')];
                    if (fall.Any(f => f.Length == 0)) throw new ArgumentException($"--fall has an empty id ({value}): ids are split on commas only");
                    if (fall.GroupBy(f => f, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } twice)
                        throw new ArgumentException($"--fall names {twice.Key} twice");
                    break;
                case "--max-flips":
                    maxFlips = int.TryParse(value, System.Globalization.NumberStyles.None, inv, out int m) ? m
                        : throw new ArgumentException($"--max-flips takes a whole number of 0 or more, not {value}");
                    break;
                case "--threads":
                    threads = int.TryParse(value, System.Globalization.NumberStyles.None, inv, out int th) && th >= 1 ? th
                        : throw new ArgumentException($"--threads takes a whole number of 1 or more, not {value}");
                    break;
                case "--profile": profile = Number() is > 0 and var ph ? ph : throw new ArgumentException($"--profile takes game hours above 0, not {value}"); break;
                default: throw new ArgumentException($"unknown option {name}: {Usage}");
            }
        }
        return new RunArgs(args[0], save, days, intensity, tickSeconds, report, away, probe, fall, maxFlips, threads, profile);
    }

    /// <summary>(Task 5.4) Every <c>--fall</c> id must be a leader of the facts; else an <see cref="ArgumentException"/> naming each one that isn't,
    /// before anything runs.</summary>
    internal static void CheckFall(IReadOnlyList<string> fall, IEnumerable<string> leaders)
    {
        var known = new HashSet<string>(leaders, StringComparer.Ordinal);
        var unknown = fall.Where(f => !known.Contains(f)).ToList();
        if (unknown.Count > 0)
            throw new ArgumentException($"--fall: the facts know no leader {string.Join(", ", unknown.Select(u => $"\"{u}\""))} ({known.Count} leaders in the facts' leaders list)");
    }

    /// <summary>(Task 5.4) The run's start: the fallen leaders die first, then every watched town's holder and every leader's state are read, so the
    /// fall's own changes are not counted as the run's.</summary>
    internal static (Dictionary<int, string> Holders, Dictionary<string, byte> Leaders) Begin(IPolitics game, IReadOnlyList<string> fall, IEnumerable<int> sites,
        Func<int, string> holder, IEnumerable<string> leaderIds)
    {
        foreach (var id in fall) game.SetMarker(id, true);
        return (sites.ToDictionary(s => s, holder), leaderIds.ToDictionary(id => id, id => game.Unique(id).State, StringComparer.Ordinal));
    }

    /// <summary>Towns that went back to a holder they had lost less than <paramref name="days"/> game days before; each site has its own history (a
    /// town placed twice is two sites).</summary>
    internal static List<string> Flips(IEnumerable<(double Hours, int Site, string Town, string From, string To)> changes, double days)
    {
        var flips = new List<string>();
        foreach (var site in changes.GroupBy(c => c.Site))
        {
            var list = site.OrderBy(c => c.Hours).ToList();
            for (int i = 1; i < list.Count; i++)
                for (int j = i - 1; j >= 0 && list[i].Hours - list[j].Hours < days * 24; j--)
                    if (list[j].From == list[i].To)
                    {
                        string after = ((list[i].Hours - list[j].Hours) / 24).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
                        flips.Add($"{list[i].Town} (site {list[i].Site}): back to {list[i].To} after {after} days");
                        break;
                    }
        }
        return flips;
    }

    /// <summary>(Task 5.5) A ruin rebuilt by its recovery clock (KUO's resettlement, the facts' `recovery`): the town was in ruins for at least its
    /// clock's days, less one (the clock counts political days). A 60-day run met it: Stoat, ruined by Tengu's fall, resettled on day 32.</summary>
    internal static bool Rebuilt(IReadOnlyList<ClockFact> recovery, string town, string from, double ruinedDays) =>
        from == "(ruins)" && recovery.Any(r => r.Town == town && ruinedDays >= r.Days - 1);

    /// <summary>A run passes when every change of hands is explained and an assault was decided; with a flip limit, also when no more towns flipped.</summary>
    internal static bool Passes(int unexplained, int decided, int flips, int? maxFlips) =>
        unexplained == 0 && decided > 0 && (maxFlips is not { } m || flips <= m);

    /// <summary>(Task 5.4) The sha256 of each DLL the code mod names (its meitou.json), of its own facts and of the facts this run reads: every run's
    /// log says which build it ran.</summary>
    static List<string> Hashes(string codeMod, string facts)
    {
        static string Sha(string p) => File.Exists(p) ? Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(p))) : "missing";
        var lines = new List<string>();
        string manifest = Path.Combine(codeMod, "meitou.json");
        if (File.Exists(manifest) && JsonDocument.Parse(File.ReadAllText(manifest)).RootElement.TryGetProperty("assemblies", out var dlls))
            foreach (var d in dlls.EnumerateArray().Select(x => x.GetString() ?? ""))
                lines.Add($"{d} {Sha(Path.Combine(codeMod, d))}");
        else lines.Add($"meitou.json {(File.Exists(manifest) ? "has no assemblies" : "missing")} in {codeMod}");
        lines.Add($"code mod kuo-world.json {Sha(Path.Combine(codeMod, "kuo-world.json"))}");
        lines.Add($"facts read by the check {Sha(facts)}");
        return lines;
    }

    internal static int Run(string[] args)
    {
        RunArgs a;
        JsonElement order;
        FactsFile factsFile;
        try
        {
            a = Parse(args);
            order = JsonDocument.Parse(File.ReadAllText(a.Order)).RootElement;
            factsFile = FactsFile.Parse(File.ReadAllText(order.GetProperty("facts").GetString()!));
            CheckFall(a.Fall, factsFile.Leaders.Select(l => l.Id));
        }
        catch (ArgumentException e)
        {
            Console.Error.WriteLine($"longrun: {e.Message}");
            return 2;
        }
        double days = a.Days, intensity = a.Intensity;
        float tickSeconds = a.TickSeconds;
        string? report = a.Report, probe = a.Probe;
        var away = a.Away;
        var clock = Stopwatch.StartNew();
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        var lo = LoadOrder.BaseGame(install);
        lo.Entries.AddRange(order.GetProperty("mods").EnumerateArray().Select(m => new LoadOrderEntry(m.GetProperty("name").GetString()!, m.GetProperty("path").GetString()!)));
        var kuo = order.GetProperty("kuo");
        string kuoPath = kuo.GetProperty("path").GetString()!;
        lo.Entries.Add(new LoadOrderEntry(kuo.GetProperty("name").GetString()!, kuoPath));
        var folder = Path.GetDirectoryName(kuoPath)!;
        foreach (var h in Hashes(folder, order.GetProperty("facts").GetString()!)) Console.WriteLine($"hash      {h}");
        var setup = Determinism.LoadSetup(install, lo);
        var mod = new ModInfo(Path.GetFileName(folder), kuoPath, ModSource.Local);
        var mods = ModHost.Load(new ModHostOptions([mod], setup.Db, setup.Data, () => s_current));
        foreach (var notice in mods.Notices) Console.WriteLine($"mods      {notice}");
        if (mods.Mods.Count == 0) { Console.Error.WriteLine("the code mod did not load"); return 1; }
        Console.WriteLine($"start     the data and the code mod loaded in {clock.Elapsed.TotalSeconds:F0} s");

        var facts = Facts.From(factsFile, id => setup.Db.Find(id) is not null);
        foreach (var p in facts.Problems) Console.WriteLine($"facts     problem: {p}");
        // --fresh: no save is opened at all
        var saveGame = a.Save is null ? null : SaveGame.Load(SaveFolder.Open(Path.GetFullPath(a.Save)));
        var systems = StandardSystems.Build(setup.Data, setup.Walk, new StandardSystemOptions
        {
            SynchronousPaths = true, Extensions = mods.Simulation, Population = new PopulationSettings { Background = false },
        }).Systems;
        var settings = new WorldSettings { Seed = 1, Threads = a.Threads, MinPartitionSize = 32, PublishSnapshots = false, TickSeconds = tickSeconds };
        using var world = new World(settings, setup.Walk, systems);
        s_current = world;
        // A fresh game process starts from the FACTION records' relations; the data here is shared by every run, so they are set back first.
        setup.Data.Relations.Reset();
        if (saveGame is null)
        {
            NewGame.Begin(world, setup.Db);
            Console.WriteLine($"start     a new game ({NewGame.Start}, no save read) in {clock.Elapsed.TotalSeconds:F0} s");
        }
        else
        {
            SaveLoader.Load(world, saveGame, setup.Data, new SaveLoadOptions { Appearances = setup.Data.Appearances });
            mods.RestoreSaveData(world, saveGame.ModData);
            Console.WriteLine($"start     the save {a.Save} loaded in {clock.Elapsed.TotalSeconds:F0} s");
        }
        if (away is { } a0)
        {
            // The player's people go to an empty spot of the map: no town is loaded near them, so every war is unseen (the engine's own fights near the
            // camera are where its crossbow fault happens, section 5 of the report).
            var people = new List<CharacterId>();
            for (int i = 0; i < world.Characters.HighWater; i++)
                if (world.Characters.Next[i].Alive && world.Characters.Cold(i) is { IsPlayer: true }) people.Add(world.Characters.IdOf(i));
            var spot = new System.Numerics.Vector3(a0.X, setup.Walk.GroundHeight(a0.X, a0.Z), a0.Z);
            world.Commands.Enqueue(new DebugTeleport(people, spot) { Tick = world.Tick });
            world.Commands.Enqueue(new FocusCommand(spot) { Tick = world.Tick });
            Console.WriteLine($"run       {people.Count} player characters sent to {a0.X:0}, {a0.Z:0} (away from every town)");
        }
        else if (world.Squads.Find(world.Player.Squad) is { Leader.IsNone: false } squad)
            world.Commands.Enqueue(new FocusCommand(world.Characters.Previous[squad.Leader.Slot].Position) { Tick = world.Tick });

        var sys = world.Systems.FirstOrDefault(s => s.GetType().FullName == "KuoLivingWorld.PoliticsSystem");
        if (sys is null) { Console.Error.WriteLine("the mod's politics system is not in the world"); return 1; }
        SetOption(sys, "WarIntensity", (float)intensity);
        var game = new WorldGame(setup.Data);
        game.Use(world);
        var sites = Enumerable.Range(0, setup.Data.Sites.Count).Where(s => facts.TownsByRecord.ContainsKey(setup.Data.Sites[s].Record.Id)).ToList();
        string Holder(int s)
        {
            var t = facts.TownsByRecord[setup.Data.Sites[s].Record.Id];
            string rec = game.SiteNext(s) ?? game.SiteCurrent(s);
            var h = facts.Holdings[t.Town].TryGetValue(rec, out var x) ? x : new Holding(t.Faction, "normal");
            return h.Condition == "ruined" ? "(ruins)" : h.Faction ?? "(none)";
        }
        // (Task 5.4) the fallen leaders die first; the starting holders and leaders' states are read after, so the fall isn't counted
        var unfallen = a.Fall.Count > 0 ? sites.ToDictionary(s => s, Holder) : null;   // only to show what the fall itself moved
        var (holders, leaders) = Begin(game, a.Fall, sites, Holder, facts.LeaderIds);
        foreach (var id in a.Fall)
            Console.WriteLine($"fall      {(facts.Leaders.TryGetValue(id, out var lf) ? lf.Name : id)} ({id}) set dead at the start: state {leaders[id]}" +
                              $"{(leaders[id] == 0 ? " (dead)" : " (NOT dead)")}");
        if (a.Fall.Any(id => leaders[id] != 0)) { Console.WriteLine("FAIL      a --fall leader is not dead at the start"); s_current = null; return 1; }
        foreach (int s in sites)
            if (unfallen is not null && unfallen[s] != holders[s])
                Console.WriteLine($"fall      {facts.TownsByRecord[setup.Data.Sites[s].Record.Id].Name} (site {s}): {Name(facts, unfallen[s])} -> {Name(facts, holders[s])} " +
                                  "at the start, by the fall (its holder from the start: not a change of the run)");
        Console.WriteLine($"run       {sites.Count} towns watched, {facts.File.Conquests.Count} conquest markers, {facts.File.Wars.Count} wars, " +
                          $"{days} game days, tick {tickSeconds:0.###} s, intensity {intensity}, {world.Characters.Count} characters, start day {Math.Floor(world.GameHours / 24)}; " +
                          $"{(a.Save is null ? "a new game" : "a save")}, {a.Fall.Count} fallen leaders, flips (back within {FlipDays} game days) {(a.MaxFlips is { } mf ? $"at most {mf}" : "listed only")}");
        // (Task 7.0) the common causes in play (KUO 3.9.0): how many the facts name, and their nations
        Console.WriteLine($"aid       {facts.File.CommonCauses.Count} common causes in the facts" +
                          (facts.File.CommonCauses.Count == 0 ? "" : ": " + string.Join("; ", facts.File.CommonCauses.Select(cc => $"{(cc.Name.Length > 0 ? cc.Name : cc.Key)} ({string.Join(", ", cc.Nations)})"))));

        var changes = new List<(double Hours, int Site, string Town, string From, string To, string Why)>();
        int unexplained = 0, leaderChanges = 0;
        var ruinedSince = new Dictionary<int, double>();     // (Task 5.5) when a town fell into ruins in the run (a ruin from the start: the start)
        double start = world.GameHours, end = start + days * 24, nextSample = start, nextProbe = start, nextDay = Math.Floor(start / 24) * 24 + 24;
        // --profile h: every h game hours, the engine's own tick profile (World.Profile): ms a tick per phase and the slowest systems (diagnosis)
        double nextProfile = start + (a.ProfileHours ?? 0);
        world.Profile.Enabled = a.ProfileHours is not null;
        var watch = Stopwatch.StartNew();
        long ticks = 0;
        double lastDayMs = 0;
        int dayN = 0;
        int faults = 0;
        var faultLines = new List<string>();
        while (world.GameHours < end)
        {
            try { world.RunTick(); }
            catch (Exception e)
            {
                // An engine fault inside a tick (seen: a crossbow reload of a character with no race, MeitouClient CombatSystem.Ranged.cs): counted and
                // named, the run goes on; too many and it stops.
                faults++;
                var inner = e is AggregateException ae ? ae.Flatten().InnerExceptions[0] : e.InnerException ?? e;
                string where = inner.StackTrace?.Split('\n').FirstOrDefault()?.Trim() ?? "";
                var odd = new List<string>();
                for (int i = 0; i < world.Characters.HighWater && odd.Count < 5; i++)
                    if (world.Characters.Next[i].Alive && world.Characters.Cold(i) is { } c && (c.Race is null || c.Stats is null))
                        odd.Add($"{c.Name} ({c.RecordId}, faction {c.Faction}, race {(c.Race is null ? "none" : "ok")}, stats {(c.Stats is null ? "none" : "ok")})");
                string line = $"day {Math.Floor(world.GameHours / 24)}: {inner.GetType().Name} {where}; characters without race or stats: {(odd.Count == 0 ? "none" : string.Join(", ", odd))}";
                if (faultLines.Count < 10) faultLines.Add(line);
                Console.WriteLine($"fault     {line}");
                if (faults > 50) { Console.WriteLine("fault     more than 50 engine faults: the run stops"); break; }
            }
            ticks++;
            if (a.ProfileHours is { } every && world.GameHours >= nextProfile)
            {
                nextProfile = world.GameHours + every;
                var pr = world.Profile;
                int n = Math.Max(1, pr.Ticks);
                Console.WriteLine($"profile   h {world.GameHours - start:0.0}: {pr.Ticks} ticks, {pr.PhaseMs.Sum() / n:F2} ms a tick; " +
                                  string.Join(", ", TickProfile.PhaseNames.Select((x, k) => (x, ms: pr.PhaseMs[k] / n)).Where(x => x.ms >= 0.01).Select(x => $"{x.x} {x.ms:F2}")));
                Console.WriteLine("profile   systems (ms a tick): " + string.Join(", ", pr.SystemMs.Select((ms, k) => (name: world.Systems[k].GetType().Name, ms: ms / n))
                    .OrderByDescending(x => x.ms).Take(8).Select(x => $"{x.name} {x.ms:F2}")) + "; " +
                                  string.Join(", ", pr.Parts.OrderByDescending(x => x.Ms).Take(6).Select(x => $"{x.Name} {x.Ms / n:F2}")));
                pr.Clear();
            }
            if (world.GameHours < nextSample) continue;
            nextSample = world.GameHours + 0.1;
            if (probe is not null && world.GameHours >= nextProbe)
            {
                nextProbe = world.GameHours + 0.5;
                var pop = world.Systems.OfType<PopulationSystem>().FirstOrDefault();
                int pf = -1;
                for (int f = 0; f < setup.Data.Factions.Count; f++) if (setup.Data.Factions[f].Name == probe) { pf = f; break; }
                string you = world.Squads.Find(world.Player.Squad) is { Leader.IsNone: false } ps ? $"{world.Characters.Previous[ps.Leader.Slot].Position.X:0},{world.Characters.Previous[ps.Leader.Slot].Position.Z:0}" : "?";
                if (pop is not null && pf >= 0 && pf < pop.Wars.Count)
                    foreach (var inst in pop.Wars[pf].Actives)
                    {
                        var lead = world.Platoons.Find(inst.Leader);
                        float dist = -1;
                        if (lead is not null && inst.Target.Site >= 0)
                        {
                            var c = setup.Data.Sites[inst.Target.Site].Position;
                            dist = System.Numerics.Vector2.Distance(lead.Position, new System.Numerics.Vector2(c.X, c.Z));
                        }
                        string where = lead is null ? "no leader" : $"{lead.State} at {lead.Position.X:0},{lead.Position.Y:0}, {dist:0} from the target, goal {(lead.CampaignGoal is { } g ? $"{g.X:0},{g.Y:0}" : "none")}";
                        Console.WriteLine($"probe     h {world.GameHours:0.0}: campaign {inst.Id} phase {inst.Phase} target site {inst.Target.Site} ({(inst.Target.Site >= 0 ? setup.Data.Sites[inst.Target.Site].Town.Name : "?")}), leader {where}; platoons {inst.Platoons.Count}, reached {inst.Reached}, arrived {inst.ArrivedAt:0.0}; you at {you}");
                    }
            }
            game.Use(world);
            // leader changes (succession, not war)
            var changedLeaders = new List<string>();
            foreach (var id in facts.LeaderIds)
            {
                byte st = game.Unique(id).State;
                if (st != leaders[id]) { leaders[id] = st; changedLeaders.Add(id); }
            }
            leaderChanges += changedLeaders.Count;
            var ledger = Ledger(sys);
            foreach (int s in sites)
            {
                string h = Holder(s);
                if (h == holders[s]) continue;
                string town = setup.Data.Sites[s].Record.Id;
                int day = (int)Math.Floor(world.GameHours / 24);
                bool byAssault = ledger.Any(e => e.Town == town && Math.Abs(e.Day - day) <= 1 && e.Assault);
                bool byAbandon = ledger.Any(e => e.Town == town && Math.Abs(e.Day - day) <= 1 && !e.Assault);
                double ruinedDays = (world.GameHours - ruinedSince.GetValueOrDefault(s, start)) / 24;
                string why = byAssault ? "assault" : byAbandon ? ruinedSince.ContainsKey(s) ? "its own nation settled the ruin" : "abandoned (its nation has no leader left)" : changedLeaders.Count > 0 ? "a leader's state (succession)"
                    : Rebuilt(facts.File.Recovery, town, holders[s], ruinedDays) ? $"rebuilt by its recovery clock after {ruinedDays:0} days" : "UNEXPLAINED";
                if (why == "UNEXPLAINED") unexplained++;
                string name = facts.TownsByRecord[town].Name;
                changes.Add((world.GameHours, s, name, Name(facts, holders[s]), Name(facts, h), why));
                Console.WriteLine($"change    day {day}: {name}: {Name(facts, holders[s])} -> {Name(facts, h)} ({why})");
                holders[s] = h;
                if (h == "(ruins)") ruinedSince[s] = world.GameHours;
            }
            if (world.GameHours >= nextDay)
            {
                nextDay += 24;
                // (3.23.0) LR_SERVE: the player serves this nation from the first day; LR_DONATE: a friend's ranks are filled every day, through the
                // Career page's own commands (the purse is filled first)
                void Order(string type, params object[] args)
                {
                    var c = (SimCommand)Activator.CreateInstance(sys.GetType().Assembly.GetType("KuoLivingWorld." + type)!, args)!;
                    typeof(SimCommand).GetProperty("Tick")!.SetValue(c, world.Tick);
                    world.Commands.Enqueue(c);
                }
                if (Environment.GetEnvironmentVariable("LR_SERVE") is { Length: > 0 } lrServe && dayN == int.Parse(Environment.GetEnvironmentVariable("LR_SERVE_DAY") ?? "0")) Order("ServeCommand", lrServe);
                if (Environment.GetEnvironmentVariable("LR_DONATE") is { Length: > 0 } lrDonate && dayN > 0)
                    foreach (var to in lrDonate.Split(',')) { world.Player.Money = 1_000_000; Order("AidPowerCommand", to, 1000); }
                dayN++;
                double ms = watch.Elapsed.TotalMilliseconds;
                var (won, lost, open) = Tally(sys);
                Console.WriteLine($"day       {Math.Floor(world.GameHours / 24)}: {ticks} ticks, {(ms - lastDayMs) / 1000:F0} s for the day; assaults won {won}, lost {lost}, under way {open}; " +
                                  $"{changes.Count} changes of hands");
                lastDayMs = ms;
            }
        }
        var (w2, l2, o2) = Tally(sys);
        var news = News(sys);
        int warNews = news.Count(n => n.Kind == NewsKind.War);
        var sk = Skirmishes(sys);
        Console.WriteLine($"result    {days} game days in {watch.Elapsed.TotalMinutes:F1} min ({ticks} ticks, {watch.Elapsed.TotalMilliseconds / Math.Max(1, ticks):F2} ms a tick)");
        Console.WriteLine($"result    assaults won {w2}, lost {l2}, still under way {o2}; {warNews} war news; {changes.Count} changes of hands, " +
                          $"{changes.Count(c => c.Why == "assault")} by assault, {changes.Count(c => c.Why.StartsWith("abandoned"))} abandoned, " +
                          $"{changes.Count(c => c.Why.StartsWith("a leader"))} by a leader's state; {leaderChanges} leader changes; {unexplained} unexplained");
        Console.WriteLine($"result    skirmishes {sk.Total}: ambushes {sk.Ambushes} struck, {sk.AmbushesFailed} failed; raids {sk.RaidsWon} plundered, {sk.RaidsLost} beaten off; " +
                          $"{sk.Battles} field battles; {news.Count(n => n.Kind == NewsKind.Skirmish)} skirmish news; war assaults the engine started by itself and ended: {sk.Strays}");
        // (1.2.0) the war's turns (a side's posture changed, with its cause) and the strong side's answers
        int turns = Field(Field(sys, "War")!, "Shifts") is int t ? t : 0;
        var turnNews = news.Where(n => n.Kind == NewsKind.War && (n.Text.Contains(" now storm ", StringComparison.Ordinal) || n.Text.Contains(" now raid ", StringComparison.Ordinal)
            || n.Text.Contains(" can no longer ", StringComparison.Ordinal) || n.Text.Contains(" are reduced to ambushes", StringComparison.Ordinal) || n.Text.Contains(" fall back to smaller raids", StringComparison.Ordinal) || n.Text.StartsWith("Alarmed by", StringComparison.Ordinal)))
            .Select(n => $"day {n.Day} {n.Hour:00}:00 {n.Text}").ToList();
        Console.WriteLine($"result    turns of the war {turns}; {turnNews.Count(x => x.Contains("Alarmed by", StringComparison.Ordinal))} answers of the strong side");
        foreach (var x in turnNews) Console.WriteLine($"turn      {x}");
        // (3.9.0) the common causes: pacts formed, strikes on a second front, and their news
        var aidWar = Field(sys, "War")!;
        var aidNews = news.Where(n => n.Text.Contains(" call on ", StringComparison.Ordinal) || n.Text.Contains("Answering the call", StringComparison.Ordinal)
            || n.Text.Contains("Striking together", StringComparison.Ordinal) || n.Text.Contains("drawn off", StringComparison.Ordinal)
            || n.Text.Contains("strength drawn", StringComparison.Ordinal) || n.Text.Contains("common cause", StringComparison.Ordinal)
            || n.Text.Contains("striking at them elsewhere", StringComparison.Ordinal)).Select(n => $"day {n.Day} {n.Hour:00}:00 {n.Text}").ToList();
        Console.WriteLine($"result    common cause: {(Field(aidWar, "PactsMade") is int aidPacts ? aidPacts : -1)} pacts made, {(Field(aidWar, "Strikes") is int aidStrikes ? aidStrikes : -1)} strikes on a second front, " +
                          $"{aidNews.Count} news");
        foreach (var x in aidNews) Console.WriteLine($"aid       {x}");
        foreach (var l in WarLines(sys)) Console.WriteLine($"wars      {l}");
        foreach (var n in news.Where(n => n.Kind is NewsKind.War or NewsKind.Skirmish).TakeLast(60)) Console.WriteLine($"news      day {n.Day} {n.Hour:00}:00 {n.Text}");
        foreach (var n in news.Where(n => n.Kind == NewsKind.Career).TakeLast(60)) Console.WriteLine($"career    day {n.Day} {n.Hour:00}:00 {n.Text}");
        Console.WriteLine($"result    {faults} engine fault(s) in ticks{(faults > 0 ? " (MeitouClient's own code, listed above; not the mod's)" : "")}");
        // (Task 5.4, F11) towns that went back to a holder they lost within the window; with --max-flips more than that fails the run
        var flips = Flips(changes.Select(c => (c.Hours, c.Site, c.Town, c.From, c.To)), FlipDays);
        Console.WriteLine($"result    {flips.Count} flips (a town back with a holder it lost less than {FlipDays} game days before), " +
                          $"{(a.MaxFlips is { } lim ? $"at most {lim} allowed" : "listed only (no --max-flips)")}");
        foreach (var f in flips) Console.WriteLine($"flip      {f}");
        bool ok = Passes(unexplained, w2 + l2, flips.Count, a.MaxFlips);
        bool tooManyFlips = a.MaxFlips is { } maxF && flips.Count > maxF;
        if (report is not null)
        {
            File.WriteAllText(report, JsonSerializer.Serialize(new
            {
                days, tickSeconds, intensity, ticks, faults, fault_lines = faultLines, minutes = watch.Elapsed.TotalMinutes, won = w2, lost = l2, open = o2, unexplained, leaderChanges,
                skirmishes = new { sk.Total, sk.Ambushes, ambushes_failed = sk.AmbushesFailed, raids_won = sk.RaidsWon, raids_lost = sk.RaidsLost, sk.Battles, sk.Strays },
                skirmish_news = news.Where(n => n.Kind == NewsKind.Skirmish).Select(n => $"day {n.Day} {n.Hour:00}:00 {n.Text}"),
                turns, turn_news = turnNews,
                wars = WarLines(sys),
                changes = changes.Select(c => new { day = Math.Floor(c.Hours / 24), c.Site, c.Town, c.From, c.To, c.Why }),
                fresh = a.Save is null, fall = a.Fall, flip_days = FlipDays, flips, max_flips = a.MaxFlips,
                war_news = news.Where(n => n.Kind is NewsKind.War or NewsKind.Town).Select(n => $"day {n.Day} {n.Hour:00}:00 {n.Text}"),
                pass = ok,
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
        Console.WriteLine(ok ? "PASS      every town that changed hands did so after an assault that took it (or a leader's fate)"
            : unexplained > 0 ? "FAIL      a town changed hands with no assault and no leader's change"
            : w2 + l2 == 0 ? "FAIL      no assault was decided in the run (run longer or raise --intensity)"
            : tooManyFlips ? $"FAIL      {flips.Count} flips, more than --max-flips {a.MaxFlips}" : "FAIL      (no reason)");
        s_current = null;
        return ok ? 0 : 1;
    }

    static string Name(Facts f, string holder) => holder.StartsWith('(') ? holder : f.FactionName(holder);

    // ---- the mod's own state, read by reflection (it lives in the mod's load context, not this check's copy of the assembly)

    static object? Field(object o, string name) =>
        o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(o)
        ?? o.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(o);

    static List<(int Day, string Town, bool Assault)> Ledger(object sys)
    {
        var out_ = new List<(int, string, bool)>();
        if (Field(sys, "War") is not { } war || Field(war, "Ledger") is not System.Collections.IEnumerable list) return out_;
        foreach (var e in list)
        {
            var t = e.GetType();
            out_.Add(((int)t.GetField("Item1")!.GetValue(e)!, (string)t.GetField("Item2")!.GetValue(e)!, (bool)t.GetField("Item5")!.GetValue(e)!));
        }
        return out_;
    }

    /// <summary>(war by strength) the skirmish tallies, read by reflection from the mod's own copy (0 for a build without them).</summary>
    static (int Total, int Ambushes, int AmbushesFailed, int RaidsWon, int RaidsLost, int Battles, int Strays) Skirmishes(object sys)
    {
        var war = Field(sys, "War")!;
        int I(string n) => Field(war, n) is int v ? v : 0;
        return (I("Skirmishes"), I("Ambushes"), I("AmbushesFailed"), I("RaidsWon"), I("RaidsLost"), I("Battles"), I("strays"));
    }

    /// <summary>The Wars page's lines (postures and strengths), from the mod's own published view.</summary>
    static List<string> WarLines(object sys) =>
        Field(sys, "WarView") is { } v && Field(v, "Wars") is System.Collections.IEnumerable lines ? [.. lines.Cast<object>().Select(x => x.ToString() ?? "")] : [];

    static (int Won, int Lost, int Open) Tally(object sys)
    {
        var war = Field(sys, "War")!;
        int open = Field(war, "Assaults") is System.Collections.ICollection c ? c.Count : 0;
        return ((int)Field(war, "Won")!, (int)Field(war, "Lost")!, open);
    }

    static List<(int Day, int Hour, NewsKind Kind, string Text)> News(object sys)
    {
        var res = new List<(int, int, NewsKind, string)>();
        if (Field(sys, "Chronicle") is not { } ch || Field(ch, "News") is not System.Collections.IEnumerable list) return res;
        foreach (var n in list)
            res.Add(((int)Field(n, "Day")!, (int)Field(n, "Hour")!, (NewsKind)(byte)Convert.ChangeType(Field(n, "Kind")!, typeof(byte)), (string)Field(n, "Text")!));
        return res;
    }

    static void SetOption(object sys, string name, object value)
    {
        var options = sys.GetType().Assembly.GetType("KuoLivingWorld.Options");
        var live = options?.GetField("Live", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(null);
        live?.GetType().GetProperty(name)?.SetValue(live, value);
    }
}
