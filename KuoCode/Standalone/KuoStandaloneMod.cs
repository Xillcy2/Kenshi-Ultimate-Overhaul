using Meitou.Modding;
using KuoCode;

namespace KuoStandalone;

/// <summary>KUO Standalone's code mod: the Lookalikes and the code layer, with no race layer (KUO Kenshi Races needs the normal KUO) and no My Faction
/// (owner 2026-12-06). KuoRaces.dll ships because KuoLivingWorld calls its gesture events; nothing here starts the race layer or the gestures. It logs
/// its own name, never the normal KUO's.</summary>
public sealed class KuoStandaloneMod : IMod
{
    public void Initialize(ModContext c)
    {
        var started = new List<string>();
        PartStarter.Run(c, "KuoLookalikes", () => new KuoLookalikes.KuoLookalikesMod(), started);
        KuoLivingWorld.KuoLivingWorldMod.KenshiRacesOn = false;
        PartStarter.Run(c, "KuoLivingWorld", () => new KuoLivingWorld.KuoLivingWorldMod(), started);
        c.Log($"KUO Standalone code: {(started.Count > 0 ? string.Join(", ", started) : "no part")} started");
    }
}
