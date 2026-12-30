using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Dialogue;
using Meitou.Simulation.Population;

namespace KuoLivingWorld;

/// <summary>
/// (3.25.0, a player report of 2026-12-29: "Every fogman shows a dialogue box but will only yield 'has nothing to say' ... I would suggest making recruitment
/// of fogmen tied to a consumable resource rather than being a random % chance") UWE's fogmen answer the player only when a roll of 0.25 to 2 in a
/// hundred succeeds, and the engine keeps that roll for the fogman's whole life: nearly every one is silent for good. The overhaul adds two openings of its
/// own to that conversation (source/modules/creatures: fog.*): a fogman who will listen names a price in meat and joins for it, and one who will not
/// says why. Who listens is as in UWE: the talker wears Ornamental Bones, is a fogman too, or the Fogmen count them an ally. The price grows with the
/// fogman (<see cref="Price"/>). The meat is raw or foul raw meat the talker carries, backpack included. No state of our own.
/// </summary>
static class Fogmen
{
    internal const string Faction = "18893-rebirth.mod", Bones = "5030387-Universal Wasteland Expansion.mod";
    internal const string Worker = "42027-rebirth.mod", Soldier = "42031-rebirth.mod", Prince = "18915-small_changes_otto.mod", Praetorian = "1535116-Hiver_Expansion.mod";
    /// <summary>The meat they take, the worst first.</summary>
    internal static readonly string[] Meat = ["50567-rebirth.mod", "42243-rebirth.mod"];
    /// <summary>The prices the conversation has a line for.</summary>
    internal static readonly int[] Prices = [2, 4, 8, 15];

    /// <summary>The codes of our records. Listens: value 1, the fogman offers; 0, he does not. Asks: his price is this value. Paid: the talker carries that much.</summary>
    internal const int Listens = 8430, Asks = 8431, Carries = 8432, Take = 8433;

    internal static void Register(ModContext c)
    {
        c.AddDialogueCondition(Listens, x => x.Matches(Offers(x.World, x.Speaker, x.Subject)));
        c.AddDialogueCondition(Asks, x => Cold(x.World, x.Speaker) is { } him && Price(him) == x.Condition.Value);
        // the player's own line: the fogman is still "me", the talker the other
        c.AddDialogueCondition(Carries, x => Cold(x.World, x.Subject) is { } you && Carried(you) >= x.Condition.Value);
        c.AddDialogueEffect(Take, a => TakeMeat(a.World, a.Speaker, a.Target, a.Effect.Value));
    }

    static CharacterCold? Cold(World w, CharacterId id) => w.Characters.TryResolveNext(id, out int slot) ? w.Characters.Cold(slot) : null;

    static bool Fogman(CharacterCold c) => c.Race?.StringId is Worker or Soldier or Prince or Praetorian;

    /// <summary>What he asks: by his people, and one step more for a seasoned fighter (UWE's heavies) of the workers and soldiers.</summary>
    internal static int Price(CharacterCold him)
    {
        int step = him.Race?.StringId switch { Worker => 0, Soldier => 1, Prince => 2, _ => 3 };
        if (step < 2 && Fight(him) >= 25) step++;
        return Prices[step];
    }

    static float Fight(CharacterCold c) => c.Stats is { } s
        ? (Math.Max(s.Stored(StatsEnumerated.MeleeAttack), s.Stored(StatsEnumerated.MartialArts)) + Math.Max(s.Stored(StatsEnumerated.MeleeDefence), s.Stored(StatsEnumerated.Dodge))
           + Math.Max(s.Stored(StatsEnumerated.Strength), s.Stored(StatsEnumerated.Dexterity))) / 3 : 0;

    static bool Offers(World w, CharacterId speaker, CharacterId subject)
    {
        if (!Options.Snapshot.FogmenMeat || Cold(w, speaker) is not { IsPlayer: false } him || Cold(w, subject) is not { } you) return false;
        if (!Fogman(him) || w.Uniques.IsBoss(speaker)) return false;            // the Fog King and the other named ones are no one's recruits
        if (TownHands.Data?.Relations is not { } r || him.Faction != r.IndexOf(Faction)) return false;
        return Fogman(you) || you.Inventory?.Items.Any(i => i.Record == Bones) == true || r.Get(him.Faction, you.Faction) >= 50;
    }

    internal static int Carried(CharacterCold c) => c.Inventory?.Searched(false).Where(i => Meat.Contains(i.Record)).Sum(i => i.Quantity) ?? 0;

    static void TakeMeat(World w, CharacterId speaker, CharacterId target, int n)
    {
        if (Cold(w, target)?.Inventory is not { } bag) return;
        foreach (string kind in Meat)
            while (n > 0 && bag.Searched(false).FirstOrDefault(i => i.Record == kind) is { } item && bag.RemoveOne(item)) n--;
    }
}
