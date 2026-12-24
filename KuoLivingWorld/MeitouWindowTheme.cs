using System.Numerics;
using HarmonyLib;
using Meitou.Data.Ui;
using Meitou.Game.Rendering.Ui;
using Meitou.Game.Ui.Kit;
using Meitou.Modding;

namespace ModWindowStyling;

/// <summary>Draws Meitou atlas surfaces in the existing painter, preserving window stacking and input.</summary>
internal static class MeitouWindowTheme
{
    internal const string Plate = "MeitouModPlate", Header = "MeitouModHeader", Title = "MeitouModTitle",
        PaperTitle = "MeitouModPaperTitle", Button = "MeitouModButton", Selected = "MeitouModSelected", Warning = "MeitouModWarning", Disabled = "MeitouModDisabled", Well = "MeitouModWell";

    internal static void Install(ModContext context)
    {
        // The two game interfaces paint the same extension through different entry points.
        var composer = typeof(UiPainter).Assembly.GetType("Meitou.Game.Ui.Hud.HudComposer", throwOnError: true)!;
        var slice = AccessTools.Method(composer, "DrawControlSlice") ?? throw new MissingMemberException("HudComposer.DrawControlSlice");
        var painter = AccessTools.Method(typeof(UiPainter), nameof(UiPainter.Draw));
        var type = typeof(MeitouWindowTheme);
        context.Harmony.Patch(painter, prefix: new HarmonyMethod(type, nameof(Paint)));
        context.Harmony.Patch(slice, prefix: new HarmonyMethod(type, nameof(PaintNative)));
    }

    static void PaintNative(ref IReadOnlyList<UiControl> controls, Vector2 mouse, string? activeAction)
        => Paint(ref controls, mouse, activeAction);

    static readonly UiTokens Tokens = new();

    internal static void Paint(ref IReadOnlyList<UiControl> controls, Vector2 mouse, string? __4)
    {
        if (!KuoLivingWorld.Options.Live.MeitouTheme) return;
        List<UiControl>? styled = null;
        for (int i = 0; i < controls.Count; i++)
        {
            var c = controls[i];
            string role = c.Skin;
            // Style markers are also used by UiNode-based windows. Their IDs are scoped to their own extension.
            bool ours = c.Name.StartsWith("KuoLivingWorld:", StringComparison.Ordinal);
            if (!ours || role is not (Plate or Header or Title or PaperTitle or Button or Selected or Warning or Disabled or Well))
            {
                styled?.Add(c);
                continue;
            }
            if (styled is null) styled = [.. controls.Take(i)];
            AddSurface(styled, c, role, mouse, __4);
        }
        if (styled is not null) controls = styled;
    }

    internal static void AddSurface(List<UiControl> output, UiControl c, string role, Vector2 mouse, string? action)
    {
        var caption = new Dictionary<string, string>(c.Properties);
        if (role is Title or PaperTitle)
        {
            caption["TextColour"] = "#140806";
            caption["FontPixels"] = ((int)Math.Clamp(c.Bounds.Height * 0.48f, 9f, 28f))
                .ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (role == PaperTitle) AddSurface(output, c with { Caption = "" }, Header, mouse, action);
            output.Add(c with { Skin = "", Properties = caption, TextColour = Tokens.Secondary });
            return;
        }

        bool enabled = c.Enabled && role != Disabled;
        bool hovered = enabled && c.Action.Length != 0 && (c.Clip ?? c.Bounds).Contains(mouse.X, mouse.Y)
            && c.Bounds.Contains(mouse.X, mouse.Y);
        bool pressed = enabled && c.Action.Length != 0 && c.Action == action;
        string? alpha = c.Properties.GetValueOrDefault("Alpha");
        string? source = role switch
        {
            Plate => "1620 136 200 510",
            Header => "351 456 166 83",
            Selected or Button or Warning or Disabled => pressed || role == Selected ? "741 766 118 45" : "612 766 118 45",
            _ => null,
        };
        if (source is not null)
        {
            string tint = role switch
            {
                Plate => "0.47 0.42 0.38 1",
                Header => "1 1 1 1",
                _ => !enabled ? "0.50 0.50 0.50 0.65" : hovered || pressed ? "0.95 0.95 0.95 1" : "0.76 0.76 0.76 1",
            };
            var art = new Dictionary<string, string>
            {
                ["ImageTexture"] = "Kenshi_UI.png",
                ["ImageRect"] = source,
                ["Colour"] = tint,
            };
            if (alpha is not null) art["Alpha"] = alpha;
            if (role != Plate) art["ImageBorder"] = "6";
            output.Add(new(c.Name + ".surface", "ImageBox", c.Bounds, "", "", "",
                true, art, role == Plate ? Tokens.Plate : Vector4.Zero, Pickable: false, Clip: c.Clip));
        }

        bool button = role is Button or Selected or Warning or Disabled;
        var ink = !enabled ? Tokens.GreyedBright : role == Warning ? c.TextColour ?? Tokens.BadBright : Tokens.PaperLight;
        if (button)
        {
            caption.Remove("TextColour");
            caption.TryAdd("TextAlign", "HCenter VCenter");
        }
        output.Add(c with
        {
            Skin = "",
            Properties = caption,
            Background = role == Well ? Tokens.WellFill : Vector4.Zero,
            TextColour = button ? ink : c.TextColour,
            ActiveColour = null,
        });
    }
}
