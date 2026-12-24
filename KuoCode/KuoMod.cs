using Meitou.Modding;

namespace KuoCode;

/// <summary>
/// The one MeitouClient code mod of Kenshi Ultimate Overhaul. Starts its parts in turn (KuoLookalikes: the Lookalikes' death rule A,
/// Phase 6b; KuoLivingWorld: the code layer C1 + C4, Phase 9). A part that throws is logged and left out; the others still start. Newest Meitou
/// only (built and tested on 0.23.2): the parts are referenced directly and shipped beside this DLL.
/// KUO 3.1.0: KUO runs without Kenshi Races and never looks for it (players asked for the races as an add-on). It has no data phase: the race
/// layer (KuoRaces' race patch, plan MeitouClient Notes/kenshi-races/kuo-races-integration-plan.md) and the gestures are started only by the
/// KUO Kenshi Races add-on, a separate mod that needs KUO and Kenshi Races above it and calls KuoRaces through KUO's exported assemblies. Its
/// data phase runs before this Initialize (engine: every mod's data phase before any Initialize), so <c>RaceLayer.Last</c> says here whether
/// the add-on brought the races this session; without the add-on it is null and the peoples stay out, whatever else is installed.
/// </summary>
public sealed class KuoMod : IMod, IModDataPhase
{
    bool playerFactionData;

    public void EditData(ModDataContext c)
    {
        const string id = "9001001-KuoMyFaction.mod";
        if (c.Data.Find(id) is not null)
        {
            c.Log("My Faction: standalone data is loaded; the integrated module stays off.");
            return;
        }

        try
        {
            string path = Path.Combine(c.Folder, "kuo-player-faction.fcs");
            var data = Meitou.Data.Fcs.FcsReader.ReadFile(path);
            c.Data.Apply(data, "KuoMyFaction.mod");
            playerFactionData = c.Data.Find(id) is not null;
            c.Log($"My Faction: loaded {data.Records.Count} faction and conquest records.");
            if (playerFactionData) KuoMyFaction.MyFactionMod.EditGearData(c);   // KUO 3.13.5: the gear templates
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
        var races = KuoRaces.RaceLayer.Last;
        KuoLivingWorld.KuoLivingWorldMod.KenshiRacesOn = races?.On == true;   // R4: the peoples only with the race layer
        PartStarter.Run(c, "KuoLivingWorld", () => new KuoLivingWorld.KuoLivingWorldMod(), started);
        if (playerFactionData && started.Contains("KuoLivingWorld"))
            PartStarter.Run(c, "My Faction", () => new KuoMyFaction.MyFactionMod(), started);
        string raceNote = races is null ? "races off (the KUO Kenshi Races add-on is not loaded)"
            : races.On ? "races on (the KUO Kenshi Races add-on)" : "races off (the KUO Kenshi Races add-on could not apply them, see its line)";
        c.Log($"Kenshi Ultimate Overhaul code: {(started.Count > 0 ? string.Join(", ", started) : "no part")} started; {raceNote}");
    }
}
