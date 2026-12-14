using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Ui;
using Meitou.Game.Host;

namespace KuoLivingWorld;

static class RecruiterLabels
{
    static FieldInfo? owner, where, width, height;
    static PropertyInfo? session;
    static MethodInfo? project;
    static PropertyInfo? hidden, editing;

    internal static void Install(ModContext context)
    {
        try
        {
            var ui = AccessTools.TypeByName("Meitou.Game.PlayerInterface") ?? throw new MissingMemberException("PlayerInterface");
            var tags = AccessTools.TypeByName("Meitou.Game.Ui.StealthView");
            var method = tags is null ? null : AccessTools.Method(tags, "AddNameTags");
            owner = method is null ? null : AccessTools.GetDeclaredFields(tags!).FirstOrDefault(f => f.FieldType == ui);
            if (owner is null) method = AccessTools.Method(ui, "AddNameTags");
            var fields = AccessTools.GetDeclaredFields(ui);
            // Meitou 0.28: the interface's session is the internal property Session of type ClientSession (a local game's WorldSession).
            session = AccessTools.Property(ui, "Session") is { } s && s.PropertyType == typeof(ClientSession) ? s : null;
            where = fields.FirstOrDefault(f => f.FieldType == typeof(Func<CharacterSnapshot, Vector3>));
            width = AccessTools.Field(ui, "Width");
            height = AccessTools.Field(ui, "Height");
            project = AccessTools.Method(ui, "Project", [typeof(Vector3)]);
            hidden = AccessTools.Property(ui, "HiddenInWorld");
            editing = AccessTools.Property(ui, "EditorOpen");
            if (method is null || session is null || where is null || width is null || height is null || project is null)
                throw new MissingMemberException("native name-tag projection");
            context.Harmony.Patch(method, postfix: new HarmonyMethod(typeof(RecruiterLabels), nameof(Draw)));
            context.Log("Army Recruiter name tags enabled");
        }
        catch (Exception error) { context.LogError($"Army Recruiter name tags unavailable: {error.GetBaseException().Message}"); }
    }

    static readonly Dictionary<string, string> TextStyle = new()
    {
        ["FontName"] = "Kenshi_StandardFont_Large",
        ["TextAlign"] = "Center",
        ["TextShadow"] = "true",
        ["TextColour"] = "1 1 1",
    };

    static bool failed;

    static void Draw(object __instance, List<UiControl> __0)
    {
        if (failed || Recruiters.VisibleHandles.Length == 0) return;
        try
        {
            object ui = owner?.GetValue(__instance) ?? __instance;
            if (editing?.GetValue(ui) is true || session?.GetValue(ui) is not ClientSession world ||
                where?.GetValue(ui) is not Func<CharacterSnapshot, Vector3> position ||
                width?.GetValue(ui) is not int w || height?.GetValue(ui) is not int h) return;
            var isHidden = hidden?.GetValue(ui) as Func<CharacterId, bool>;
            var handles = Recruiters.VisibleHandles;
            foreach (var actor in world.CurrentSnapshot.Characters)
            {
                if (actor.IsPlayer || Array.IndexOf(handles, actor.Id) < 0 || isHidden?.Invoke(actor.Id) == true) continue;
                if (project?.Invoke(ui, [position(actor) + new Vector3(0, 29, 0)]) is not Vector2 at ||
                    at.X < 0 || at.X >= w || at.Y < 0 || at.Y >= h) continue;
                float scale = Math.Clamp(h / 1080f, 0.75f, 1.5f);
                __0.Add(new($"kuo-recruiter-{actor.Id}", "TextBox", new(at.X - 90 * scale, at.Y - 22 * scale, 180 * scale, 20 * scale),
                    "Army Recruiter", "", "", true, TextStyle, Vector4.Zero, Pickable: false));
            }
        }
        catch (Exception error)
        {
            failed = true;
            KuoLivingWorldMod.Context?.LogError($"Army Recruiter name tags: {error.GetBaseException().Message}");
        }
    }
}
