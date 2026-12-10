using System.Numerics;
using System.Text.Json;
using HarmonyLib;
using KuoLivingWorld;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Crime;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace KuoLivingWorldCheck;

/// <summary>
/// (3.5.0, a Discord report of 2026-12-02: "HN ended up attacking Hub and their army got crushed, except everyone involved had bounties (even holy
/// chosen fodder!) so I basically got a free 20k + cats for picking up and dropping bodies off at the police station") Whether a soldier of a war
/// host is made wanted by the town it fights, on the engine's own crime rules (<c>CrimeSystem.Hit</c>: a landed melee blow between a town's
/// police-like guard and anyone else) over the real data. For every war host of the overhaul: its soldier strikes a guard of the nation it marches
/// on, and such a guard strikes him. Not wanted with the hook (the game's own rule makes him wanted: run with --nohook). The game's rule stays for
/// everyone else: the same faction's man on no campaign, the host's soldier striking a guard of a neutral, a soldier of one of the game's own raids,
/// the player's man, and the setting off.
/// </summary>
static class BountyRun
{
    static int fails, passes;

    static void Line(bool ok, string what)
    {
        if (ok) passes++; else fails++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}");
    }

    internal static int Run(string[] args)
    {
        if (args.Length < 1) { Console.Error.WriteLine("bounties <order.json> [--nohook]"); return 2; }
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        var lo = LoadOrder.BaseGame(install);
        lo.Entries.AddRange(order.GetProperty("mods").EnumerateArray().Select(m => new LoadOrderEntry(m.GetProperty("name").GetString()!, m.GetProperty("path").GetString()!)));
        var kuo = order.GetProperty("kuo");
        lo.Entries.Add(new LoadOrderEntry(kuo.GetProperty("name").GetString()!, kuo.GetProperty("path").GetString()!));
        var setup = Determinism.LoadSetup(install, lo);
        var facts = Facts.From(FactsFile.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "kuo-world.json"))), id => setup.Db.Find(id) is not null);

        var harmony = new Harmony("kuo.check.bounties");
        WarHold.Campaigns = facts.WarCampaignIds;
        bool hooked = !args.Contains("--nohook");
        if (hooked)
        {
            string on = WarBounties.Install(harmony);
            Line(on == "on", $"the hook installs on the engine ({on})");
        }
        try
        {
            // every war host against every nation its nation is at war with (the report's: the Holy Nation's against the Outlaws, at The Hub)
            foreach (var (faction, campaign) in facts.File.WarCampaigns.OrderBy(x => x.Key, StringComparer.Ordinal))
                if (facts.NationOf(faction) is { } nation)
                    foreach (var war in facts.File.Wars.Where(x => x.A == nation.Key || x.B == nation.Key))
                        Host(setup, facts, hooked, faction, campaign, war.A == nation.Key ? war.B : war.A);
        }
        finally
        {
            harmony.UnpatchAll("kuo.check.bounties");
            WarBounties.On = true;
        }
        Console.WriteLine($"{(fails == 0 ? "PASS" : "FAIL")}  bounties: {passes} checks passed, {fails} failed");
        return fails == 0 ? 0 : 1;
    }

    static void Host(Determinism.Setup setup, Facts facts, bool hooked, string faction, string campaign, string enemyNation)
    {
        var data = setup.Data;
        var relations = data.Relations;
        int f = relations.IndexOf(faction);
        var nation = facts.NationOf(faction)!;
        int enemy = facts.NationsByKey[enemyNation].Factions.Select(relations.IndexOf).FirstOrDefault(x => x >= 0, -1);
        int neutral = relations.IndexOf("1233-gamedata.base");     // the Tech Hunters: the overhaul's neutral power
        if (f < 0 || enemy < 0 || neutral < 0) { Line(false, $"{nation.Name}: its factions are in the game's data"); return; }
        string label = $"{nation.Name} ({relations.Factions[f].Name}) against {relations.Factions[enemy].Name}";
        var systems = StandardSystems.Build(data, setup.Walk, new StandardSystemOptions { SynchronousPaths = true, Population = new PopulationSettings { Background = false } }).Systems;
        var w = new World(new WorldSettings { Seed = 1, Threads = 1, PublishSnapshots = false, TickSeconds = 1f / 30 }, setup.Walk, systems);
        var pop = w.Systems.OfType<PopulationSystem>().Single();
        var crimes = w.Systems.OfType<CrimeSystem>().Single();
        relations.Reset();
        try
        {
            int player = data.PlayerFaction;
            foreach (var (them, value) in new[] { (enemy, -80f), (neutral, 0f), (player, 0f) })
            {
                relations.Set(f, them, value);
                relations.Set(them, f, value);
            }
            const string rec = "510-gamedata.base";     // a man who can fight; his class is set below (the template's is a bandit's, never booked)
            int n = 0;
            // open country, far from every town (the map's corner)
            CharacterId Put(int fac, FundamentalType cls, bool mine = false)
            {
                var id = pop.SpawnSandbox(w, rec, new Vector2(-150000 + n++ * 40, -150000), player: mine, faction: mine ? null : fac);
                if (!mine) w.Characters.Cold(id.Slot)!.NpcClass = cls;
                return id;
            }
            // a squad of its own for a man, on a platoon that marches on a campaign (none: a patrol)
            void Squad(CharacterId man, int fac, string? camp)
            {
                var c = w.Characters.Cold(man.Slot)!;
                if (c.SquadId >= 0) w.Squads.Remove(c.SquadId);
                var squad = new Squad { Id = w.Squads.NextId(), TemplateId = "kuo check", Faction = fac, Leader = man };
                c.SquadId = squad.Id;
                squad.Members.Add(man);
                w.Squads.Add(squad);
                if (camp is null) return;
                var platoon = new Platoon { Id = w.Platoons.NextId(), Origin = -1, TemplateId = "kuo check", Key = (ulong)(1000 + n), Faction = fac };
                int site = data.Sites.First(s => data.SiteFactions[s.Index] == enemy || s.Index == 0).Index;
                platoon.Campaign = new CampaignInstance { Faction = fac, Id = 1, CampaignId = camp, Enemy = enemy, Phase = 1, Target = CampaignTown.OfSite(site) };
                w.Platoons.Add(platoon);
                squad.PlatoonId = platoon.Id;
            }
            for (int i = 0; i < 3; i++) w.RunTick();
            bool Wanted(CharacterId man, int by) => crimes.IsWantedBy(w.Characters.Cold(man.Slot)!, by);
            var guard = Put(enemy, FundamentalType.LawEnforcement);
            // first the game's own rule, for a man of the same faction on no campaign (a patrol): some factions book no assault (none to fix there)
            var patrol = Put(f, FundamentalType.Military);
            Squad(patrol, f, null);
            crimes.Hit(w, patrol.Slot, guard.Slot);
            bool books = Wanted(patrol, enemy);

            // the soldier of the host strikes a guard of the town it marches on; then a guard strikes another soldier of it
            var soldier = Put(f, FundamentalType.Military);
            Squad(soldier, f, campaign);
            crimes.Hit(w, soldier.Slot, guard.Slot);
            var struck = Put(f, FundamentalType.Military);
            Squad(struck, f, campaign);
            crimes.Hit(w, guard.Slot, struck.Slot);
            if (hooked)
            {
                Line(!Wanted(soldier, enemy), $"{label}: a soldier of its war host who strikes a guard of the town is not wanted there");
                Line(!Wanted(struck, enemy) && w.Characters.Cold(struck.Slot)!.Pending is null, "  nor one a guard strikes (and no crime is pending on him)");
            }
            else if (books) Line(Wanted(soldier, enemy) && Wanted(struck, enemy), $"{label}: without the hook both soldiers are wanted by the town (the game's own rule): " +
                $"bounty {w.Characters.Cold(soldier.Slot)!.Bounties?.BookedFor(relations, enemy)?.Amount ?? 0} cats each");
            if (!books)
            {
                Console.WriteLine($"info  {label}: the game's own rule makes no one wanted by {relations.Factions[enemy].Name} for a blow on its guard: the controls are skipped");
                return;
            }
            // the game's rule for everyone else
            Line(true, "  a man of the same faction on no campaign is wanted (the game's own rule)");
            if (crimes.Factions.BookingOf(neutral) >= 0)
            {
                var keeper = Put(neutral, FundamentalType.LawEnforcement);
                var rogue = Put(f, FundamentalType.Military);
                Squad(rogue, f, campaign);
                crimes.Hit(w, rogue.Slot, keeper.Slot);
                Line(Wanted(rogue, neutral), "  a soldier of the host who strikes a neutral's guard is wanted by the neutral");
            }
            string? other = setup.Db.Records.Values.Where(r => r.Type.ToString().Contains("Campaign") && !facts.WarCampaignIds.Contains(r.StringId)
                    && !r.StringId.EndsWith("Kenshi Ultimate Overhaul.mod", StringComparison.Ordinal) && pop.CampaignOf(r.StringId) is not null)
                .Select(r => r.StringId).OrderBy(x => x, StringComparer.Ordinal).FirstOrDefault();
            if (other is not null)
            {
                var raider = Put(f, FundamentalType.Military);
                Squad(raider, f, other);
                crimes.Hit(w, raider.Slot, guard.Slot);
                Line(Wanted(raider, enemy), $"  a soldier on one of the game's own campaigns ({setup.Db.Find(other)?.Name ?? other}) is wanted (the game's own rule)");
            }
            var mine = Put(player, default, mine: true);
            crimes.Hit(w, mine.Slot, guard.Slot);
            Line(Wanted(mine, enemy), "  the player's man who strikes the guard is wanted (the game's own rule)");
            if (hooked)
            {
                WarBounties.On = false;
                try
                {
                    var off = Put(f, FundamentalType.Military);
                    Squad(off, f, campaign);
                    crimes.Hit(w, off.Slot, guard.Slot);
                    Line(Wanted(off, enemy), "  setting off: the soldier of the host is wanted (the game's own rule)");
                }
                finally { WarBounties.On = true; }
            }
        }
        finally
        {
            w.Dispose();
            relations.Reset();
        }
    }
}
