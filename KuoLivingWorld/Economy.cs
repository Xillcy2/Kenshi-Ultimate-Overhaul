namespace KuoLivingWorld;

/// <summary>
/// (3.8.0, the balance pass) The economy factor: how much an ordinary soldier's looted kit sells for in the player's game against the overhaul's own
/// economy, so the overhaul's cat amounts (pay, purses, tribute, the war chest, alliances, a charter, reparations) stay as hard to earn as designed when
/// another mod changes the game's prices. The kit's sell value (the balance sheet's S2 measure, toolchain gear.py) is
/// <c>global price mult x loot price mult GEAR x (weapon share x sword price mult + armour share x armor price mult)</c> over base values the
/// constants do not touch, so the factor is that product in the player's GLOBAL CONSTANTS divided by the same product in the overhaul's build
/// (facts <c>economy.reference</c>, written by <c>kuo.py codelayer</c> from the build's own constants).
/// </summary>
static class Economy
{
    internal const string Global = "global price mult", LootGear = "loot price mult GEAR", Sword = "sword price mult", Armour = "armor price mult";
    internal const string ConstantsRecord = "110-gamedata.quack";

    /// <summary>The factor for the live constants (<paramref name="live"/>: a constant's value in the player's game, null when unknown) and a short
    /// account of it for the log and the Career page. 1 when the facts carry no reference.</summary>
    internal static (double Factor, string Note) Compute(EconomyRules rules, Func<string, double?> live)
    {
        var r = rules.Reference;
        if (r.Count == 0) return (1, "no reference in the facts: amounts as designed");
        double Ratio(string key)
        {
            if (!r.TryGetValue(key, out double design) || design <= 0) return 1;
            return live(key) is { } v && !double.IsNaN(v) && v >= 0 ? v / design : 1;
        }
        double w = Math.Clamp(rules.WeaponShare, 0, 1);
        double g = Ratio(Global), loot = Ratio(LootGear), s = Ratio(Sword), a = Ratio(Armour);
        double raw = g * loot * (w * s + (1 - w) * a);
        double f = Math.Round(Math.Clamp(raw, rules.Min, rules.Max), 2);
        string note = Math.Abs(raw - 1) < 0.005
            ? "your game's prices are the overhaul's own"
            : $"global prices x{g:0.##}, looted gear sells x{loot:0.##}, weapons x{s:0.##}, armour x{a:0.##}" + (f != Math.Round(raw, 2) ? $" (kept within {rules.Min:0.##} to {rules.Max:0.##})" : "");
        return (f, note);
    }

    /// <summary>The factor in force: the facts' factor while "Prices and pay follow your game's economy" is on, else 1.</summary>
    internal static double FactorOf(Facts facts, Options o) => o.EconomyFollows ? facts.EconomyFactor : 1;

    /// <summary>A reward (pay, a purse, tribute): times the "Pay and tribute" setting and the economy factor.</summary>
    internal static long Pay(Facts facts, Options o, double design) => (long)Math.Round(Math.Max(0, design) * Math.Max(0, o.PayMultiplier) * FactorOf(facts, o));

    /// <summary>A price (recruits, arms, an alliance, a charter, reparations): times the economy factor only (the pay setting is the player's taste
    /// for rewards, not a discount).</summary>
    internal static long Price(Facts facts, Options o, double design) => (long)Math.Round(Math.Max(0, design) * FactorOf(facts, o));

    /// <summary>The line for the Career page.</summary>
    internal static string Line(Facts facts, Options o) => !o.EconomyFollows
        ? "Economy: off, amounts as the overhaul sets them (Settings > Mods)."
        : $"Economy: x{facts.EconomyFactor:0.##} ({facts.EconomyNote}).";
}
