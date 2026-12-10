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
using Meitou.Simulation.Combat;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace KuoLivingWorldCheck;

/// <summary>
/// (3.2.0, a Discord report of 2026-11-28: "the shopkeepers at the Tech Hunters base and at Bantam Knoll near the Hub seem to leave their positions
/// to join in on fights") The real residents of Cliff's Edge (the Tech Hunters' base) and Bantam Knoll on the real engine. For every shop with a home
/// and guards there, in a fresh world each: nobody attacks; three bandits set on a guard away from the shop; on a guard beside the keeper; on the
/// keeper. On every tick the engine's own finder of the keeper's only fight goal (143) is asked twice on the same state, with the setting off (the
/// game's rule) and on (ours): ours never sends an unattacked keeper to someone away from the shop, picks the same guard at the shop, and still
/// answers whenever the keeper is attacked. (The walk itself, with the game's rooms, is the live run's: live-feedback-320.py shop-*.)
/// </summary>
static class KeepersRun
{
    static int fails, passes;

    static void Line(bool ok, string what)
    {
        if (ok) passes++; else fails++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}");
    }

    /// <summary>What the finder answered for the keeper, tick by tick, on the same state with the setting off (the game's) and on (ours).</summary>
    /// <param name="GameOut">Ticks the game's rule sends an unattacked keeper to someone away from the shop.</param>
    /// <param name="OursOut">Ticks ours does (must be none).</param>
    /// <param name="GameIn">Ticks the game's rule picks a guard at the shop.</param>
    /// <param name="OursIn">Of those, the ticks ours picks the same guard (must be all).</param>
    /// <param name="Attacked">Ticks the keeper is attacked and the game's rule picks someone.</param>
    /// <param name="OursAttacked">Of those, the ticks ours picks someone too (must be all).</param>
    sealed record Result(bool Valid, int GameOut, int OursOut, int GameIn, int OursIn, int Attacked, int OursAttacked, bool GuardFought, float Walked);

    internal static int Run(string[] args)
    {
        if (args.Length < 1) { Console.Error.WriteLine("keepers <order.json>"); return 2; }
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        var lo = LoadOrder.BaseGame(install);
        lo.Entries.AddRange(order.GetProperty("mods").EnumerateArray().Select(m => new LoadOrderEntry(m.GetProperty("name").GetString()!, m.GetProperty("path").GetString()!)));
        var kuo = order.GetProperty("kuo");
        lo.Entries.Add(new LoadOrderEntry(kuo.GetProperty("name").GetString()!, kuo.GetProperty("path").GetString()!));
        var setup = Determinism.LoadSetup(install, lo);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var harmony = new Harmony("kuo.check.keepers");
        string on = ShopPosts.Install(harmony);
        Line(on == "on", $"the shopkeepers' hook installs on the engine ({on})");
        try
        {
            int outs = 0;
            foreach (string town in new[] { "Cliff's Edge", "Bantam Knoll" })
            {
                var site = setup.Data.Sites.First(s => s.Record.Name == town);
                foreach (string squad in Shops(setup, site))
                {
                    foreach (string where in new[] { "nobody", "away", "beside", "keeper" })
                    {
                        var r = Case(setup, site, squad, where);
                        string what = $"{town}, {squad}, attack {where}: sent out by the game's rule {r.GameOut} ticks, by ours {r.OursOut}; guard at the shop " +
                                      $"{r.GameIn}, the same by ours {r.OursIn}; attacked {r.Attacked}, answered by ours {r.OursAttacked}  [{clock.Elapsed.TotalSeconds:0} s]";
                        if (!r.Valid || (where is "away" or "beside" && !r.GuardFought)) { Line(false, $"NOT A VALID CASE: {what}"); continue; }
                        // in every case: never out unattacked, always the same guard at the shop, always an answer when attacked
                        bool rule = r.OursOut == 0 && r.OursIn == r.GameIn && r.OursAttacked == r.Attacked;
                        bool shows = where switch { "away" => r.GameOut > 0, "beside" => r.GameIn > 0, "keeper" => r.Attacked > 0, _ => r is { GameOut: 0, GameIn: 0, Attacked: 0 } };
                        Line(rule && shows, what);
                        outs += r.GameOut;
                    }
                }
            }
            // the same fights, with every think on one thread and on four: the hook must answer the same
            foreach (string town in new[] { "Cliff's Edge", "Bantam Knoll" })
            {
                var site = setup.Data.Sites.First(s => s.Record.Name == town);
                string squad = Shops(setup, site)[0];
                var runs = new List<(int Threads, ulong[] Digests, int Out)>();
                foreach (int n in new[] { 1, 1, 4 })
                {
                    threads = n;
                    digests.Clear();
                    var r = Case(setup, site, squad, "away");
                    runs.Add((n, [.. digests], r.GameOut));
                }
                threads = 2;
                int Differ(int x, int y) => Enumerable.Range(0, Math.Min(runs[x].Digests.Length, runs[y].Digests.Length)).FirstOrDefault(i => runs[x].Digests[i] != runs[y].Digests[i], -1);
                bool same = runs.All(r => r.Digests.Length == runs[0].Digests.Length) && Differ(0, 1) < 0 && Differ(0, 2) < 0;
                Line(same && runs[0].Out > 0 && runs[0].Digests.Length > 100, $"{town}, {squad}: {runs[0].Digests.Length} ticks the same twice on one thread and on four " +
                    $"(first difference: {Differ(0, 1)} / {Differ(0, 2)}, -1 = none), the hook at work (the game's rule sent the keeper out on {runs[0].Out})");
            }
            Line(outs > 0, $"the game's own rule sends keepers out to fights in these towns ({outs} ticks in all): the report");
        }
        finally { harmony.UnpatchAll("kuo.check.keepers"); }
        Console.WriteLine($"{(fails == 0 ? "PASS" : "FAIL")}  keepers: {passes} checks passed, {fails} failed");
        return fails == 0 ? 0 : 1;
    }

    /// <summary>The worlds' threads (the AI's think runs the hook in parallel) and, tick by tick, a digest of every character's place and task.</summary>
    static int threads = 2;
    static readonly List<ulong> digests = [];

    static World Open(Determinism.Setup setup, TownSite site)
    {
        var systems = StandardSystems.Build(setup.Data, setup.Walk, new StandardSystemOptions { SynchronousPaths = true, Population = new PopulationSettings { Background = false } }).Systems;
        var w = new World(new WorldSettings { Seed = 1, Threads = threads, MinPartitionSize = 8, PublishSnapshots = false, TickSeconds = 1f / 30 }, setup.Walk, systems);
        setup.Data.Relations.Reset();
        w.Systems.OfType<PopulationSystem>().Single().StartPlayer(w, NewGameStart.From(setup.Db.Find("1980-gamedata.base")!));
        w.Player.InCreation = false;
        var people = new List<CharacterId>();
        for (int i = 0; i < w.Characters.HighWater; i++)
            if (w.Characters.Next[i].Alive && w.Characters.Cold(i) is { IsPlayer: true }) people.Add(w.Characters.IdOf(i));
        // the player stands off, out of the fight, near enough to keep the town loaded
        var spot = new Vector3(site.Position.X + site.Town.Radius + 900, 0, site.Position.Z);
        spot.Y = setup.Walk.GroundHeight(spot.X, spot.Z);
        w.Commands.Enqueue(new DebugTeleport(people, spot) { Tick = w.Tick });
        w.Commands.Enqueue(new FocusCommand(new Vector3(site.Position.X, setup.Walk.GroundHeight(site.Position.X, site.Position.Z), site.Position.Z)) { Tick = w.Tick });
        // a short settling only (each case makes the world afresh): the residents are made as the town loads
        for (int i = 0; i < 30 * 20; i++) w.RunTick();
        return w;
    }

    static IEnumerable<Squad> ShopSquads(World w, TownSite site) => w.Squads.All.Where(sq => sq.Shop is not null && sq.HomeBuilding is { } home && sq.Members.Count > 1
        && w.Characters.TryResolveNext(sq.Leader, out _)
        && Vector2.Distance(new(home.Position.X, home.Position.Z), new(site.Position.X, site.Position.Z)) <= site.Town.Radius + 300);

    static List<string> Shops(Determinism.Setup setup, TownSite site)
    {
        using var w = Open(setup, site);
        return ShopSquads(w, site).Select(s => s.TemplateId).Distinct().ToList();
    }

    static Result Case(Determinism.Setup setup, TownSite site, string template, string where)
    {
        using var w = Open(setup, site);
        var data = setup.Data;
        var pop = w.Systems.OfType<PopulationSystem>().Single();
        var sq = ShopSquads(w, site).FirstOrDefault(s => s.TemplateId == template);
        if (sq is null || !w.Characters.TryResolveNext(sq.Leader, out int k)) return new(false, 0, 0, 0, 0, 0, 0, false, 0);
        var post = w.Characters.Next[k].Position;
        var home = sq.HomeBuilding!.Position;
        var guard = sq.Members.First(m => m != sq.Leader && w.Characters.TryResolveNext(m, out int t) && w.Characters.Cold(t) is { Medical.Incapacitated: false });
        // out of the town's middle: away from the shop, or beside the keeper
        var outward = Vector2.Normalize(new Vector2(home.X - site.Position.X + 0.01f, home.Z - site.Position.Z + 0.01f));
        var at = where switch
        {
            "away" => new Vector2(home.X, home.Z) + outward * 240,      // from the building, as the shop's reach is
            "beside" => new Vector2(post.X, post.Z) + outward * 35,
            _ => new Vector2(post.X, post.Z) + outward * 10,
        };
        if (where is "away" or "beside")
            w.Commands.Enqueue(new DebugTeleport([guard], new Vector3(at.X, setup.Walk.GroundHeight(at.X, at.Y), at.Y)) { Tick = w.Tick });
        w.RunTick();
        w.RunTick();
        int bandits = Enumerable.Range(0, data.Relations.Factions.Count).First(i => data.Relations.Factions[i].Name == "Dust Bandits");
        var target = where == "keeper" ? sq.Leader : guard;
        if (where != "nobody")
            for (int i = 0; i < 3; i++)
            {
                var foe = pop.SpawnSandbox(w, "510-gamedata.base", at + new Vector2(18 + 8 * i, 14), player: false, faction: bandits);
                w.Commands.Enqueue(new AttackOrder([foe], target) { Tick = w.Tick });
            }
        var combat = w.Systems.OfType<CombatSystem>().Single();
        var ai = w.Systems.OfType<AiSystem>().Single();
        var scan = AccessTools.Method(typeof(AiSystem), "ProtectScan", [typeof(World), typeof(int), typeof(TaskType), typeof(Squad)]);
        int Pick(bool stay)
        {
            Options.Live.ShopkeepersStay = stay;
            Options.Take();
            return (((int, float, float))scan.Invoke(ai, [w, k, TaskType.ProtectOwnSquad, sq])!).Item1;
        }
        bool AtShop(int slot)
        {
            var z = w.Characters.Previous[slot].Position;
            return Vector2.Distance(new(z.X, z.Z), new(home.X, home.Z)) <= ShopPosts.StallReach;     // this run's engine knows no rooms
        }
        int gameOut = 0, oursOut = 0, gameIn = 0, oursIn = 0, attacked = 0, oursAttacked = 0;
        float walked = 0;
        bool guardFought = false;
        for (int i = 0; i < 30 * 30; i++)
        {
            w.RunTick();
            if (!w.Characters.TryResolveNext(sq.Leader, out k) || w.Characters.Cold(k) is not { Medical.Incapacitated: false }) break;
            var p = w.Characters.Next[k].Position;
            walked = MathF.Max(walked, Vector2.Distance(new(p.X, p.Z), new(post.X, post.Z)));
            ulong digest = 14695981039346656037UL;
            for (int c = 0; c < w.Characters.HighWater; c++)
            {
                ref readonly var h = ref w.Characters.Next[c];
                if (!h.Alive) continue;
                foreach (ulong part in new[] { (ulong)c, BitConverter.SingleToUInt32Bits(h.Position.X), BitConverter.SingleToUInt32Bits(h.Position.Z), (ulong)h.Task })
                    digest = (digest ^ part) * 1099511628211UL;
            }
            digests.Add(digest);
            int game = Pick(false), ours = Pick(true);
            bool hit = combat.AttackerCount(w, k) > 0;
            if (hit && game >= 0)
            {
                attacked++;
                if (ours >= 0) oursAttacked++;
            }
            if (!hit && game >= 0 && game != k && !AtShop(game)) gameOut++;
            if (!hit && ours >= 0 && (ours == k || !AtShop(ours))) oursOut++;
            if (game >= 0 && game != k && AtShop(game))
            {
                gameIn++;
                if (ours == game) oursIn++;
            }
            if (w.Characters.TryResolveNext(guard, out int g) && w.Characters.Cold(g) is { InCombat: true }) guardFought = true;
        }
        return new(true, gameOut, oursOut, gameIn, oursIn, attacked, oursAttacked, guardFought, walked);
    }
}
