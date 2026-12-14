using HarmonyLib;
using KuoLivingWorld;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay.Construction;
using Meitou.Simulation;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Population;
using Meitou.Simulation.Production;

namespace KuoLivingWorldCheck;

/// <summary>
/// research [&lt;Kenshi folder&gt;]: the research-prerequisites rule on this game's real research list (the base game's records). A headless world
/// with the standard systems; for every research the engine's own rule offers while a requirement is unfinished (its lenient check), the rule's
/// postfix must refuse it, asked as the game asks (Meitou 0.28: <c>Available(ResearchState, ResearchData)</c>, and the old
/// <c>Available(World, ResearchData)</c>, which forwards to it). With the setting off the engine's answer stands.
/// </summary>
static class ResearchRun
{
    static int fails, passes;

    static void Line(bool ok, string what)
    {
        if (ok) passes++; else fails++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}");
    }

    internal static int Run(string[] args)
    {
        string folder = args.Length > 0 ? args[0] : Environment.GetEnvironmentVariable("KENSHI_DIR") ?? @"E:\SteamLibrary\steamapps\common\Kenshi";
        var install = GameInstall.Open(folder);
        var setup = Determinism.LoadSetup(install, LoadOrder.BaseGame(install));
        var systems = StandardSystems.Build(setup.Data, setup.Walk, new StandardSystemOptions
        {
            SynchronousPaths = true, Population = new PopulationSettings { Background = false },
        }).Systems;
        using var world = new World(new WorldSettings { Seed = 1, Threads = 1, MinPartitionSize = 32, PublishSnapshots = false }, setup.Walk, systems);
        var production = systems.OfType<ProductionSystem>().Single();
        var state = world.Research;
        var all = setup.Db.Records.Values.Where(r => r.Type == FcsRecordType.Research).Select(ResearchData.From).ToList();
        bool Engine(ResearchData r) => production.Available(state, r);

        var lenient = all.Where(r => Engine(r) && ResearchPrereqs.Unmet(setup.Db, state, r, int.MaxValue).Count > 0).ToList();
        var strict = all.Where(r => Engine(r) && ResearchPrereqs.Unmet(setup.Db, state, r, int.MaxValue).Count == 0).ToList();
        Console.WriteLine($"info  {all.Count} research records; at a new game the engine offers {lenient.Count + strict.Count}, " +
            $"{lenient.Count} of them with a requirement unfinished ({string.Join(", ", lenient.Take(4).Select(r => r.Id))})");
        Line(ResearchPrereqs.Missing().Count == 0, $"the engine members the rule needs are all here ({string.Join(", ", ResearchPrereqs.Missing())})");

        var harmony = new Harmony("kuo.check.research");
        try
        {
            Line(ResearchPrereqs.Install(harmony, setup.Db) == "on", "the rule installs");
            Line(ResearchPrereqs.On, "the setting is on by default");
            Line(lenient.Count > 0, "the base game has research the lenient rule offers too early (the case the rule exists for)");
            Line(lenient.All(r => !production.Available(state, r)), $"each of those is refused by Available(ResearchState, ResearchData) ({lenient.Count})");
            Line(lenient.All(r => !production.Available(world, r)), "and by Available(World, ResearchData), which forwards to it");
            Line(strict.All(r => production.Available(state, r)), $"research with every requirement finished is still offered ({strict.Count})");
            Options.Live.ResearchPrereqs = false;
            Options.Take();
            Line(lenient.All(r => production.Available(state, r)), "with the setting off the engine's answer stands");
        }
        finally
        {
            Options.Live.ResearchPrereqs = true;
            Options.Take();
            harmony.UnpatchAll(harmony.Id);
        }
        Console.WriteLine($"{(fails == 0 ? "PASS" : "FAIL")}      research: {passes} checks passed, {fails} failed");
        return fails == 0 ? 0 : 1;
    }
}
