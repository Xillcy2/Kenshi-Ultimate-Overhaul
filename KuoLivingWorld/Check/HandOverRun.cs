using System.Numerics;
using System.Text.Json;
using HarmonyLib;
using KuoLivingWorld;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Simulation;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Crime;
using Meitou.Simulation.Population;

namespace KuoLivingWorldCheck;

/// <summary>
/// (3.2.0, a Discord report of 2026-11-28: "when I hand over bounties at the HNO, they get loose immediately and the guards have to pummel them to get
/// them in cages. Or they simply drop them outside the town again after the beating") The bounty hand-over on the engine's own code, with every
/// standard system: a captive knocked out, lifted by the player's man with the engine's own order, then handed to a guard
/// (<c>ArrestSystem.TakeOver</c>, the dialogue's hand-over). Two captives: one still out cold, one who came round on the shoulder (a long walk). Is
/// he out cold as he is handed over, and does the guard take him before he is loose? Never for the carrier's own friend, nor with the setting off.
/// </summary>
static class HandOverRun
{
    static int fails, passes;
    static bool verbose;

    static void Line(bool ok, string what)
    {
        if (ok) passes++; else fails++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}");
    }

    internal static int Run(string[] args)
    {
        if (args.Length < 1) { Console.Error.WriteLine("handover <order.json> [--nohook] [--verbose]"); return 2; }
        verbose = args.Contains("--verbose");
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        var lo = LoadOrder.BaseGame(install);
        lo.Entries.AddRange(order.GetProperty("mods").EnumerateArray().Select(m => new LoadOrderEntry(m.GetProperty("name").GetString()!, m.GetProperty("path").GetString()!)));
        var kuo = order.GetProperty("kuo");
        lo.Entries.Add(new LoadOrderEntry(kuo.GetProperty("name").GetString()!, kuo.GetProperty("path").GetString()!));
        var setup = Determinism.LoadSetup(install, lo);

        var harmony = new Harmony("kuo.check.handover");
        bool hooked = !args.Contains("--nohook");
        if (hooked)
        {
            string on = HandOverHooks.Install(harmony);
            Line(on == "on", $"the hand-over hook installs on the engine ({on})");
        }
        try
        {
            foreach (string guard in new[] { "42022-rebirth.mod", "11624-Dialogue (10).mod" })      // the Holy Nation Outlaws, the Shek Kingdom
            {
                Case(setup, guard, awake: false, friend: false, held: true);
                Case(setup, guard, awake: true, friend: false, held: true);
            }
            // the player's own man, or a friend, is nobody's captive: he is set down as before (the engine's own test of a put-down)
            Case(setup, "42022-rebirth.mod", awake: true, friend: true, held: false);
            if (hooked)
            {
                Options.Live.CaptivesHeld = false;
                Options.Take();
                try { Case(setup, "42022-rebirth.mod", awake: true, friend: false, held: false); }
                finally { Options.Live.CaptivesHeld = true; Options.Take(); }
            }
        }
        finally { harmony.UnpatchAll("kuo.check.handover"); }
        Console.WriteLine($"{(fails == 0 ? "PASS" : "FAIL")}  handover: {passes} checks passed, {fails} failed");
        return fails == 0 ? 0 : 1;
    }

    /// <param name="held">Whether the captive must be down as he is handed over (else: awake, as the engine leaves him).</param>
    static void Case(Determinism.Setup setup, string guardFaction, bool awake, bool friend, bool held)
    {
        const string man = "510-gamedata.base";     // Dust Bandit: an ordinary man who can fight
        var data = setup.Data;
        var relations = data.Relations;
        var systems = StandardSystems.Build(data, setup.Walk, new StandardSystemOptions { SynchronousPaths = true, Population = new PopulationSettings { Background = false },
            Arrest = new ArrestSettings { LiftFix = false } }).Systems;
        using var w = new World(new WorldSettings { Seed = 1, Threads = 1, PublishSnapshots = false, TickSeconds = 1f / 30 }, setup.Walk, systems);
        var pop = w.Systems.OfType<PopulationSystem>().Single();
        var arrests = w.Systems.OfType<ArrestSystem>().Single();
        relations.Reset();
        try
        {
            int g = relations.IndexOf(guardFaction), player = data.PlayerFaction;
            int bandits = Enumerable.Range(0, relations.Factions.Count).First(i => relations.Factions[i].Name == "Dust Bandits");
            string label = $"{relations.Factions[g].Name}, a captive {(friend ? "who is the carrier's friend, " : "")}{(awake ? "who came round on the shoulder" : "still out cold")}" +
                           (Options.Snapshot.CaptivesHeld ? "" : " (setting off)");
            foreach (var (a, b, v) in new[] { (g, player, 20f), (bandits, player, friend ? 80f : -80f), (bandits, g, -80f) })
            {
                relations.Set(a, b, v);
                relations.Set(b, a, v);
            }
            var at = Spot;
            var carrier = pop.SpawnSandbox(w, man, at, player: true, faction: null);
            var captive = pop.SpawnSandbox(w, man, at + new Vector2(12, 0), player: false, faction: bandits);
            w.Commands.Enqueue(new DebugKnockOut([captive], 600) { Tick = w.Tick });
            Run(w, 0.5);
            w.Commands.Enqueue(new PickUpOrder([carrier], captive) { Tick = w.Tick });
            bool carried = RunUntil(w, 20, () => Cold(w, carrier)?.Carrying == captive);
            if (!carried) { Line(false, $"{label}: the carrier lifts the captive"); return; }
            var guard = pop.SpawnSandbox(w, man, at + new Vector2(0, 25), player: false, faction: g);
            Run(w, 0.5);
            if (Water(w, guard) == 3 || Water(w, carrier) == 3) { Line(false, $"{label}: on dry land (a lift in deep water is instant)"); return; }
            if (awake)
            {
                w.Commands.Enqueue(new DebugWake([captive]) { Tick = w.Tick });
                RunUntil(w, 5, () => Cold(w, captive)?.CarriedAwake == true);
                if (Cold(w, captive) is not { CarriedAwake: true } || Cold(w, carrier)?.Carrying != captive)
                {
                    Line(false, $"{label}: he rides on awake");
                    return;
                }
            }
            Line(arrests.TakeOver(w, guard, carrier), $"{label}: handed over");
            bool down = Cold(w, captive) is { Medical.Incapacitated: true };
            Line(down == held, $"  he is {(held ? "out cold" : "awake")} as he is handed over ({(down ? "out cold" : "awake")})");
            // Since 0.25.0 (#1784) the carrier holds him until the guard's lift takes him off the shoulder, and that lift takes only a body that is
            // down. (No cage stands in open country: LiftFix off, so the guard lifts without one. The walk to a cage is the live run's,
            // live-feedback-340.py hand-hno.)
            double taken = -1, loose = -1;
            for (int t = 1; t <= 600; t++)
            {
                w.RunTick();
                if (Cold(w, captive) is not { } b) break;
                if (taken < 0 && b.CarriedBy == guard) taken = t / 30.0;
                if (loose < 0 && b.CarriedBy.IsNone && b.Medical is { Incapacitated: false }) loose = t / 30.0;
                if (verbose && t % 30 == 0)
                    Console.WriteLine($"info      {t / 30} s: {(b.Medical is { Incapacitated: true } ? "out cold" : "awake")}, KO {b.Medical?.KoTimer:0.0} s, carried by "
                        + (b.CarriedBy.IsNone ? "no one" : b.CarriedBy == carrier ? "the carrier" : b.CarriedBy == guard ? "the guard" : "someone"));
            }
            string how = (taken >= 0 ? $"taken by the guard after {taken:0.0} s" : "never taken by the guard")
                + (loose >= 0 ? $", loose after {loose:0.0} s" : ", never loose") + (Cold(w, captive)?.CarriedBy == carrier ? ", still on the carrier's shoulder" : "");
            if (held) Line(taken is >= 0 and <= 10 && loose < 0, $"  the guard takes him within 10 s and he is not loose in the 20 s after the hand-over ({how})");
            else Console.WriteLine($"info    in the 20 s after the hand-over: {how}");
        }
        finally { relations.Reset(); }
    }

    /// <summary>Open country on dry land, no town near. (-150000, -150000 of the first version is deep water, where a lift plays no clip.)</summary>
    static readonly Vector2 Spot = new(float.Parse(Environment.GetEnvironmentVariable("SPOTX") ?? "-60000"), float.Parse(Environment.GetEnvironmentVariable("SPOTZ") ?? "20000"));

    static readonly System.Reflection.MethodInfo WaterState = AccessTools.Method(typeof(Meitou.Simulation.Movement.MovementSystem), "WaterStateAt");

    static int Water(World w, CharacterId id) =>
        w.Characters.TryResolveNext(id, out int s) ? (int)WaterState.Invoke(null, [w.Walkability, w.Characters.Next[s].Position, w.Characters.Cold(s)!])! : -1;

    static CharacterCold? Cold(World w, CharacterId id) => w.Characters.TryResolveNext(id, out int s) ? w.Characters.Cold(s) : null;

    static void Run(World w, double seconds)
    {
        for (int i = (int)Math.Round(seconds * 30); i > 0; i--) w.RunTick();
    }

    static bool RunUntil(World w, double seconds, Func<bool> done)
    {
        for (int i = (int)Math.Round(seconds * 30); i > 0; i--)
        {
            if (done()) return true;
            w.RunTick();
        }
        return done();
    }
}
