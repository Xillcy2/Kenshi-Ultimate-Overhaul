using HarmonyLib;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Dialogue;
using Meitou.Simulation.Dialogue;
using Meitou.Simulation.Factions;

namespace KuoLivingWorld;

/// <summary>
/// (3.15.0, a player report: "The Kral's Chosen fights the Tech Hunters in the Stenn Desert, then anyone in the Drifters faction is also instantly an
/// enemy of the Tech Hunters. Which then gets you into a fight with the local faction as soon as you recruit a Drifter.") The Drifters are no people of
/// their own: hundreds of wanderers, the Lookalikes and their escorts (Kral's Chosen, Skeletons and others) are in that one faction. The game moves
/// the standing of two factions with every blow, so one escort's fight turned a whole people on every Drifter in the world. With the setting on, no
/// deed, word or war between the Drifters and another people that no player leads moves their standing, and a Drifter's words start no fight with a
/// people the Drifters are not at odds with. The player's (and a clan's) standing with them moves as ever.
/// </summary>
static class DrifterPeace
{
    internal const string Drifters = "51707-rebirth.mod";

    internal static string Install(Harmony harmony)
    {
        var id = typeof(CharacterId);
        var deed = AccessTools.Method(typeof(PlayerRelations), "Event",
            [typeof(World), typeof(FactionRelations), typeof(int), typeof(int), typeof(RelationEventKind), typeof(float), id, id]);
        var add = AccessTools.Method(typeof(PlayerRelations), "Add",
            [typeof(World), typeof(FactionRelations), typeof(int), typeof(int), typeof(float), typeof(RelationCause), typeof(string)]);
        var war = AccessTools.Method(typeof(PlayerRelations), "DeclareWar", [typeof(World), typeof(FactionRelations), typeof(int), typeof(int), id]);
        var words = AccessTools.Method(typeof(DialogueSystem), "HostileEffect");
        if (deed is null || add is null || war is null || words is null) return "off (not in this Meitou: PlayerRelations or DialogueSystem.HostileEffect)";
        harmony.Patch(deed, prefix: new HarmonyMethod(typeof(DrifterPeace), nameof(Deed)));
        harmony.Patch(add, prefix: new HarmonyMethod(typeof(DrifterPeace), nameof(Added)));
        harmony.Patch(war, prefix: new HarmonyMethod(typeof(DrifterPeace), nameof(Deed)));
        harmony.Patch(words, prefix: new HarmonyMethod(typeof(DrifterPeace), nameof(Words)));
        return "on";
    }

    /// <summary>One side is the Drifters and neither is a human's.</summary>
    static bool Theirs(FactionRelations r, int a, int b) =>
        Options.Snapshot.DriftersNeutral && r.IndexOf(Drifters) is >= 0 and var d && (a == d || b == d) && a != b && !r.IsHuman(a) && !r.IsHuman(b);

    static bool Deed(FactionRelations relations, int a, int b) => !Theirs(relations, a, b);

    static bool Added(FactionRelations relations, int a, int b, RelationCause cause) => cause.Type == RelationCauseType.Debug || !Theirs(relations, a, b);

    static bool Words(DialogueEffect effect, CharacterCold? mc, CharacterCold? tc)
    {
        if (effect.Action is not (DialogueActions.AttackChaseForever or DialogueActions.AttackStayNearHome or DialogueActions.AttackIfNoCoexist)) return true;
        if (mc is null || tc is null || TownHands.Data?.Relations is not { } r) return true;
        return !(Theirs(r, mc.Faction, tc.Faction) && mc.Faction == r.IndexOf(Drifters) && !r.IsHostile(mc.Faction, tc.Faction) && !r.IsHostile(tc.Faction, mc.Faction));
    }

    /// <summary>At a world's start: a standing between the Drifters and another people that fell below the one the game starts with is put back.</summary>
    internal static int Mend(FactionRelations now, IReadOnlyList<FactionData> factions)
    {
        if (!Options.Snapshot.DriftersNeutral || now.IndexOf(Drifters) is not (>= 0 and var d)) return 0;
        var start = FactionRelations.Build(factions);
        var mended = new List<string>();
        for (int f = 0; f < factions.Count; f++)
        {
            if (!Theirs(now, d, f)) continue;
            bool any = false;
            foreach (var (a, b) in new[] { (d, f), (f, d) })
                if (now.Get(a, b) < start.Get(a, b)) { now.Set(a, b, start.Get(a, b)); any = true; }
            if (now.AtWar(d, f) && !start.AtWar(d, f)) { now.SetWar(d, f, false); any = true; }
            if (any) mended.Add(factions[f].Name);
        }
        if (mended.Count > 0) KuoLivingWorldMod.Context?.Log($"Drifters' standing put right with {mended.Count} peoples: {string.Join(", ", mended.Take(12))}");
        return mended.Count;
    }
}
