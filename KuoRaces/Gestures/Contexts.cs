using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Ai;

namespace KuoRaces.Gestures;

/// <summary>Where a gesture plays (plan kuo-races-R2-plan.md §2), in the order <see cref="Contexts.Classify"/> tests them. Keep in step with
/// toolchain/kuo/gestures.py CONTEXTS (the design's keys, <see cref="Contexts.Key"/>).</summary>
public enum Context { Shop, Guard, Post, Labour, Slave, Bar, BarSeated, Street, Drill, Event, Ordered }

/// <summary>R6: the moments of the world gestures answer (plan kuo-races-R6-plan.md §1). Keep in step with toolchain/kuo/gestures.py EVENTS.</summary>
public enum EventKind { FightWon, TownTaken, March, Recruit }

/// <summary>One character as the serial step saw it (the tick just stepped): everything the context tests read, nothing else. OnSeat: its
/// first animation layer is a seat pose of the design (rules.seat_poses, "sitting chair"): on a chair, not on the floor.</summary>
public readonly record struct CharacterView(
    int Slot, int Generation, bool Player, bool AiHolds, bool InCombat, bool Blocked, bool Imprisoned, bool Carrying, bool RaceEligible,
    float Speed, byte Task, int Row, FundamentalType Class, bool OnSeat, float X, float Z, int Faction = -1, int Squad = -1, bool Indoors = false);

/// <summary>The context tests: pure functions of a <see cref="CharacterView"/>.</summary>
public static class Contexts
{
    /// <summary>The act-outs (CharacterTask) the tests read: standing idle, resting (seated or lying).</summary>
    public const byte Idle = 0, Rest = 6;

    /// <summary>Mod rows start here (SimulationExtensions.FirstModCode): another mod's task or goal is never interrupted.</summary>
    public const int FirstModRow = 1000;

    /// <summary>The contexts a character is classified into (the design's [[context]] keys); Drill, Event and Ordered are plays of R6.</summary>
    public static readonly IReadOnlyList<Context> Order = [.. Enum.GetValues<Context>().Where(c => c < Context.Drill)];

    public static string EventKey(EventKind k) => k switch
    {
        EventKind.FightWon => "fight_won",
        EventKind.TownTaken => "town_taken",
        EventKind.March => "march",
        _ => "recruit",
    };

    public static EventKind? EventFromKey(string? key) =>
        Enum.GetValues<EventKind>().Cast<EventKind?>().FirstOrDefault(k => EventKey(k!.Value) == key);

    public static string Key(Context c) => c switch
    {
        Context.BarSeated => "bar_seated",
        _ => c.ToString().ToLowerInvariant(),
    };

    public static Context? FromKey(string key) => Order.Cast<Context?>().FirstOrDefault(c => Key(c!.Value) == key);

    static HashSet<int> Rows(params TaskType[] rows) => [.. rows.Select(r => (int)r)];

    public static readonly HashSet<int> ShopRows = Rows(TaskType.StandAtShopkeeperNode);

    public static readonly HashSet<int> GuardRows = Rows(TaskType.StandAtGuardNodeHomebuilding, TaskType.StandAtBuildingGuardNode,
        TaskType.StandAtDefensiveNode, TaskType.StandAtBuildingDefensiveNode, TaskType.StandAtGuardNodeHometownOutside, TaskType.ManTheGate);

    public static readonly HashSet<int> LabourRows = Rows(TaskType.AutoLabouringMines, TaskType.AutoLabouringMinesPretend,
        TaskType.OperateMachinery, TaskType.OperateAutomaticMachinery, TaskType.JobKeepEverythingRunning, TaskType.FillMachine,
        TaskType.CollectOutputResource, TaskType.DeliverResources, TaskType.WorkTheSlaves);

    public static readonly HashSet<int> BarRows = Rows(TaskType.RelaxInTownPackage, TaskType.GoToTheBarAndDrink);

    /// <summary>Rows a gesture never interrupts even while the character stands still: talking, announcing, arrests and captures,
    /// medics, beds, getting up.</summary>
    public static readonly HashSet<int> BusyRows = Rows(TaskType.PlayerTalkTo, TaskType.TalktoNearestPlayerCharacter,
        TaskType.FollowWhileTalking, TaskType.MakeAnnouncement, TaskType.MakeAnnouncementFast, TaskType.SeekAndTalkAndSendSignal,
        TaskType.SendDialogueSignal, TaskType.SendDialogueSignalRepeat, TaskType.SendDialogueSignalWithoutMoving, TaskType.ArrestTarget,
        TaskType.ChainTarget, TaskType.CaptureNewSlaves, TaskType.ProcessAndStripNewSlave, TaskType.StripTargetsWeapons,
        TaskType.JobMedic, TaskType.FirstAidOrder, TaskType.UseBed, TaskType.GetOutOfBed, TaskType.SleepOnFloor, TaskType.GetUp,
        TaskType.ForceGetUp, TaskType.Crouch, TaskType.StandUp, TaskType.LiftPerson, TaskType.PutDownObject);

    /// <summary>Whether a gesture may play on the character at all (§2 "Who may gesture"), whatever the context.</summary>
    public static bool MayGesture(in CharacterView v, float movingSpeed) =>
        !v.Player && v.AiHolds && !v.InCombat && !v.Blocked && !v.Imprisoned && !v.Carrying && v.RaceEligible && v.Speed <= movingSpeed
        && v.Row < FirstModRow && !BusyRows.Contains(v.Row);

    /// <summary>The first reason a character may not gesture, or null (test status lines only).</summary>
    public static string? WhyNot(in CharacterView v, float movingSpeed) =>
        v.Player ? "player" : !v.AiHolds ? "not held by the AI" : v.InCombat ? "in combat" : v.Blocked ? "game move" : v.Imprisoned ? "prisoner"
        : v.Carrying ? "carrying" : !v.RaceEligible ? "body" : v.Speed > movingSpeed ? "moving" : v.Row >= FirstModRow ? "mod row"
        : BusyRows.Contains(v.Row) ? "busy row" : v.Task == Rest && !v.OnSeat ? "not on a seat" : v.Task is not (Idle or Rest) ? $"task {v.Task}" : null;

    /// <summary>R6: whether one of the player's characters may play a gesture he was told to (or a recruit's bow): standing still, not
    /// fighting, not under a move of the game's own, free, not carrying, a body that can play the clips, not talking.</summary>
    public static bool MayOrder(in CharacterView v, float movingSpeed) =>
        v.Player && !v.InCombat && !v.Blocked && !v.Imprisoned && !v.Carrying && v.RaceEligible && v.Speed <= movingSpeed
        && v.Row < FirstModRow && !BusyRows.Contains(v.Row);

    /// <summary>R6: whether an ordered play may go on (as <see cref="StillOk"/> for the player's characters).</summary>
    public static bool StillOkOrdered(in CharacterView v, byte task, int row, float movingSpeed) =>
        MayOrder(v, movingSpeed) && v.Task == task && v.Row == row;

    /// <summary>R6: whether a soldier may drill: an idle soldier (class Military, or Law Enforcement: the game's town guards) standing at a
    /// post or in the street, in a squad, outdoors (a drill in a guardhouse or a bar looks wrong; found live).</summary>
    public static bool MayDrill(in CharacterView v, Context? ctx) =>
        ctx is Context.Guard or Context.Post or Context.Street && v.Class is FundamentalType.Military or FundamentalType.LawEnforcement && v.Squad >= 0
        && !v.Indoors
        && v.Row != (int)TaskType.ManTheGate;

    /// <summary>The context of a character that may start a gesture now, or null.</summary>
    public static Context? Classify(in CharacterView v, float movingSpeed)
    {
        if (!MayGesture(v, movingSpeed)) return null;
        if (v.Task == Rest) return BarRows.Contains(v.Row) && v.OnSeat ? Context.BarSeated : null;
        if (v.Task != Idle) return null;
        if (ShopRows.Contains(v.Row)) return Context.Shop;
        if (GuardRows.Contains(v.Row))
            return v.Class is FundamentalType.Military or FundamentalType.LawEnforcement ? Context.Guard : Context.Post;
        if (LabourRows.Contains(v.Row)) return Context.Labour;
        if (v.Class == FundamentalType.Slave) return Context.Slave;
        if (BarRows.Contains(v.Row)) return Context.Bar;
        return Context.Street;
    }

    /// <summary>Whether a playing gesture may go on: the character may still gesture and is on the act-out and row it started on (a clip
    /// replaces the seat pose, so the pose is not tested again).</summary>
    public static bool StillOk(in CharacterView v, byte task, int row, float movingSpeed) =>
        MayGesture(v, movingSpeed) && v.Task == task && v.Row == row;

    /// <summary>Whether the game hour lies in [from, to) (wrapping over midnight when to &lt; from).</summary>
    public static bool InHours(int hour, int[]? hours) =>
        hours is not { Length: 2 } || (hours[0] < hours[1] ? hour >= hours[0] && hour < hours[1] : hour >= hours[0] || hour < hours[1]);
}
