using System.Numerics;
using System.Text.Json;
using HarmonyLib;
using KuoLivingWorld;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Gameplay;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Aggro;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace KuoLivingWorldCheck;

/// <summary>
/// (3.2.0, a Discord report of 2026-11-29: "entered into shek kingdom as recruit and got attacked by them at the battle field") Whom a war host of
/// the overhaul fights, on the engine's own code over the real data. Every war host's assault package is the game's Package_WarAssault, whose
/// squads take everyone in the target town and everyone in no town for enemies (made for raids on the player's own base). For every war host:
/// the engine's answer with the overhaul's hook, then the engine's own attack-on-sight test (<c>AggroSystem.Takes</c>) of one of its soldiers
/// for the player (neutral, and an ally), a neutral faction's man, an allied nation's soldier and the enemy's soldier. A campaign that is not a
/// war host keeps the engine's answer.
/// </summary>
static class TargetsRun
{
    static int fails, passes;
    static bool Verbose;

    static void Line(bool ok, string what)
    {
        if (ok) passes++; else fails++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}");
    }

    internal static int Run(string[] args)
    {
        if (args.Length < 1) { Console.Error.WriteLine("targets <order.json> [--nohook]"); return 2; }
        Verbose = args.Contains("--verbose");
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        var lo = LoadOrder.BaseGame(install);
        lo.Entries.AddRange(order.GetProperty("mods").EnumerateArray().Select(m => new LoadOrderEntry(m.GetProperty("name").GetString()!, m.GetProperty("path").GetString()!)));
        var kuo = order.GetProperty("kuo");
        lo.Entries.Add(new LoadOrderEntry(kuo.GetProperty("name").GetString()!, kuo.GetProperty("path").GetString()!));
        var setup = Determinism.LoadSetup(install, lo);
        var (db, data) = (setup.Db, setup.Data);
        var facts = Facts.From(FactsFile.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "kuo-world.json"))), id => db.Find(id) is not null);
        var relations = data.Relations;
        relations.Reset();

        var harmony = new Harmony("kuo.check.targets");
        WarHold.Campaigns = facts.WarCampaignIds;
        if (!args.Contains("--nohook"))
        {
            string on = WarHooks.InstallTargets(harmony);
            Line(on == "on", $"the war hosts' targets hook installs on the engine ({on})");
        }
        try
        {
            const string rec = "510-gamedata.base";     // Dust Bandit: an ordinary man who can fight
            foreach (var (faction, campaign) in facts.File.WarCampaigns.OrderBy(x => x.Key, StringComparer.Ordinal))
                Host(setup, facts, relations, rec, faction, campaign);
            Others(data, facts);
        }
        finally { harmony.UnpatchAll("kuo.check.targets"); }
        Console.WriteLine($"{(fails == 0 ? "PASS" : "FAIL")}  targets: {passes} checks passed, {fails} failed");
        return fails == 0 ? 0 : 1;
    }

    static WarTargets Ask(PopulationSystem pop, World w, CampaignInstance inst) =>
        (WarTargets)AccessTools.Method(typeof(PopulationSystem), "AssaultTargets").Invoke(pop, [w, inst, true])!;

    static void Host(Determinism.Setup setup, Facts facts, FactionRelations relations, string rec, string faction, string campaign)
    {
        var data = setup.Data;
        int f = relations.IndexOf(faction);
        var nation = facts.NationOf(faction)!;
        var war = facts.File.Wars.First(x => x.A == nation.Key || x.B == nation.Key);
        int enemy = relations.IndexOf(facts.NationsByKey[war.A == nation.Key ? war.B : war.A].Factions.First(x => relations.IndexOf(x) >= 0));
        int neutral = relations.IndexOf("1233-gamedata.base");     // the Tech Hunters: the overhaul's neutral power
        // a third nation, made an ally below (no bandit faction: the engine's rule leaves those out anyway)
        int ally = new[] { "49377-rebirth.mod", "11624-Dialogue (10).mod", "42022-rebirth.mod", "58229-Dialogue.mod" }.Select(relations.IndexOf)
            .First(x => x >= 0 && x != f && x != enemy);
        if (f < 0 || enemy < 0 || neutral < 0 || ally < 0) { Line(false, $"{nation.Name}: its factions are in the game's data"); return; }
        // every standard system (bodies, fights, senses), so the soldiers are whole and the engine's own test answers as in the game
        var systems = StandardSystems.Build(data, setup.Walk, new StandardSystemOptions { SynchronousPaths = true, Population = new PopulationSettings { Background = false } }).Systems;
        var w = new World(new WorldSettings { Seed = 1, Threads = 1, PublishSnapshots = false, TickSeconds = 1f / 30 }, setup.Walk, systems);
        var pop = w.Systems.OfType<PopulationSystem>().Single();
        var aggro = w.Systems.OfType<AggroSystem>().Single();
        relations.Reset();
        try
        {
            int player = data.PlayerFaction;
            foreach (var (other, value) in new[] { (neutral, 0f), (ally, 80f), (enemy, -80f), (player, 0f) })
            {
                if (other == f) continue;
                relations.Set(f, other, value);
                relations.Set(other, f, value);
            }
            // open country, far from every town (the map's corner)
            CharacterId Put(int i, int fac, bool mine = false) => pop.SpawnSandbox(w, rec, new Vector2(-150000 + i * 30, -150000), player: mine, faction: mine ? null : fac);
            var soldier = Put(0, f);
            var me = Put(1, player, mine: true);
            var bystander = Put(2, neutral);
            var friend = Put(3, ally);
            var foe = Put(4, enemy);
            // the attack-on-sight test reads the last tick's places and bodies: a few ticks first (the controls below prove it sees them)
            for (int i = 0; i < 3; i++) w.RunTick();
            int site = data.Sites.First(s => data.SiteFactions[s.Index] == enemy || s.Index == 0).Index;
            var inst = new CampaignInstance { Faction = f, Id = 1, CampaignId = campaign, Enemy = enemy, Phase = 1, Target = CampaignTown.OfSite(site) };
            var t = Ask(pop, w, inst);
            Line(!t.Everyone && t.Faction == enemy, $"{nation.Name} ({relations.Factions[f].Name}): its storming host's extra enemy is {relations.Factions[enemy].Name} alone " +
                $"({(t.Everyone ? "EVERYONE in the town and in open country" : t.Faction >= 0 ? relations.Factions[t.Faction].Name : "none")})");
            inst.Phase = 0;
            Line(Ask(pop, w, inst) == WarTargets.None, "  on the march: no extra enemy");
            inst.Phase = 1;
            var squad = new Squad { Id = w.Squads.NextId(), TemplateId = "kuo check", Faction = f, Leader = soldier };
            var sc = w.Characters.Cold(soldier.Slot)!;
            if (sc.SquadId >= 0) w.Squads.Remove(sc.SquadId);
            sc.SquadId = squad.Id;
            squad.Members.Add(soldier);
            w.Squads.Add(squad);
            squad.War = t;
            if (Verbose)
            {
                foreach (var id in new[] { soldier, me, bystander, friend, foe })
                {
                    var c = w.Characters.Cold(id.Slot)!;
                    Console.WriteLine($"info      slot {id.Slot} {c.Name} faction {c.Faction} ({relations.Factions[c.Faction].Name}) alive {w.Characters.Previous[id.Slot].Alive} at {w.Characters.Previous[id.Slot].Position} " +
                        $"medical {(c.Medical is null ? "none" : c.Medical.Incapacitated ? "down" : "up")} fighter {c.Fighter is not null} squad {c.SquadId}; relation {relations.Get(f, c.Faction):0}");
                }
            }
            bool Takes(CharacterId who) => (bool)AccessTools.Method(typeof(AggroSystem), "Takes").Invoke(aggro,
                [w, soldier.Slot, w.Characters.Cold(soldier.Slot)!, who.Slot, w.Characters.Cold(who.Slot)!])!;
            Line(!Takes(me), $"  a player neutral to them is left alone (attacked: {Takes(me)})");
            relations.Set(f, player, 60);
            relations.Set(player, f, 60);
            Line(!Takes(me), $"  a player who is their ally is left alone (attacked: {Takes(me)})");
            relations.Set(f, player, 0);
            relations.Set(player, f, 0);
            Line(!Takes(friend), $"  an allied nation's soldier ({relations.Factions[ally].Name}, a joint march) is left alone (attacked: {Takes(friend)})");
            Line(!Takes(bystander), $"  a neutral's man is left alone (attacked: {Takes(bystander)})");
            Line(Takes(foe), $"  the enemy's soldier is attacked (attacked: {Takes(foe)})");
            relations.Set(f, player, -80);
            relations.Set(player, f, -80);
            Line(Takes(me), $"  a player they count an enemy is attacked (attacked: {Takes(me)})");
        }
        finally
        {
            w.Dispose();
            relations.Reset();
        }
    }

    /// <summary>The game's own raids (on the player's base) keep the engine's rule.</summary>
    static void Others(PopulationData data, Facts facts)
    {
        var pop = new PopulationSystem(data);
        var w = new World(new WorldSettings { Seed = 1, PublishSnapshots = false }, new OpenGroundWalkability((_, _) => 0), [pop]);
        try
        {
            int everyone = 0, asked = 0;
            foreach (var r in data.Db.Records.Values.Where(r => (int)r.Type == 54 || r.Type.ToString().Contains("Campaign")).Select(r => r.StringId).OrderBy(x => x, StringComparer.Ordinal))
            {
                if (facts.WarCampaignIds.Contains(r) || pop.CampaignOf(r) is null) continue;
                asked++;
                var t = Ask(pop, w, new CampaignInstance { Faction = 0, Id = 1, CampaignId = r, Enemy = 1, Phase = 1, Target = CampaignTown.OfSite(0) });
                if (t.Everyone) everyone++;
            }
            Line(everyone > 0, $"raids that are no war host keep the game's rule ({everyone} of {asked} storm everyone at their target, as before)");
        }
        finally { w.Dispose(); }
    }
}
