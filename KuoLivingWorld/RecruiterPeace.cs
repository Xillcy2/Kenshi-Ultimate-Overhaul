using Meitou.Simulation.Combat;

namespace KuoLivingWorld;

/// <summary>
/// (3.3.0, Discord 2026-11-30: "The Tech Hunters seem to get into untypical fights in Squin and The Hub") Nobody fights an Army Recruiter and a
/// recruiter fights nobody. The recruiters are Tech Hunters who walk their rounds between two towns (Mara Reed: The Hub and Squin) and cannot be
/// hurt. Until 3.2.0 only the START of a fight with one was refused; a fighter already in a fight could turn to her as its next target and
/// follow her, striking, into town (measured on 3.2.0: spiders fighting bandits beside Mara Reed turned on her, 580 ticks in a minute).
/// The engine asks these filters at every start and every choice of a target, and before every blow or bolt lands (docs/modding.md
/// "Engagements", "Hits before they land"), so a stray blow raises no alarm, crime or relation change either. No state.
/// </summary>
sealed class RecruiterPeace : ITickSystem, ICombatEngageFilter, ICombatHitFilter, IOffscreenFightRule
{
    /// <summary>The loaded recruiters (<see cref="Recruiters.VisibleHandles"/>: an array replaced, never changed, so any thread may read it).</summary>
    static bool Is(CharacterId id)
    {
        foreach (var recruiter in Recruiters.VisibleHandles)
            if (recruiter == id) return true;
        return false;
    }

    public bool Allows(World world, in EngageAsk ask) => !Is(ask.Attacker) && !Is(ask.Target);

    public void HitLanding(World world, ref PendingHit hit)
    {
        if (Is(hit.Victim)) hit.Cancelled = true;
    }

    /// <summary>Nor off screen: Meitou settles meetings of hostile squads far from the player by strength, and the loser is deleted, its unique
    /// characters marked dead. A recruiter walks alone, so she lost nearly every one, and a dead unique is never made again.</summary>
    public OffscreenFightVerdict Judge(World world, Platoon first, Platoon second) =>
        PoliticsSystem.Current is { } politics && (politics.RecruiterTemplate(first.TemplateId) || politics.RecruiterTemplate(second.TemplateId))
            ? OffscreenFightVerdict.Skip : OffscreenFightVerdict.Fight;

    public void Hash(ref StateHasher hasher) { }
}
