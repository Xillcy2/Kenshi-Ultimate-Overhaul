using Meitou.Modding;

namespace KuoRaces;

/// <summary>
/// The race layer's data phase: reads kuo-races.json from the calling mod's folder and applies it (<see cref="PatchApplier"/>), one log line
/// either way: "race layer: on, ..." with Kenshi Races, "race layer: off, Kenshi Races is not loaded" without. A patch made for another Kenshi
/// Races (a record missing or of another type) or a broken patch is an error line: the race layer is off for the session and the rest of KUO
/// runs. Never throws (a throw here would leave the calling mod's code out for the session).
/// Since KUO 3.1.0 the caller is the KUO Kenshi Races add-on (its data phase, after KUO and Kenshi Races, its two dependencies), never KUO
/// itself: KUO alone runs no data phase and has no race layer, whatever else is installed (players asked for the races as an add-on).
/// </summary>
public static class RaceLayer
{
    public const string FileName = "kuo-races.json";

    /// <summary>This session's result (null before the data phase ran). Later milestones read it in Initialize: a part about the races runs
    /// only when <c>Last?.On</c> is true.</summary>
    public static PatchResult? Last { get; private set; }

    public static void EditData(ModDataContext c)
    {
        try
        {
            string path = Path.Combine(c.Folder, FileName);
            if (!File.Exists(path))
            {
                Last = new PatchResult(false, 0, PatchReason.BadFormat, $"{FileName} is not in the mod folder");
                c.LogError($"race layer: off ({Last.Detail})");
                return;
            }

            Last = PatchApplier.Apply(RacePatch.Read(File.ReadAllText(path)), new ModDataEdits(c));
            string line = $"race layer: {(Last.On ? "on" : "off")}, {Last.Detail}";
            if (Last.Problem) c.LogError(line);
            else c.Log(line);
        }
        catch (Exception e)
        {
            Last = new PatchResult(false, 0, PatchReason.Fault, $"{e.GetType().Name}: {e.Message}");
            try { c.LogError($"race layer: off ({Last.Detail})"); }
            catch
            {
                // nothing more to do: the data phase must not throw
            }
        }
    }
}
