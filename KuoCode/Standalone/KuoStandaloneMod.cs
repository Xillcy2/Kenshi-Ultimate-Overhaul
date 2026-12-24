using Meitou.Modding;
using KuoCode;

namespace KuoStandalone;

/// <summary>Vanilla KUO's entry point and its edition-specific My Faction data.</summary>
public sealed class KuoStandaloneMod : IMod, IModDataPhase
{
    bool playerFactionData;

    public void EditData(ModDataContext c)
    {
        try
        {
            var data = Meitou.Data.Fcs.FcsReader.ReadFile(Path.Combine(c.Folder, "kuo-standalone-player-faction.fcs"));
            c.Data.Apply(data, "KuoStandaloneMyFaction.mod");
            playerFactionData = c.Data.Find(KuoMyFaction.Ids.Faction) is not null;
            c.Log($"My Faction: loaded {data.Records.Count} Standalone faction and conquest records.");
            if (playerFactionData) KuoMyFaction.MyFactionMod.EditGearData(c);   // KUO Standalone 1.3.5: the gear templates
        }
        catch (Exception e)
        {
            c.LogError($"My Faction data unavailable: {e.Message}");
        }
    }

    public void Initialize(ModContext c)
    {
        var started = new List<string>();
        PartStarter.Run(c, "KuoLookalikes", () => new KuoLookalikes.KuoLookalikesMod(), started);
        KuoLivingWorld.KuoLivingWorldMod.KenshiRacesOn = false;
        KuoLivingWorld.KuoLivingWorldMod.EditionHasPlayerFaction = playerFactionData;
        PartStarter.Run(c, "KuoLivingWorld", () => new KuoLivingWorld.KuoLivingWorldMod(), started);
        if (playerFactionData && started.Contains("KuoLivingWorld"))
            PartStarter.Run(c, "My Faction", () => new KuoMyFaction.MyFactionMod(), started);
        c.Log($"KUO Standalone code: {(started.Count > 0 ? string.Join(", ", started) : "no part")} started");
    }
}
