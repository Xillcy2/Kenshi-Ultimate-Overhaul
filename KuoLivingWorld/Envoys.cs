namespace KuoLivingWorld;

/// <summary>
/// (3.3.0, Discord 2026-11-30: "the Reawakened are hostile with just about every faction. The town turns into a bloodbath") Until 3.2.0 two
/// envoys lived under the flag of the power they speak for, in a town that power fights on sight: Custodian-Second Vael (the Reawakened) in
/// Black Scratch and Herald Ash-Kaito (the Third Empire) in Black Desert City. Their squads name their hosts now, as the other powers' envoys
/// at war with their hosts do, but a saved squad keeps the flag it was saved with: the engine moves such a squad, loaded, to the flag its
/// template names. Only these two squads, and only while they still fly the old one; a new game never needs it. No state.
/// </summary>
static class Envoys
{
    const int Every = 32;         // ticks between looks

    /// <summary>The envoy's squad, and the power whose flag it flew until 3.2.0.</summary>
    internal static readonly (string Squad, string Power)[] Known =
    [
        ("675216162-Kenshi Ultimate Overhaul.mod", "5039229-Universal Wasteland Expansion.mod"),
        ("11570150-Kenshi Ultimate Overhaul.mod", "5039631-Universal Wasteland Expansion.mod"),
    ];

    /// <summary>Serial (Inputs).</summary>
    internal static void Step(World world, PopulationData data)
    {
        if (world.Tick % Every != 0) return;
        foreach (var (id, power) in Known)
        {
            if (world.Squads.All.FirstOrDefault(s => s.TemplateId == id && !s.Dead) is not { } squad) continue;
            int old = data.Relations.IndexOf(power);
            if (old < 0 || squad.Faction != old || data.Db.Find(id) is not { } record) continue;
            int host = SquadTemplate.From(record).Faction is { } name ? data.Relations.IndexOf(name) : -1;
            if (host < 0 || host == old) continue;
            if (world.Systems.OfType<PopulationSystem>().FirstOrDefault()?.DefectSquad(world, squad.Id, host) == true)
                KuoLivingWorldMod.Context?.Log($"{record.Name}: now under the flag of {data.Factions[host].Name}, whose town they live in");
        }
    }
}
