using System.Collections.Concurrent;
using System.Reflection;
using HarmonyLib;
using Meitou.Data;
using Meitou.Data.World;

namespace KuoLivingWorld;

/// <summary>
/// (3.18.0, a player: "There are still Holy Nation banners on a few of the mines I acquired") The banners on a town's walls and buildings are pieces of
/// their exterior layouts, and the engine chooses whose banner each is once, from the faction that owned the town in the data files
/// (<c>BuildingSwapPass</c>): a town that changes hands keeps the first owner's. Here, only while the renderer lays a building out, each faction banner
/// becomes the one of the town's holder now, from that faction's own list (FACTION <c>buildings replacements</c>, as the engine's); a holder with no
/// banner, and a town in ruins, show none. The simulation and the navmesh read the same layouts and see no change: their calls are not marked. Only
/// towns whose holder is not the one of the data files are touched, and a zone is drawn again only when a banner in it changes.
/// </summary>
static class Banners
{
    const string Objects = "Meitou.Game.Rendering.Objects.WorldObjects", Zone = "Meitou.Game.Rendering.Objects.ZoneObjects",
        Streamer = "Meitou.Game.Rendering.Objects.ObjectStreamer";

    /// <summary>Whose banners a building shows: the owner the engine chose them for, and the holder now ("" = none: ruins).</summary>
    internal sealed record Change(string? From, string To);

    /// <summary>The buildings of the towns that changed hands (by placement key); swapped in whole by the tick, read by the zone workers.</summary>
    internal static volatile IReadOnlyDictionary<string, Change> Map = new Dictionary<string, Change>();

    /// <summary>The faction banners of the data files, and each faction's own with their weights.</summary>
    internal sealed record Known(GameDatabase Db, HashSet<string> All, Dictionary<string, (string Id, int Weight)[]> Own);
    static volatile Known? s_banners;
    static readonly GameRecord Nothing = GameRecord.Synthetic("kuo-no-banner", Meitou.Data.Fcs.FcsRecordType.Building, "no banner");
    static readonly ConcurrentDictionary<string, ZoneCoordinate> Laid = new(StringComparer.Ordinal);      // buildings drawn with a faction banner
    static readonly ConcurrentQueue<ZoneCoordinate> Redraw = new();
    static PropertyInfo? s_levels;
    static MethodInfo? s_reload;
    static bool s_on;
    static int s_warned;
    [ThreadStatic] static BuildingPlacement? t_laying;
    [ThreadStatic] static Change? t_entry, t_change;       // the building's entry in the map, and what it means for its banners

    // ---------------------------------------------------------------- hooks

    internal static string Install(Harmony harmony, GameDatabase db)
    {
        s_on = false;
        var objects = AccessTools.TypeByName(Objects);
        var zone = AccessTools.TypeByName(Zone);
        var streamer = AccessTools.TypeByName(Streamer);
        if (objects is null || zone is null || streamer is null) return "off (no WorldObjects in this game)";
        var lay = AccessTools.Method(objects, "LayLayouts");
        if (lay is null || lay.GetParameters().FirstOrDefault(p => p.Name == "b")?.ParameterType != typeof(BuildingPlacement)) return "off (no WorldObjects.LayLayouts)";
        s_levels = AccessTools.Property(objects, "Levels");
        if (s_levels?.PropertyType != typeof(WorldLevelData)) return "off (no WorldObjects.Levels)";
        var items = AccessTools.Method(typeof(BuildingLayouts), "Items", [typeof(GameRecord), typeof(BuildingPlacement)]);
        if (items is null || items.ReturnType != typeof(IEnumerable<LayoutItem>)) return "off (no BuildingLayouts.Items)";
        var update = AccessTools.Method(streamer, "Update", [typeof(System.Numerics.Vector3), typeof(float), typeof(int), typeof(bool)]);
        s_reload = AccessTools.Method(streamer, "Reload", [typeof(IEnumerable<ZoneCoordinate>)]);
        if (update is null || s_reload is null) return "off (no ObjectStreamer.Update or Reload)";
        // the layouts' reader first: the renderer's method is compiled again with its own patch, after the reader is patched
        harmony.Patch(items, postfix: new HarmonyMethod(typeof(Banners), nameof(AfterItems)));
        harmony.Patch(update, postfix: new HarmonyMethod(typeof(Banners), nameof(AfterUpdate)));
        harmony.Patch(lay, prefix: new HarmonyMethod(typeof(Banners), nameof(BeforeLay)), finalizer: new HarmonyMethod(typeof(Banners), nameof(EndLay)));
        s_banners = Read(db);      // before the first tick: a loaded save draws its first zones before the holders are known
        s_on = true;
        return "on";
    }

    public static void BeforeLay(object __instance, BuildingPlacement b)
    {
        t_laying = b;
        t_entry = Map.TryGetValue(b.Key, out var entry) ? entry : null;
        t_change = entry is null || HasOwner(__instance, b, entry) ? null : entry;
    }

    public static void EndLay()
    {
        t_laying = null;
        t_entry = t_change = null;
    }

    /// <summary>A building with an owner of its own (a trader's shop in a nation's town) keeps its owner's banner.</summary>
    static bool HasOwner(object objects, BuildingPlacement b, Change change)
    {
        try
        {
            return ((WorldLevelData)s_levels!.GetValue(objects)!).FurnitureSwaps is { } swaps && swaps.Owners.TryGetValue(b.Key, out var owner)
                && owner != change.From;
        }
        catch (Exception e) { Warn(e); return true; }
    }

    public static void AfterItems(BuildingPlacement placement, ref IEnumerable<LayoutItem> __result)
    {
        if (t_laying is not { } b || !ReferenceEquals(b, placement) || s_banners is not { } banners) return;      // not the renderer: unchanged
        __result = Shown(__result, b, t_entry, t_change, banners);
    }

    static IEnumerable<LayoutItem> Shown(IEnumerable<LayoutItem> items, BuildingPlacement b, Change? entry, Change? change, Known banners)
    {
        bool any = false;
        foreach (var item in items)
        {
            if (!banners.All.Contains(item.Building.StringId)) { yield return item; continue; }
            any = true;
            // a hidden banner stays in the list: the game names each piece by its place in the layout
            yield return change is null ? item
                : item with { Building = Own(banners.Own, change.To, $"{b.Key}/{item.InstanceId}") is { } id && banners.Db.Find(id) is { } own ? own : Nothing };
        }
        if (!any) yield break;
        Laid[b.Key] = b.Zone;
        // the town may have changed hands while this zone was being laid out
        if ((Map.TryGetValue(b.Key, out var now) ? now : null) != entry) Redraw.Enqueue(b.Zone);
    }

    /// <summary>The holder's banner: the one its list gives, or a weighted pick fixed by the place (the Sturmijaz have six).</summary>
    static string? Own(Dictionary<string, (string Id, int Weight)[]> own, string holder, string place)
    {
        if (!own.TryGetValue(holder, out var list)) return null;
        if (list.Length == 1) return list[0].Id;
        ulong at = Rng.Mix(Rng.StableHash(place)) % (ulong)list.Sum(x => (long)x.Weight);
        foreach (var (id, weight) in list)
        {
            if (at < (ulong)weight) return id;
            at -= (ulong)weight;
        }
        return list[^1].Id;
    }

    public static void AfterUpdate(object __instance)
    {
        if (Redraw.IsEmpty) return;
        var zones = new HashSet<ZoneCoordinate>();
        while (Redraw.TryDequeue(out var z)) zones.Add(z);
        try { s_reload!.Invoke(__instance, [zones]); }
        catch (Exception e) { Warn(e); }
    }

    static void Warn(Exception e)
    {
        if (Interlocked.Exchange(ref s_warned, 1) == 0) KuoLivingWorldMod.Context?.LogError($"banners: {e.GetBaseException().Message}");
    }

    // ---------------------------------------------------------------- the data: which records are faction banners

    /// <summary>The faction banners are the BUILDINGs named a banner that some faction puts in place of others; a gambling den's are in no faction's
    /// list and stay as they are.</summary>
    internal static Known Read(GameDatabase db)
    {
        var all = new HashSet<string>(StringComparer.Ordinal);
        var own = new Dictionary<string, (string, int)[]>(StringComparer.Ordinal);
        foreach (var faction in db.OfType(Meitou.Data.Fcs.FcsRecordType.Faction))
            foreach (var link in faction.GetReferences("buildings replacements"))
            {
                if (db.Find(link.TargetStringId) is not { } swap) continue;
                var with = swap.GetReferences("replace with").Where(r => r.Values.Value0 > 0 && db.Find(r.TargetStringId) is { } b && IsBanner(b))
                    .Select(r => (r.TargetStringId, r.Values.Value0)).ToArray();
                if (with.Length == 0) continue;
                own.TryAdd(faction.StringId, with);
                foreach (var (id, _) in with) all.Add(id);
            }
        return new Known(db, all, own);
    }

    static bool IsBanner(GameRecord r) => r.Type == Meitou.Data.Fcs.FcsRecordType.Building && r.BaseName.Contains("banner", StringComparison.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- the tick: who holds what

    static object?[] s_seen = [];
    static bool s_shown;

    /// <summary>Every tick, on the simulation's thread (cheap: a town's version is compared by reference): publishes the holders when one changed.</summary>
    internal static void Step(PopulationData data, Facts facts, bool wanted)
    {
        if (!s_on) return;
        bool changed = wanted != s_shown || s_seen.Length != data.Sites.Count * 2;
        if (changed) s_seen = new object?[data.Sites.Count * 2];
        for (int i = 0; i < data.Sites.Count; i++)
        {
            object? version = data.Sites[i].Replacement;
            int f = version is null ? -1 : data.FactionOfSite(i);
            if (ReferenceEquals(s_seen[2 * i], version) && (s_seen[2 * i + 1] as int? ?? -1) == f) continue;
            (s_seen[2 * i], s_seen[2 * i + 1]) = (version, f < 0 ? null : f);
            changed = true;
        }
        if (!changed) return;
        s_shown = wanted;
        if (s_banners is not { } known || !ReferenceEquals(known.Db, data.Db)) s_banners = Read(data.Db);
        Publish(wanted ? Changes(data, facts) : new Dictionary<string, Change>());
    }

    internal static Dictionary<string, Change> Changes(PopulationData data, Facts facts)
    {
        var map = new Dictionary<string, Change>(StringComparer.Ordinal);
        foreach (var site in data.Sites)
        {
            if (site.Replacement is not { } now) continue;
            string? first = site.Record.Faction;
            string to = facts.TownsByRecord.TryGetValue(site.Record.Id, out var town) && facts.HoldingOf(town, now.Id).Condition == "ruined" ? ""
                : data.FactionOfSite(site.Index) is >= 0 and var f ? data.FactionRecord(f).Id : "";
            if (to == (first ?? "")) continue;
            foreach (var b in site.Buildings) map[b.Key] = new Change(first, to);
        }
        return map;
    }

    static void Publish(Dictionary<string, Change> next)
    {
        var before = Map;
        Map = next;
        foreach (var (key, zone) in Laid)
            if ((before.TryGetValue(key, out var a) ? a : null) != (next.TryGetValue(key, out var b) ? b : null)) Redraw.Enqueue(zone);
    }
}
