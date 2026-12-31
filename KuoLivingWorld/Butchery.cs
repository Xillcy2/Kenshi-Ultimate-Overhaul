using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Population;
using Meitou.Simulation.Production;

namespace KuoLivingWorld;

/// <summary>
/// (3.26.0, a player's suggestion of 2026-12-29: "some kind of Corpse Disposal machine that turns corpses into a 'Bone' crafting material ... hopefully less
/// jank") The Butcher's Block (source/modules/butchery) is a corpse furnace to the game: its own job of corpse disposal finds a body, carries it over and
/// feeds it. This adds what comes out: when someone of the player's feeds a person to a block, they get bones and foul raw meat, into the backpack or
/// pockets, and what does not fit lies at the block. Animals have their own loot and Skeletons have no flesh: nothing for them. No state of our own.
/// </summary>
static class Butchery
{
    internal const string Block = "477904365-Kenshi Ultimate Overhaul.mod", Bones = "320510140-Kenshi Ultimate Overhaul.mod", Meat = "50567-rebirth.mod";
    /// <summary>What a whole body gives at 100 %: about one piece of bone armour, or a fogman worker's price.</summary>
    internal const int BonesOfBody = 2, MeatOfBody = 4;

    static GameDatabase? s_db;

    internal static string Install(Harmony harmony, GameDatabase db)
    {
        if (db.Find(Block) is null || db.Find(Bones) is null) return "off (no Butcher's Block in the data)";
        var feed = AccessTools.Method(typeof(ProductionSystem), "Incinerate", [typeof(World), typeof(int), typeof(CorpseMachine)]);
        if (feed is null) return "off (not in this Meitou: ProductionSystem.Incinerate)";
        s_db = db;
        harmony.Patch(feed, prefix: new HarmonyMethod(typeof(Butchery), nameof(Before)), postfix: new HarmonyMethod(typeof(Butchery), nameof(After)));
        return "on";
    }

    /// <summary>How much of each at a percentage, at least one of what is not switched off.</summary>
    internal static int Share(int whole, int percent) => percent <= 0 ? 0 : Math.Max(1, (int)MathF.Round(whole * percent / 100f));

    static void Before(World world, int i, CorpseMachine machine, out CharacterId __state)
    {
        __state = CharacterId.None;
        if (machine.RecordId != Block || Options.Snapshot.BodyYield <= 0) return;
        var body = world.Characters.Cold(i).Carrying;
        if (body.IsNone || !world.Characters.TryResolveNext(body, out int slot)) return;
        var dead = world.Characters.Cold(slot);
        if (dead.Race is not { IsRobot: false } || s_db!.Find(dead.RecordId) is not { Type: FcsRecordType.Character }) return;
        __state = body;
    }

    static void After(World world, int i, CorpseMachine machine, CharacterId __state)
    {
        if (__state.IsNone || !world.Characters.Cold(i).Carrying.IsNone) return;     // it was not fed after all (the table itself forgets a body only at the tick's end)
        int percent = Options.Snapshot.BodyYield;
        Give(world, i, machine, Bones, Share(BonesOfBody, percent));
        Give(world, i, machine, Meat, Share(MeatOfBody, percent));
    }

    static void Give(World world, int slot, CorpseMachine machine, string record, int n)
    {
        var bag = world.Characters.Cold(slot).Inventory;
        for (; n > 0; n--)
        {
            if ((TownHands.Data?.Items ?? world.Fixtures.Items)?.Create(record, 1) is not { } item) return;
            if (bag?.Backpack?.Contents is { } pack && pack.AddTo("backpack_content", item) || bag?.Add(item) == true) continue;
            world.GroundItems.Drop(item, world.Characters.Next[slot].Position, 0);
        }
    }
}
