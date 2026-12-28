using HarmonyLib;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Data.Save;
using Meitou.Simulation.Bodies;

namespace KuoLivingWorld;

/// <summary>
/// (3.20.0, "gate guards spawning naked with 1 stats" at Hive Village E and Squin) A soldier whose record gives him armour and skill but who has neither
/// was not made by his town: the game makes a saved person whose record is gone (a mod changed or removed) from the bare "Exile", and other faults end
/// the same way. When a town loads, a squad of its own with such a soldier is made afresh from its template, by the game's own mark for a squad to
/// regenerate, whatever broke it. Never a squad on a campaign, one a code mod made, one held away, nor someone the player merely robbed (his skill stays).
/// </summary>
static class GuardRepair
{
    const string Exile = "136-gamedata.quack";
    internal static int Remade;

    internal static string Install(Harmony harmony)
    {
        var state = AccessTools.Inner(typeof(PopulationSystem), "SiteState");
        var load = state is null ? null : AccessTools.Method(typeof(PopulationSystem), "Load", [typeof(World), typeof(TownSite), state]);
        if (load is null) return "off (PopulationSystem.Load not found)";
        harmony.Patch(load, prefix: new HarmonyMethod(typeof(GuardRepair), nameof(LoadPrefix)));
        return "on";
    }

    static void LoadPrefix(World world, TownSite site)
    {
        try
        {
            if (!Options.Snapshot.RepairGuards || TownHands.Data is not { } data) return;
            foreach (var p in world.Platoons.All.Where(p => p.Origin == site.Index && p.Pinned && p.State == PlatoonState.Unloaded && !p.Regenerate && p.CanRegenerate
                                                            && p.Campaign is null && !p.ModSpawned && !TownHands.HeldAway(p)).OrderBy(p => p.Id).ToList())
            {
                if (Broken(data, p) is not { } who) continue;
                p.Regenerate = true;
                Remade++;
                KuoLivingWorldMod.Context?.Log($"guards made afresh: {site.Town.Name}: {data.Db.Find(p.TemplateId)?.Name ?? p.TemplateId}: {who} had no gear and no skill");
            }
        }
        catch (Exception e) { KuoLivingWorldMod.Context?.LogError($"guard repair: {site.Town.Name}: {e.GetType().Name} {e.Message}"); }
    }

    /// <summary>A soldier of the platoon with neither gear nor skill although the squad's people have both; null: none.</summary>
    static string? Broken(PopulationData data, Platoon p)
    {
        if (p.Stored is { } stored)
            return stored.Members.FirstOrDefault(m => m.Cold.Medical is not { Dead: true } && m.Cold.Inventory is { } i && !i.Items.Any(x => x.Section != "main")
                && Weak(m.Cold.Stats) && Soldier(data, p, m.Cold.RecordId))?.Cold.Name;
        if (p.Saved is not { } saved) return null;
        foreach (var m in saved.Members)
        {
            if (m.Dead || m.Gone || !Soldier(data, p, m.Source.RecordId)) continue;
            var stats = m.Stats ?? (m.Source.Stats is { } s ? CharacterStats.ReadSave(s.Floats) : null);
            if (stats is not null && !Weak(stats)) continue;
            bool worn = m.Inventory is { } now ? now.Items.Any(x => x.Section != "main")
                : m.Source.Inventory is { } inv && m.Source.Platoon.File is { } file && SaveInventory.Read(file, inv).Any(x => x.Section != "main");
            if (!worn) return m.Source.Name;
        }
        return null;
    }

    static bool Weak(CharacterStats? s) => s is not null && s[StatsEnumerated.MeleeAttack] <= 2 && s[StatsEnumerated.Strength] <= 2 && s[StatsEnumerated.Toughness] <= 2;

    /// <summary>Whether the member should be a dressed fighter: its own record says so, or its record is gone (or already the Exile the game puts in its
    /// place) in a squad whose template makes such fighters and no Exile.</summary>
    internal static bool Soldier(PopulationData data, Platoon p, string record)
    {
        if (record != Exile && data.Db.Find(record) is { } own) return Fighter(own);
        if (data.Db.Find(p.TemplateId) is not { } t) return false;
        var made = new[] { "leader", "squad", "squad2" }.SelectMany(t.GetReferences).Select(r => r.TargetStringId).Distinct().ToList();
        return !made.Contains(Exile) && made.Any(id => data.Db.Find(id) is { } r && Fighter(r));
    }

    static bool Fighter(Meitou.Data.GameRecord r) => (FundamentalType)r.GetInt("NPC class", 0) is FundamentalType.Military or FundamentalType.LawEnforcement
        && r.GetInt("combat stats", 0) >= 10 && r.ReferenceCount("clothing") > 0;
}
