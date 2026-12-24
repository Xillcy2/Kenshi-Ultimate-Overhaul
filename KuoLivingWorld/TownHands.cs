using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace KuoLivingWorld;

/// <summary>
/// (1.4.0, a player report of 2026-11-15) What happens to people when an overhaul town changes hands. Two rules of the engine (both the original's)
/// made the overhaul's towns go wrong once its tables follow the leaders' states both ways:
/// <list type="number">
/// <item>A leader the player hands to another faction's jail is in a platoon of his own that keeps his home town. After a load, the engine refuses a
/// saved platoon whose home town has changed record since it was saved (spawn mode 3, <c>RefuseReplacedHome</c>) and, its template's leader being
/// unique, takes him out of the unique registry: he reads as alive and free, his town's table answers "restored", and the restored town makes him
/// again at home while he was in the cage. <see cref="Captives"/>: a platoon holding a prisoner away from its home town is where he is held, not one
/// of the town's people; it is let in as it would be in the same session without a load.</item>
/// <item>A town whose record changes makes the new record's people, and the squads it had stay (in one session; after a load spawn mode 3 drops
/// them). The old holder's people come back with every load of the town and are made afresh when they lose too many: the two holders fight there for
/// good, and a save made then writes them as the new record's people, so they stay after every later load too. <see cref="FreshTowns"/>: a
/// squad of an overhaul town whose template belongs to another of the town's records (its residents, bar squads, default resident and the
/// housemates they bring; its prisoners only while in a cage) and not to the record the town has now leaves (the engine's own despawn): at the change of holder (this session's squads), and when
/// it next comes in (a save's, which repairs a save made with 1.3.0 or earlier). A squad the current record lists with a faction of its own (a leader
/// set free who walked home, residents every record shares) always stays.</item>
/// </list>
/// Both are found by name; a missing member turns its part off with a log line. Both read the tick's copy of the settings.
/// </summary>
static class TownHands
{
    static readonly MethodInfo? Refuse = AccessTools.Method(typeof(PopulationSystem), "RefuseReplacedHome", [typeof(World), typeof(Platoon)]);
    static readonly MethodInfo? Replace = AccessTools.Method(typeof(PopulationSystem), "Replace", [typeof(World), typeof(TownSite)]);
    static readonly MethodInfo? Activate = AccessTools.Method(typeof(PopulationSystem), "Activate", [typeof(World), typeof(Platoon)]);
    // private Despawn(World, Platoon, bool killed, bool release, PlatoonGone why, int by): called as the engine's own despawn (why Despawned, by -1)
    static readonly MethodInfo? Despawn = AccessTools.Method(typeof(PopulationSystem), "Despawn",
        [typeof(World), typeof(Platoon), typeof(bool), typeof(bool), typeof(PlatoonGone), typeof(int)]);

    /// <summary>The game's data (set when the world's systems are made; one per process).</summary>
    internal static PopulationData? Data;

    /// <summary>Platoons of an earlier record that were in the world when their town changed holder: taken when they next come in.</summary>
    static readonly ConditionalWeakTable<Platoon, object> Stale = new();

    internal static int CaptivesKept, Taken, Marked, Repaired;
    internal static bool DiagnoseKept;

    /// <summary>Per overhaul town (placed record): the squad templates of each of its records, and of all of them.</summary>
    sealed record People(Dictionary<string, (HashSet<string> Free, HashSet<string> Jailed)> ByRecord, HashSet<string> All);
    static readonly Dictionary<string, People> people = new(StringComparer.Ordinal);
    static readonly Lock peopleGate = new();

    /// <summary>A record's people as template ids: the free ones (who the engine makes in a town that has the record: its residents, bar squads and
    /// default resident, with its faction's when it has no <c>residents override</c>, read by the engine's own <see cref="ResidentEntries"/>; and
    /// their housemates in turn) and the jailed ones (their prisoners, and the prisoners' housemates). A prisoners' template is often an ordinary
    /// squad of another faction (the Bele'coz keep Shek patrols in their cages): it is the town's own only while its squad is in a cage.
    /// (2.1.2) Before, only the record's own three lists were read, so a town that takes its shops from its faction (Squin, from the Shek Kingdom's
    /// residents) sent its shopkeepers, bar people and guards away at every load whenever another of its records listed them by name.</summary>
    internal static (HashSet<string> Free, HashSet<string> Jailed) PeopleOf(PopulationData data, string record, string? placed = null)
    {
        var free = new HashSet<string>(StringComparer.Ordinal);
        var jailed = new HashSet<string>(StringComparer.Ordinal);
        if (data.Db.Find(record) is not { } town) return (free, jailed);
        void Close(HashSet<string> set, Queue<string> queue, List<string>? prisoners)
        {
            while (queue.Count > 0)
            {
                if (data.Db.Find(queue.Dequeue()) is not { } template) continue;
                foreach (var q in template.GetReferences("housemates"))
                    if (set.Add(q.TargetStringId)) queue.Enqueue(q.TargetStringId);
                if (prisoners is not null) foreach (var q in template.GetReferences("prisoners")) prisoners.Add(q.TargetStringId);
            }
        }
        var queue = new Queue<string>();
        var caged = new List<string>();
        foreach (var id in ResidentEntries(data, town, record, placed))
            if (free.Add(id)) queue.Enqueue(id);
        Close(free, queue, caged);
        foreach (var id in caged) if (jailed.Add(id)) queue.Enqueue(id);
        Close(jailed, queue, null);
        return (free, jailed);
    }

    /// <summary>
    /// The squad templates the engine makes in a town that has <paramref name="record"/> (before housemates): its resident entries, bar squad entries
    /// and default resident as the engine's own <c>ResidentHomes.Entries</c>, <c>PopulationSystem.BarEntries</c> and
    /// <c>ResidentHomes.DefaultResident</c> read them, with the record's faction (for an override that names none, the placed town's, as the
    /// engine's town takes the faction it had). The town's own three lists too, whatever the engine reads of them (an entry of count 0 is still the
    /// town's), so nothing listed before is left out. A record the engine cannot read gives its own three lists only.
    /// </summary>
    static IEnumerable<string> ResidentEntries(PopulationData data, Meitou.Data.GameRecord record, string id, string? placed)
    {
        foreach (var list in (string[])["residents", "bar squads", "default resident"])
            foreach (var r in record.GetReferences(list))
                yield return r.TargetStringId;
        Meitou.Data.Gameplay.TownData? town = null;
        Meitou.Data.Gameplay.FactionData? faction = null;
        try
        {
            if (record.Type == Meitou.Data.Fcs.FcsRecordType.Town)
            {
                town = Meitou.Data.Gameplay.TownData.From(record);
                string? fid = town.Faction;
                if (fid is null && placed is not null && placed != id && data.Db.Find(placed) is { Type: Meitou.Data.Fcs.FcsRecordType.Town } p)
                    fid = Meitou.Data.Gameplay.TownData.From(p).Faction;
                int f = fid is null ? -1 : data.FactionIndex(fid);
                faction = f >= 0 && f < data.Factions.Count ? data.Factions[f] : null;
            }
        }
        catch
        {
            town = null;
        }
        if (town is null) yield break;
        foreach (var e in Meitou.Data.World.ResidentHomes.Entries(town, faction)) yield return e.Id;
        foreach (var e in PopulationSystem.BarEntries(town, faction)) yield return e.Id;
        if (Meitou.Data.World.ResidentHomes.DefaultResident(town, faction) is { } d) yield return d.Id;
    }

    static People? PeopleOfTown(PopulationData data, string placed)
    {
        if (KuoLivingWorldMod.Facts is not { } facts || !facts.TownsByRecord.TryGetValue(placed, out var town) || !facts.Holdings.TryGetValue(town.Town, out var held))
            return null;
        lock (peopleGate)
        {
            if (people.TryGetValue(placed, out var known)) return known;
            var by = new Dictionary<string, (HashSet<string> Free, HashSet<string> Jailed)>(StringComparer.Ordinal);
            foreach (var record in held.Keys.Append(placed)) by[record] = PeopleOf(data, record, placed);
            var made = new People(by, by.Values.SelectMany(x => x.Free.Concat(x.Jailed)).ToHashSet(StringComparer.Ordinal));
            people[placed] = made;
            return made;
        }
    }

    /// <summary>
    /// A squad of the town that does not belong to the record the town has now: its template is not among the current record's people and it
    /// belongs to another record of the town or carries the faction of another of the town's holders; or its template is among them but has no
    /// faction of its own (the squad took the town's faction when it was made) and the squad carries another holder's faction. A squad the current
    /// record lists with a faction of its own (Empire Peasants in a United Cities town, the Tech Hunters in an occupied Flats Lagoon: 153 records
    /// of the tables list another holder's people so) always belongs.
    /// </summary>
    static bool OfOtherRecord(PopulationData data, Platoon p, TownSite site, string? was = null)
    {
        if (PeopleOfTown(data, site.Record.Id) is not { } town || KuoLivingWorldMod.Facts is not { } facts
            || !facts.TownsByRecord.TryGetValue(site.Record.Id, out var fact) || !facts.Holdings.TryGetValue(fact.Town, out var held)) return false;
        string now = site.Replacement?.Id ?? site.Record.Id;
        var (free, caged) = town.ByRecord.TryGetValue(now, out var c) ? c : PeopleOf(data, now, site.Record.Id);
        bool listed = free.Contains(p.TemplateId) || caged.Contains(p.TemplateId) && Jailed(p);
        var h = facts.HoldingOf(fact, now);
        // a row is ruins only when it names no faction ("ruined" also labels a town its own people lost to another faction)
        int holder = h.Faction is { } hf ? data.FactionIndex(hf) : h.Condition == "ruined" ? -1 : data.FactionIndex(site.Town.Faction ?? "");
        int faction = FactionOf(data, p);
        bool otherHolder = faction >= 0 && faction != holder && held.Values.Any(o => o.Faction is { } of && data.FactionIndex(of) == faction);
        // (3.15.0) the version another mod gave the town, which it has just lost: its people are in none of our records
        if (was is not null && !held.ContainsKey(was))
        {
            otherHolder |= faction >= 0 && faction != holder && TownKeep.HolderOf(was) is { } wf && data.FactionIndex(wf) == faction;
            if (!listed && PeopleOf(data, was, site.Record.Id) is var them && (them.Free.Contains(p.TemplateId) || them.Jailed.Contains(p.TemplateId) && Jailed(p))) return true;
        }
        if (!listed) return town.All.Contains(p.TemplateId) || otherHolder;
        return otherHolder && data.Db.Find(p.TemplateId)?.GetReferences("faction") is not { Count: > 0 };
    }

    /// <summary>The engine members the two parts reach by name that this game lacks ("" when it has them all).</summary>
    internal static string Missing() =>
        string.Join(", ", new[] { (Refuse, "RefuseReplacedHome"), (Replace, "Replace"), (Activate, "Activate"), (Despawn, "Despawn") }
            .Where(x => x.Item1 is null).Select(x => "PopulationSystem." + x.Item2));

    internal static (string Captives, string Fresh) Install(Harmony harmony)
    {
        string captives, fresh;
        if (Refuse is null) captives = "off (PopulationSystem.RefuseReplacedHome not found)";
        else
        {
            harmony.Patch(Refuse, prefix: new HarmonyMethod(typeof(TownHands), nameof(RefusePrefix)));
            captives = "on";
        }
        if (Replace is null || Activate is null || Despawn is null)
            fresh = $"off (not found: {string.Join(", ", new[] { (Replace, "Replace"), (Activate, "Activate"), (Despawn, "Despawn") }.Where(x => x.Item1 is null).Select(x => "PopulationSystem." + x.Item2))})";
        else
        {
            harmony.Patch(Replace, prefix: new HarmonyMethod(typeof(TownHands), nameof(ReplacePrefix)), postfix: new HarmonyMethod(typeof(TownHands), nameof(ReplacePostfix)));
            harmony.Patch(Activate, prefix: new HarmonyMethod(typeof(TownHands), nameof(ActivatePrefix)));
            fresh = "on";
        }
        return (captives, fresh);
    }

    /// <summary>A platoon with a member jailed (or held captive) farther from its home town than the town's own radius.</summary>
    internal static bool HeldAway(Platoon p)
    {
        if (!p.Imprisoned || Data is not { } data || p.Origin < 0 || p.Origin >= data.Sites.Count) return false;
        var site = data.Sites[p.Origin];
        float radius = site.Town.SizeRadius * site.Town.TownRadiusMult;
        return Vector2.Distance(p.Position, new Vector2(site.Position.X, site.Position.Z)) > Math.Max(radius, 100f);
    }

    /// <summary>Spawn mode 3 is not applied to a platoon holding a prisoner away from home: it comes in where he is held.</summary>
    static bool RefusePrefix(Platoon p, ref bool __result)
    {
        try
        {
            if (!Options.Snapshot.CaptivesStay || p.Saved is null || !HeldAway(p)) return true;
            p.ReplacedHome = false;
            __result = false;
            CaptivesKept++;
            return false;
        }
        catch
        {
            return true;   // never into the population's step
        }
    }

    /// <summary>The town's record before the choice (null: not an overhaul town, or the part is off).</summary>
    static void ReplacePrefix(TownSite site, out string? __state)
    {
        __state = null;
        try
        {
            if (Options.Snapshot.FreshTowns && KuoLivingWorldMod.Facts?.TownsByRecord.ContainsKey(site.Record.Id) == true)
                __state = site.Replacement?.Id ?? site.Record.Id;
        }
        catch
        {
            __state = null;
        }
    }

    /// <summary>
    /// The town took a new record: when its holder changed (another faction, or ruins), the town's platoons of its earlier record go (as spawn mode
    /// 3 takes them after a load): out of the world now (the engine's despawn), or, one in the world now, when it next comes in. Not taken: the new
    /// holder's own faction (none when the town is ruins now), platoons from a save (spawn mode 3 has them), a campaign's force, a code mod's spawn,
    /// and a platoon holding a prisoner away from home.
    /// </summary>
    static void ReplacePostfix(object __instance, World world, TownSite site, bool __result, string? __state)
    {
        if (!__result || __state is null) return;
        try
        {
            string now = site.Replacement?.Id ?? site.Record.Id;
            if (now == __state || KuoLivingWorldMod.Facts is not { } facts || !facts.TownsByRecord.TryGetValue(site.Record.Id, out var town)
                || !facts.Holdings.TryGetValue(town.Town, out var held)) return;
            var before = facts.HoldingOf(town, __state);
            var after = facts.HoldingOf(town, now);
            bool ruinsBefore = before.Faction is null && before.Condition == "ruined", ruinsAfter = after.Faction is null && after.Condition == "ruined";
            if (ruinsBefore == ruinsAfter && string.Equals(before.Faction, after.Faction, StringComparison.Ordinal)) return;   // the same holder
            if (Data is not { } data) return;
            int taken = 0, marked = 0, kept = 0, notOurs = 0;
            foreach (var p in world.Platoons.All.Where(p => p.Origin == site.Index).OrderBy(p => p.Id).ToList())
            {
                if (!Ours(p)) { notOurs++; continue; }
                if (!OfOtherRecord(data, p, site, __state))
                {
                    kept++;
                    int fo = FactionOf(data, p);
                    if (DiagnoseKept) KuoLivingWorldMod.Context?.Log($"  kept: platoon {p.Id} template {p.TemplateId} faction {p.Faction} members' {fo} ({(fo >= 0 ? data.Factions[fo].Name : "?")}) state {p.State} stored {p.Stored is not null} members {p.Stored?.Members.Count ?? -1}");
                    continue;
                }
                if (p.State == PlatoonState.Unloaded)
                {
                    Despawn!.Invoke(__instance, [world, p, false, true, PlatoonGone.Despawned, -1]);
                    Taken++;
                    taken++;
                }
                else if (!Stale.TryGetValue(p, out _))
                {
                    Stale.Add(p, site.Index);
                    Marked++;
                    marked++;
                }
            }
            KuoLivingWorldMod.Context?.Log($"town changes hands: {site.Town.Name}: {taken} squads of its earlier holders out, {marked} to go when they next come in, " +
                                           $"{kept} of the town's own kept, {notOurs} not this part's (a save's, a campaign's, a prisoner held away)");
        }
        catch (Exception e)
        {
            KuoLivingWorldMod.Context?.LogError($"town made fresh: {site.Town.Name}: {e.GetType().Name} {e.Message}");
        }
    }

    /// <summary>A platoon marked when its town changed holder, or a save's squad of another of its town's records, coming in now: taken instead.</summary>
    static bool ActivatePrefix(object __instance, World world, Platoon p)
    {
        try
        {
            if (Stale.TryGetValue(p, out _))
            {
                Stale.Remove(p);
                if (!Options.Snapshot.FreshTowns || !Ours(p)) return true;
                Despawn!.Invoke(__instance, [world, p, false, true, PlatoonGone.Despawned, -1]);
                Taken++;
                return false;
            }
            if (!Options.Snapshot.FreshTowns || p.Saved is null || !SavedOurs(p) || Data is not { } data || p.Origin < 0 || p.Origin >= data.Sites.Count
                || KuoLivingWorldMod.Facts?.TownsByRecord.ContainsKey(data.Sites[p.Origin].Record.Id) != true || !OfOtherRecord(data, p, data.Sites[p.Origin]))
                return true;
            Despawn!.Invoke(__instance, [world, p, false, true, PlatoonGone.Despawned, -1]);
            Repaired++;
            return false;
        }
        catch (Exception e)
        {
            KuoLivingWorldMod.Context?.LogError($"town made fresh: platoon {p.Id}: {e.GetType().Name} {e.Message}");
            return true;
        }
    }

    /// <summary>The platoon's faction; a squad made from a template with none takes its town's, which only its members (or a save's platoon
    /// record) carry.</summary>
    static int FactionOf(PopulationData data, Platoon p)
    {
        if (p.Faction >= 0) return p.Faction;
        if (p.Stored?.Members.FirstOrDefault() is { } m) return m.Cold.Faction;
        if (p.Saved?.Source.FactionName is { Length: > 0 } name)
            for (int f = 0; f < data.Factions.Count; f++)
                if (data.Factions[f].Name == name) return f;
        return -1;
    }

    /// <summary>A member of the platoon is in a cage (the platoon's flag, set at some unloads, or a kept member's own state).</summary>
    static bool Jailed(Platoon p) => p.Imprisoned || p.Stored?.Members.Any(m => m.Cold.IsImprisoned) == true;

    /// <summary>A platoon this part may take: of this session (not a save's), no campaign's, no code mod's, no prisoner's held away from home.</summary>
    static bool Ours(Platoon p) =>
        p.Saved is null && p.Campaign is null && !p.ModSpawned && !HeldAway(p);

    /// <summary>A save's platoon this part may take: no campaign's, no code mod's, no prisoner's held away from home.</summary>
    static bool SavedOurs(Platoon p) => p.Campaign is null && !p.ModSpawned && !HeldAway(p);
}
