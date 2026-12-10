using System.Reflection;
using HarmonyLib;
using Meitou.Data.World;

namespace KuoLivingWorld;

/// <summary>
/// (2.1.2, a Discord report of 2026-11-26: "quite a few missing shopkeepers in Squin, and a bar run by the Northern Nobles, empty") Towns that
/// 2.1.1 and earlier left without their own people get them back, once, in a save made before 2.1.2. Two harms, both fixed for new games:
/// <list type="number">
/// <item>(1.4.0-2.1.1) <see cref="TownHands"/> read a record's people without its faction's lists, so at every load it sent away a town's
/// shopkeepers, barmen, guards, bar people and recruits whenever the town took them from its faction (Squin's from the Shek Kingdom) and another
/// of its records listed them by name. The engine never makes a made town's people again, so they stayed gone.</item>
/// <item>(1.0.0-2.1.1) the overhaul's envoys, story recruits and heads were residents at priority 5, so each took a building first: Squin's bar
/// went to the Northern Nobles' envoy (shown as the Northern Nobles' and empty), and the barracks it pushed out lost their house.</item>
/// </list>
/// When a town of the overhaul loads from such a save (no 2.1.2 block in the sidecar) for the first time, and its saved people show either harm
/// (a squad its record houses that regenerates is missing; one of the overhaul's people that now lives as a bar squad is among its squads), its
/// saved squads leave (the engine's own despawn, as <see cref="TownHands"/> does; never a campaign's, a code mod's or a prisoner held away) and the
/// engine makes the town afresh, as after a change of version. Each town is looked at once per save; a 2.1.2 save writes which.
/// Found by name; a missing member turns the part off with a log line.
/// </summary>
static class TownRepair
{
    /// <summary>(KUO Standalone) The suffix of our record ids, and whether saves made with this edition can need the repair at all (the facts'
    /// edition block; the normal KUO: always). Set once when the mod starts (<see cref="Use(EditionFact?)"/>), before any save is read.</summary>
    internal static string Ours { get; private set; } = "-Kenshi Ultimate Overhaul.mod";
    internal static bool Needed { get; private set; } = true;
    internal const string NotNeeded = "not needed";

    internal static void Use(EditionFact? edition) => Use(edition?.IdSuffix ?? "-Kenshi Ultimate Overhaul.mod", edition?.RepairTowns ?? true);

    internal static void Use(string ours, bool needed)
    {
        lock (gate)
        {
            Ours = ours;
            Needed = needed;
            if (!needed) Pending = false;
        }
    }

    const int Magic = 0x4B555248;   // "KURH"
    const int BlockVersion = 1;

    static readonly Type? StateType = AccessTools.Inner(typeof(PopulationSystem), "SiteState");
    static readonly MethodInfo? Load = StateType is null ? null : AccessTools.Method(typeof(PopulationSystem), "Load", [typeof(World), typeof(TownSite), StateType]);
    static readonly FieldInfo? RepopulateField = StateType is null ? null : AccessTools.Field(StateType, "Repopulate");
    static readonly FieldInfo? SwitchedAwayField = StateType is null ? null : AccessTools.Field(StateType, "SwitchedAway");
    static readonly MethodInfo? Despawn = AccessTools.Method(typeof(PopulationSystem), "Despawn",
        [typeof(World), typeof(Platoon), typeof(bool), typeof(bool), typeof(PlatoonGone), typeof(int)]);

    /// <summary>The save was made before 2.1.2 (its sidecar has no block of this part): towns are looked at when they load.</summary>
    internal static bool Pending;

    /// <summary>The towns looked at in this game (placement instance ids), saved.</summary>
    static readonly HashSet<string> Checked = new(StringComparer.Ordinal);
    static readonly Lock gate = new();

    internal static int Remade, Looked;

    /// <summary>A new world: nothing pending until a save's sidecar says so.</summary>
    internal static void Reset()
    {
        lock (gate)
        {
            Pending = false;
            Checked.Clear();
            Remade = Looked = 0;
        }
    }

    internal static string Install(Harmony harmony)
    {
        if (!Needed) return NotNeeded;
        var missing = new[] { (StateType as object, "PopulationSystem.SiteState"), (Load, "PopulationSystem.Load"), (RepopulateField, "SiteState.Repopulate"),
                              (SwitchedAwayField, "SiteState.SwitchedAway"), (Despawn, "PopulationSystem.Despawn") }.Where(x => x.Item1 is null).Select(x => x.Item2).ToList();
        if (missing.Count > 0) return $"off (not found: {string.Join(", ", missing)})";
        harmony.Patch(Load, prefix: new HarmonyMethod(typeof(TownRepair), nameof(LoadPrefix)));
        return "on";
    }

    // ---------------------------------------------------------------- the sidecar block (after the politics and the recruiters)

    internal static void Write(Stream stream)
    {
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        lock (gate)
        {
            w.Write(Magic);
            w.Write(BlockVersion);
            w.Write(Pending);
            w.Write(Checked.Count);
            foreach (var k in Checked.OrderBy(x => x, StringComparer.Ordinal)) w.Write(k);
        }
    }

    /// <summary>Reads the block if the sidecar has one; none (a save made before 2.1.2): <see cref="Pending"/>. A note to log.</summary>
    internal static string Read(Stream stream)
    {
        lock (gate)
        {
            Checked.Clear();
            if (!Needed) { Pending = false; return "towns: no old-save repair in this edition"; }
            Pending = true;
            try
            {
                if (!stream.CanSeek || stream.Length - stream.Position < 13) return "towns: a save made before 2.1.2: towns 2.1.1 emptied are made afresh when they load";
                using var r = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
                if (r.ReadInt32() != Magic || r.ReadInt32() != BlockVersion) return "towns: no 2.1.2 block: towns 2.1.1 emptied are made afresh when they load";
                Pending = r.ReadBoolean();
                int n = r.ReadInt32();
                for (int i = 0; i < n; i++) Checked.Add(r.ReadString());
                return $"towns: {(Pending ? $"{Checked.Count} towns looked at, the rest when they load" : "nothing to repair")}";
            }
            catch (Exception e)
            {
                Checked.Clear();
                Pending = true;
                return $"towns: the 2.1.2 block is unreadable ({e.GetType().Name}): towns are looked at when they load";
            }
        }
    }

    // ---------------------------------------------------------------- the town's load

    /// <summary>The engine starts loading a town (zones ready): a town of the overhaul loaded the first time from a save made before 2.1.2, whose
    /// saved people show the harm, loses its saved squads and is made afresh by this very load.</summary>
    static void LoadPrefix(object __instance, World world, TownSite site, object state)
    {
        try
        {
            if (!Pending || !Options.Snapshot.RepairTowns || TownHands.Data is not { } data || KuoLivingWorldMod.Facts is not { } facts) return;
            string key = site.InstanceId.Length > 0 ? site.InstanceId : site.Record.Id;
            lock (gate) { if (!Checked.Add(key)) return; }
            if (!facts.TownsByRecord.ContainsKey(site.Record.Id)) return;
            var own = world.Platoons.All.Where(p => p.Origin == site.Index && p.Saved is not null && p.State == PlatoonState.Unloaded
                                                    && p.Campaign is null && !p.ModSpawned && !TownHands.HeldAway(p)).OrderBy(p => p.Id).ToList();
            if (own.Count == 0) return;            // nothing saved: the engine makes the town afresh anyway
            Looked++;
            var templates = own.Select(p => p.TemplateId).ToHashSet(StringComparer.Ordinal);
            var town = site.Town;
            int fi = town.Faction is { } fid ? data.FactionIndex(fid) : -1;
            var faction = fi >= 0 && fi < data.Factions.Count ? data.Factions[fi] : null;
            string? why = null;
            // (2) one of ours that lives as a bar squad now (an envoy, a recruit, a head): a resident until 2.1.1, in one of the town's buildings
            var bar = PopulationSystem.BarEntries(town, faction).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
            var residents = ResidentHomes.Entries(town, faction).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
            string? lodger = templates.FirstOrDefault(t => t.EndsWith(Ours, StringComparison.Ordinal) && bar.Contains(t) && !residents.Contains(t));
            if (lodger is not null) why = $"{Name(data, lodger)} lived in a building of the town";
            // (1) a squad the town's record houses that regenerates and that the save has not: sent away by 2.1.1, or never housed under it
            if (why is null)
            {
                int player = world.Player.Faction >= 0 ? world.Player.Faction : data.PlayerFaction;
                string? playerId = player >= 0 && player < data.Factions.Count ? data.Factions[player].Id : null;
                var owned = player >= 0 ? world.Fixtures.PlayerOwnedIn(data, site.Index, player) : null;
                foreach (var (_, t) in ResidentHomes.Assign(data.Db, town, faction, site.Buildings, playerId, owned))
                {
                    if (templates.Contains(t.Id) || data.Db.Find(t.Id)?.GetBool("regenerates") != true) continue;
                    why = $"{Name(data, t.Id)} was missing";
                    break;
                }
            }
            if (why is null) return;
            foreach (var p in own) Despawn!.Invoke(__instance, [world, p, false, true, PlatoonGone.Despawned, -1]);
            RepopulateField!.SetValue(state, true);
            SwitchedAwayField!.SetValue(state, true);
            Remade++;
            KuoLivingWorldMod.Context?.Log($"town made afresh: {site.Town.Name}: {why} (a save made before 2.1.2); {own.Count} saved squads out");
        }
        catch (Exception e)
        {
            KuoLivingWorldMod.Context?.LogError($"town repair: {site.Town.Name}: {e.GetType().Name} {e.Message}");
        }
    }

    static string Name(PopulationData data, string id) => data.Db.Find(id)?.Name is { Length: > 0 } n ? n : id;
}
