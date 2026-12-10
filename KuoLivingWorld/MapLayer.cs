using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Ui;

namespace KuoLivingWorld;

/// <summary>
/// C4's political map: on the world map (Overview tab), a coloured halo under every overhaul town, in the colour of whoever holds it now in the
/// world's politics, with a tooltip: holder, condition, since when, and what the player last saw there if that differs. A postfix on the map's
/// own content builder (found by name; a game without it leaves the layer off with a log line). Draws from the published view only.
/// </summary>
static class MapLayer
{
    static MethodInfo? addMapContent;
    static PropertyInfo? uiScale;
    static FieldInfo? playerOfPart;

    internal static string Install(ModContext c)
    {
        var ui = AccessTools.TypeByName("Meitou.Game.PlayerInterface");
        if (ui is null) return "off (no PlayerInterface)";
        // 0.17.2: the map is PlayerInterface's WorldMap part.
        var part = AccessTools.Property(ui, "WorldMap")?.PropertyType;
        addMapContent = part is null ? null : AccessTools.Method(part, "AddMapContent");
        uiScale = part is null ? null : AccessTools.Property(part, "UiScale");
        playerOfPart = part is null ? null : AccessTools.GetDeclaredFields(part).FirstOrDefault(f => f.FieldType == ui);
        if (addMapContent is null) { c.LogError("political map off (the game's map builder AddMapContent was not found)"); return "off"; }
        try
        {
            c.Harmony.Patch(addMapContent, postfix: new HarmonyMethod(typeof(MapLayer), nameof(After)));
            return "on";
        }
        catch (Exception e)
        {
            c.LogError($"political map off ({e.GetBaseException().Message})");
            return "off";
        }
    }

    internal const float Extent = 147456;

    internal static Vector2 Screen(UiRect bounds, Vector3 world) =>
        new(bounds.X + (world.X + Extent) / (2 * Extent) * bounds.Width, bounds.Y + (world.Z + Extent) / (2 * Extent) * bounds.Height);

    static readonly Vector4[] Palette =
    [
        new(0.90f, 0.30f, 0.25f, 1), new(0.25f, 0.55f, 0.90f, 1), new(0.95f, 0.75f, 0.20f, 1), new(0.35f, 0.75f, 0.35f, 1),
        new(0.70f, 0.40f, 0.85f, 1), new(0.95f, 0.55f, 0.20f, 1), new(0.30f, 0.80f, 0.80f, 1), new(0.90f, 0.45f, 0.70f, 1),
        new(0.60f, 0.65f, 0.30f, 1), new(0.55f, 0.40f, 0.30f, 1), new(0.80f, 0.80f, 0.80f, 1), new(0.40f, 0.45f, 0.75f, 1),
    ];
    static readonly Vector4 Ruin = new(0.35f, 0.33f, 0.30f, 1);

    /// <summary>A faction's colour, fixed by its name (the same in every game and on every map).</summary>
    /// <summary>(Phase 10) A faction of a nation takes its nation's colour on the map and the pages (faction name -> colour), set once at start.</summary>
    internal static volatile IReadOnlyDictionary<string, Vector4> NationColours = new Dictionary<string, Vector4>();

    internal static Vector4 Hex(string hex)
    {
        string h = hex.TrimStart('#');
        if (h.Length != 6 || !uint.TryParse(h, System.Globalization.NumberStyles.HexNumber, null, out uint v)) return new(0.75f, 0.75f, 0.75f, 1);
        return new(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f, 1);
    }

    internal static Vector4 ColourOf(string? faction)
    {
        if (faction is null) return Ruin;
        if (NationColours.TryGetValue(faction, out var nc)) return nc;
        uint h = 2166136261;
        foreach (char ch in faction) h = (h ^ ch) * 16777619;
        return Palette[h % (uint)Palette.Length];
    }

    internal static string Describe(Facts facts, string? faction, string condition) => condition switch
    {
        "ruined" => "in ruins",
        "occupied" => $"taken by {facts.FactionName(faction)}",
        "rebuilt" => $"rebuilt by {facts.FactionName(faction)}",
        "resettled" => $"resettled by {facts.FactionName(faction)}",
        "reinforced" => $"held by {facts.FactionName(faction)}, with more soldiers at its gates",
        "interim" => $"held for now by {facts.FactionName(faction)}",
        _ => $"held by {facts.FactionName(faction)}",
    };

    static string Rgba(Vector4 c) => FormattableString.Invariant($"{c.X:0.###} {c.Y:0.###} {c.Z:0.###} {c.W:0.###}");

    static float ScaleOf(object instance)
    {
        object? on = uiScale is null ? null : uiScale.DeclaringType!.IsInstanceOfType(instance) ? instance : playerOfPart?.GetValue(instance);
        return on is not null && uiScale!.GetValue(on) is float s && s > 0 ? s : 1;
    }

    static void After(object __instance, string id, List<UiControl> controls)
    {
        if (id != "overview" || !Options.Live.PoliticalMap || KuoLivingWorldMod.Facts is not { } facts) return;
        try
        {
            var v = PoliticsSystem.Current?.Chronicle.Published;
            if (v is null || v.Sites.Count == 0) return;
            int image = controls.FindIndex(c => c.Name == "MapImage");
            if (image < 0) return;
            var bounds = controls[image].Bounds;
            var viewport = controls[image].Clip ?? bounds;
            float ui = ScaleOf(__instance);
            float size = 30 * ui;
            int at = image;
            foreach (var site in v.Sites)
            {
                var p = Screen(bounds, site.Position);
                var box = new UiRect(p.X - size / 2, p.Y - size / 2, size, size);
                var clip = box.Intersect(viewport);
                if (clip.Width <= 0 || clip.Height <= 0) continue;
                bool ruined = site.Condition == "ruined";
                var colour = ruined ? Ruin : ColourOf(facts.FactionName(site.Faction));
                bool unseen = site.Faction != site.SeenFaction || site.Condition != site.SeenCondition;
                string tip = $"{site.Name}\nNow:\t{Describe(facts, site.Faction, site.Condition)} (since day {site.Since})"
                             + (unseen ? $"\nYou saw:\t{Describe(facts, site.SeenFaction, site.SeenCondition)}\n(news not yet seen with your own eyes)" : "");
                var props = new Dictionary<string, string>
                {
                    ["ImageResource"] = "Kenshi_MapMarkers", ["ImageGroup"] = "SmallPlace", ["ImageName"] = "SmallPlace",
                    ["Colour"] = Rgba(unseen ? colour with { W = 0.75f } : colour), [UiTooltips.Type] = "4", [UiTooltips.Data] = tip,
                };
                // Right after the map picture: the game's own town icons are drawn over our halos.
                controls.Insert(++at, new UiControl($"kuolw-town-{site.Site}", "ImageBox", box, "", "", "", true, props, default, Pickable: true, Clip: viewport));
            }
            var text = new Dictionary<string, string> { ["FontName"] = "Kenshi_StandardFont_Medium", ["TextAlign"] = "Left Top" };
            var legend = new UiRect(viewport.X + 8 * ui, viewport.Y + viewport.Height - 26 * ui, 520 * ui, 22 * ui);
            const string caption = "Political map (Kuo Living World): towns coloured by who holds them now";
            controls.Add(new UiControl("kuolw-legend-shadow", "TextBox", legend with { X = legend.X + 1, Y = legend.Y + 1 }, caption, "", "", true, text, default,
                new Vector4(0, 0, 0, 1), Pickable: false, TextScale: ui, Clip: viewport));
            controls.Add(new UiControl("kuolw-legend", "TextBox", legend, caption, "", "", true, text, default, new Vector4(0.93f, 0.89f, 0.80f, 1),
                Pickable: false, TextScale: ui, Clip: viewport));
        }
        catch (Exception e) { KuoLivingWorldMod.Context?.LogError($"political map: {e.Message}"); }
    }
}
