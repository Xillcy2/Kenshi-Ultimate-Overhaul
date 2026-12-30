namespace KuoLivingWorldCheck;

static class Program
{
    static int Main(string[] args)
    {
        // (KUO 3.9.0, master 4c3411d) Meitou 0.27.0's mod loader refuses a mod assembly the process lists as trusted ("one of the game's own
        // assemblies"), and a check that loads KUO as a mod (longrun) lists KUO's own: toolchain/meitou-check/long-run.sh runs it with a deps file
        // without them, and they resolve here, from beside the check, for the check's own use (the mod then loads its own copies in its own context,
        // as before 0.27.0). They load into a context of their own: 0.27.0 also counts every assembly of the default context as the game's.
        var own = new System.Runtime.Loader.AssemblyLoadContext("kuo check");
        own.Resolving += (_, name) => System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyName(name);
        System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += (_, name) =>
            name.Name is "KuoLivingWorld" or "KuoLookalikes" or "KuoRaces" && Path.Combine(AppContext.BaseDirectory, name.Name + ".dll") is var path && File.Exists(path)
                ? own.LoadFromAssemblyPath(path) : null;
        string what = args.Length > 0 ? args[0] : "rules";
        return what switch
        {
            "rules" => Rules.Run() | WarRulesCheck.Run() | HandRules.Run() | InterceptRules.Run() | Hud.Run() | UiFrame.Run() | SettingsCheck.Run() | DataCheckRun.Run() | FateCheckRun.Run() | ImportRules.Run() | BalanceRules.Run() | ChronicleSites.Run() | RetakeCheck.Run() | FlipRules.Run() | AidRules.Run() | BeatenHook.Run() | FieldOrderRules.Run() | AllyRules.Run() | ComebackRules.Run(),
            "balance" => BalanceRules.Run(),
            "aid" => AidRules.Run(),
            "friends" => FriendRules.Run(),
            "allies" => AllyRules.Run(),
            "fieldorders" => FieldOrderRules.Run(),
            "beatenhook" => BeatenHook.Run(),
            "chronicle" => ChronicleSites.Run(),
            "flips" => FlipRules.Run(),
            "war" => WarRulesCheck.Run(),
            "retake" => RetakeCheck.Run(),
            "hand" => HandRules.Run(),
            "intercept" => InterceptRules.Run(),
            "hud" => Hud.Run(),
            "ui" => UiFrame.Run(),
            "settings" => SettingsCheck.Run(),
            "research" => ResearchRun.Run(args.Skip(1).ToArray()),
            "datacheck" => DataCheckRun.Run(),
            "fates" => FateCheckRun.Run(),
            "import" => ImportRules.Run(),
            "feedback" => FeedbackRun.Run(args.Skip(1).ToArray()),
            "career" => ImportRules.Show(args.Skip(1).ToArray()),
            "bounties" => BountyRun.Run(args.Skip(1).ToArray()),
            "beaten" => BeatenRun.Run(args.Skip(1).ToArray()),
            "engine" => Engine.Run(args.Skip(1).ToArray()),
            "determinism" => Determinism.Run(args.Skip(1).ToArray()),
            "longrun" => LongRun.Run(args.Skip(1).ToArray()),
            "recruiters" => RecruiterRun.Run(args.Skip(1).ToArray()),
            "jail" => JailRun.Run(args.Skip(1).ToArray()),
            "fray" => JailRun.Fray(args.Skip(1).ToArray()),
            "homes" => Homes.Run(args.Skip(1).ToArray()),
            "claims" => ClaimHomes.Run(args.Skip(1).ToArray()),
            "targets" => TargetsRun.Run(args.Skip(1).ToArray()),
            "handover" => HandOverRun.Run(args.Skip(1).ToArray()),
            "keepers" => KeepersRun.Run(args.Skip(1).ToArray()),
            "strangers" => StrangersRun.Run(args.Skip(1).ToArray()),
            "strangers-scan" => StrangersRun.Scan(args.Skip(1).ToArray()),
            "diplomats" => DiplomatRun.Run(args.Skip(1).ToArray()),
            "townload" => TownLoadRun.Run(args.Skip(1).ToArray()),
            "gear" => GearRun.Run(args.Skip(1).ToArray()),
            "drift" => DriftRun.Run(args.Skip(1).ToArray()),
            "places" => PlacesRun.Run(args.Skip(1).ToArray()),
            "house" => HouseRun.Run(args.Skip(1).ToArray()),
            "warbanners" => WarBannerRun.Run(args.Skip(1).ToArray()),
            "naked" => NakedRun.Run(args.Skip(1).ToArray()),
            "settle" => SettleRun.Run(args.Skip(1).ToArray()),
            "swamp" => JailRun.Swamp(args.Skip(1).ToArray()),
            "comeback" => ComebackRun.Run(args.Skip(1).ToArray()),
            "longgame" => LongGameRules.Run(),
            "comebackrules" => ComebackRules.Run(),
            "skeletons" => SkeletonRun.Run(args.Skip(1).ToArray()),
            "ease" => EaseRun.Run(args.Skip(1).ToArray()),
            "rescue" => JailRun.Rescue(args.Skip(1).ToArray()),
            "outlaws" => Outlaws.Run(args.Skip(1).ToArray()),
            _ => Usage(),
        };
    }

    static int Usage()
    {
        Console.Error.WriteLine("KuoLivingWorldCheck rules | war | hand | intercept | hud | ui | settings | recruiters <order.json> <save folder|--fresh> | longrun <order.json> <save> [--days n] | engine <order.json> | determinism <order.json> <save folder> [--ticks n] [--threads n]");
        return 2;
    }
}
