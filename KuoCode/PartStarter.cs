using Meitou.Modding;

namespace KuoCode;

/// <summary>
/// Starts one code part of the overhaul (KuoLookalikes, KuoLivingWorld, My Faction) for an entry mod: a part that throws is logged and left out,
/// and the others still start. Both editions' entry mods use it (KuoCode.KuoMod, and KuoStandalone.KuoStandaloneMod, which compiles this file
/// into its own assembly), so a part fails the same way in both.
/// </summary>
internal static class PartStarter
{
    internal static void Run(ModContext c, string name, Func<IMod> make, List<string> started)
    {
        try
        {
            make().Initialize(c);
            started.Add(name);
        }
        catch (Exception e)
        {
            c.LogError($"{name} failed to start ({e.GetType().Name}: {e.GetBaseException().Message}): that part is off");
        }
    }
}
