using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Items;
using Meitou.Simulation.Population;

namespace KuoLivingWorld;

/// <summary>
/// (3.21.0, the owner: "the vision is to see banners frequent for the wars") The armies of the nations' wars march under their banners. The banners are
/// those of "Sashimono: Banners of the Wasteland" (Workshop 3863974625, Banner.mod), a required mod of the normal KUO. By itself it gives one banner to
/// each roaming squad; here a share of every war squad (a setting) wears one: sieges, raids, joint armies, relief and the player's own power.
/// <para>
/// A squad gets them once: when the engine first makes its people (<c>PopulationSystem.SpawnSquad</c>), or, for a squad already in the world or stored
/// from an earlier visit, when the army takes it in (<c>PopulationSystem.Join</c>). After that they are the soldiers' own gear: kept
/// when the squad unloads or the game is saved, and one the player loots is not made again. A power without a banner there (the Hook Raiders, the
/// Tidebound) marches without. Without Banner.mod nothing here runs.
/// </para>
/// <para>
/// A besieged town answers: when a siege stands at its walls, the same share of its holder's armed people raise the holder's banner (<see cref="Step"/>),
/// once per siege. Which sieges were answered is saved, so a banner the player
/// loots does not come back with a load.
/// </para>
/// </summary>
static class WarBanners
{
    internal const string File = "Banner.mod", Section = "banner";

    /// <summary>Each warring faction's banner. The player's own power picks one of seven, dyed in its colours (<see cref="OwnBanners"/>).</summary>
    internal static readonly IReadOnlyDictionary<string, string> Of = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["1083-gamedata.base"] = "13-Banner.mod",           // The Holy Nation
        ["defaultEmpireFactionSID"] = "15-Banner.mod",      // United Cities
        ["11624-Dialogue (10).mod"] = "17-Banner.mod",      // Shek Kingdom
        ["1088-gamedata.base"] = "21-Banner.mod",           // Traders Guild
        ["58229-Dialogue.mod"] = "25-Banner.mod",           // Anti-Slavers
        ["51646-Dialogue.mod"] = "930-Banner.mod",          // Empire Peasants
        ["62806-rebirth.mod"] = "970-Banner.mod",           // Crab Raiders
        ["62805-rebirth.mod"] = "1080-Banner.mod",          // Reavers
        ["1084-gamedata.base"] = "1090-Banner.mod",         // Slave Traders
        ["49377-rebirth.mod"] = "1100-Banner.mod",          // Flotsam Ninjas
        ["42022-rebirth.mod"] = "1110-Banner.mod",          // Holy Nation Outlaws
        ["54297-rebirth.mod"] = "1180-Banner.mod",          // Rebel Farmers
    };

    internal const string OwnFaction = "9001001-KuoMyFaction.mod";

    internal static readonly IReadOnlyDictionary<string, string> OwnBanners = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Crossed Cleavers"] = "1020-Banner.mod", ["Beak Thing"] = "1010-Banner.mod", ["Bonedog"] = "1030-Banner.mod", ["Bloody Hand"] = "1040-Banner.mod",
        ["Empty Bowl"] = "1050-Banner.mod", ["Beep"] = "1060-Banner.mod", ["Triquetra"] = "1120-Banner.mod",
    };

    static RngPurpose s_purpose;
    static bool s_failed;

    /// <summary>Whether the banner mod's records are in the game's data.</summary>
    internal static bool Present(GameDatabase db) => db.Find("13-Banner.mod") is not null;

    internal static string Install(Harmony harmony, GameDatabase db, RngPurpose purpose)
    {
        if (!Present(db)) return $"off ({File} is not enabled)";
        var spawn = AccessTools.Method(typeof(PopulationSystem), "SpawnSquad");
        if (spawn is null || spawn.ReturnType != typeof(Squad) || !spawn.GetParameters().Any(p => p.Name == "platoonId" && p.ParameterType == typeof(int)))
            return "off (not in this Meitou: PopulationSystem.SpawnSquad)";
        var join = AccessTools.Method(typeof(PopulationSystem), "Join", [typeof(World), typeof(CampaignInstance), typeof(Platoon), typeof(bool)]);
        if (join is null) return "off (not in this Meitou: PopulationSystem.Join)";
        (s_purpose, s_failed, s_on) = (purpose, false, true);
        harmony.Patch(spawn, postfix: new HarmonyMethod(typeof(WarBanners), nameof(Made)));
        harmony.Patch(join, postfix: new HarmonyMethod(typeof(WarBanners), nameof(Joined)));
        return "on";
    }

    // ---------------------------------------------------------------- the besieged town

    /// <summary>The sieges whose town has raised its banners (saved), and since which tick the people of the others' towns are there (not saved).</summary>
    static readonly Dictionary<string, long> s_there = new(StringComparer.Ordinal);
    static readonly SortedSet<string> s_raised = new(StringComparer.Ordinal);
    static readonly Lock s_gate = new();
    static bool s_on;

    static string Key(Assault a) => $"{a.Faction}:{a.Id}:{a.StartDay}";

    /// <summary>A squad of the town's holder that lives there and keeps no shop.</summary>
    static bool Guards(PopulationData data, Squad squad) =>
        squad.Shop is null && (uint)squad.Town < (uint)data.SiteFactions.Count && data.SiteFactions[squad.Town] == squad.Faction;

    static bool Armed(Inventory bag) => bag.Items.Any(i => i.Type is FcsRecordType.Weapon or FcsRecordType.Crossbow && i.Section is "hip" or "back");

    /// <summary>A town that loads gets its people a few squads a tick, and its shops their keepers after that: this many ticks (4 s) after the first.</summary>
    internal const int Settle = 120;

    /// <summary>Every tick, after the war layer looked at its operations: a town in the world whose siege has reached the walls raises its banners, the
    /// share taken over all its armed people. Once per siege: its people keep them, as all their gear, when the town leaves the world and comes back.</summary>
    internal static void Step(World world, PopulationData data, IReadOnlyList<Assault> assaults, Func<string, int> siteOf)
    {
        if (!s_on || s_failed) return;
        lock (s_gate)
        {
            if (s_raised.Count > 0) s_raised.RemoveWhere(k => !assaults.Any(a => Key(a) == k));
        }
        var o = Options.Snapshot;
        if (!o.Wars || o.WarBannerShare <= 0) return;
        PopulationSystem? pop = null;
        foreach (var a in assaults)
        {
            if (a.Kind != OpKind.Siege || a.AtTarget < 0 || siteOf(a.Town) is not (>= 0 and var site)) continue;
            pop ??= world.Systems.OfType<PopulationSystem>().FirstOrDefault();
            if (pop is null) return;
            string key = Key(a);
            lock (s_gate) if (s_raised.Contains(key)) continue;
            if (pop.StatusOf(site) != SiteStatus.Loaded) { s_there.Remove(key); continue; }
            if (!s_there.TryGetValue(key, out long since))
            {
                if (world.Squads.All.Any(q => q.Town == site && q.TownOwn && Guards(data, q))) s_there[key] = world.Tick;
                continue;
            }
            if (world.Tick - since < Settle) continue;
            s_there.Remove(key);
            lock (s_gate) s_raised.Add(key);
            Raise(world, data, [.. world.Squads.All.Where(q => q.Town == site && q.TownOwn && Guards(data, q)).OrderBy(q => q.Id).SelectMany(q => Members(world, q))], data.SiteFactions[site], o, guards: true);
        }
    }

    const int Magic = 0x4B554247;   // "KUBG"

    internal static void Reset() { lock (s_gate) { s_raised.Clear(); s_there.Clear(); } }

    /// <summary>The answered sieges, last in the sidecar and only when there are any (a save without them reads as none).</summary>
    internal static void Write(Stream stream)
    {
        lock (s_gate)
        {
            if (s_raised.Count == 0) return;
            using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
            w.Write(Magic);
            w.Write(s_raised.Count);
            foreach (var k in s_raised) w.Write(k);
        }
    }

    internal static void Read(Stream stream)
    {
        lock (s_gate)
        {
            s_raised.Clear();
            using var r = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
            try
            {
                if (r.ReadInt32() != Magic) return;
                for (int n = r.ReadInt32(); n > 0; n--) s_raised.Add(r.ReadString());
            }
            catch (EndOfStreamException) { }        // a save from before 3.21.0, or with no siege answered
        }
    }

    // ---------------------------------------------------------------- the banners

    static string? BannerFor(string faction, Options o) =>
        faction == OwnFaction ? OwnBanners.GetValueOrDefault(o.OwnWarBanner) : Of.GetValueOrDefault(faction);

    /// <summary>How many of a squad's <paramref name="able"/> soldiers carry a banner: the share, rounded up, so the smallest band has one.</summary>
    internal static int Wanted(int able, int percent) => able <= 0 || percent <= 0 ? 0 : Math.Min(able, (int)Math.Ceiling(able * percent / 100.0));

    static void Made(World world, int platoonId, Squad? __result)
    {
        if (s_failed || platoonId < 0 || __result is not { } squad || TownHands.Data is not { } data) return;
        var o = Options.Snapshot;
        if (o.WarBannerShare <= 0 || world.Platoons.Find(platoonId)?.Campaign is not { } war || !WarHold.Campaigns.Contains(war.CampaignId)) return;
        Raise(world, data, Members(world, squad), squad.Faction, o, guards: false);
    }

    /// <summary>An army took in a squad that has its people already: one in the world, or one stored since it last was (a new one has none yet).</summary>
    static void Joined(World world, CampaignInstance inst, Platoon p)
    {
        if (s_failed || !WarHold.Campaigns.Contains(inst.CampaignId) || TownHands.Data is not { } data) return;
        var o = Options.Snapshot;
        if (o.WarBannerShare <= 0) return;
        if (p.State == PlatoonState.Loaded && world.Squads.Find(p.SquadId) is { } squad) Raise(world, data, Members(world, squad), p.Faction, o, guards: false);
        else if (p.Stored is { Members.Count: > 0 } stored)
            Raise(world, data, [.. stored.Members.Where(m => m.WithheldBy is null).Select((m, i) => new Bearer(m.Cold, m.Leader, Rng.StableHash(m.Cold.Name) ^ (ulong)i))], p.Faction, o, guards: false);
    }

    /// <summary>Someone who may carry a banner: whether they lead the squad, and the number their draw is made with.</summary>
    readonly record struct Bearer(CharacterCold Cold, bool Leader, ulong Key);

    static List<Bearer> Members(World world, Squad squad)
    {
        var list = new List<Bearer>();
        foreach (var id in squad.Members)
            if (world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot) is { } cold) list.Add(new Bearer(cold, id == squad.Leader, Rng.Key(id)));
        return list;
    }

    /// <summary>One squad of an army, or the squads of a besieged town together, raise their faction's banners; any error ends the banners, not the war.</summary>
    static void Raise(World world, PopulationData data, IReadOnlyList<Bearer> people, int faction, Options o, bool guards)
    {
        if ((uint)faction >= (uint)data.Factions.Count || BannerFor(data.Factions[faction].Id, o) is not { } banner) return;
        try { Give(world, data, people, banner, o.WarBannerShare, guards); }
        catch (Exception e)
        {
            s_failed = true;        // looks only: the war goes on without
            KuoLivingWorldMod.Context?.LogError($"war banners stopped: {e.GetType().Name}: {e.Message}");
        }
    }

    static void Give(World world, PopulationData data, IReadOnlyList<Bearer> people, string banner, int percent, bool guards)
    {
        if (data.Items.Create(banner, 1, 0) is not { } sample) return;
        var able = new List<Bearer>();
        int have = 0;
        foreach (var m in people)
        {
            if (m.Cold is not { IsPlayer: false, Inventory: { } bag } cold || cold.Medical is { Dead: true }) continue;
            if (cold.SlaveState != 0 || data.Db.Find(cold.RecordId) is not { Type: FcsRecordType.Character } || !sample.WearableBy(cold.Race?.StringId)) continue;
            if (guards && !Armed(bag)) continue;                        // a town's farmers and servants raise none
            if (bag.Items.Any(i => i.Section == Section)) have++;       // the banner mod's own bearer
            else able.Add(m);
        }
        int more = Wanted(able.Count + have, percent) - have;
        if (more <= 0) return;
        // an army squad's leader first (a town's squads are mostly one or two people: their leaders would take them all), then a draw that is the same on every machine
        foreach (var (cold, _, _) in able.OrderBy(m => !guards && m.Leader ? 0 : 1).ThenBy(m => Rng.Hash(world.Seed, m.Key, s_purpose)).Take(more))
        {
            if (data.Items.Create(banner, 1, Quality(cold)) is not { } item) continue;
            item.Section = Section;
            cold.Inventory!.Items.Add(item);
            CharacterRefresh.Refresh(data, cold, CharacterRefreshKind.Equipment);
        }
    }

    /// <summary>The better the fighter, the better the cloth: a grade for every 15 points of melee skill, rags below 15.</summary>
    static int Quality(CharacterCold cold)
    {
        float skill = cold.Stats is { } s ? (s[StatsEnumerated.MeleeAttack] + s[StatsEnumerated.MeleeDefence]) / 2 : 0;
        return CharacterGenerator.QualityOfGrade(Math.Clamp((int)(skill / 15), 0, 5));
    }
}
