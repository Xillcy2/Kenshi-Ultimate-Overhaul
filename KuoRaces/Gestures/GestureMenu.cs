using Meitou.Game.Ui;

namespace KuoRaces.Gestures;

/// <summary>
/// R6: the "Gesture: ..." rows of the right-click menu of one of the player's selected characters (engine AddCharacterMenuVerbs). The rows
/// show when the character clicked is one of the selection and the setting is on; a chosen row queues a <see cref="GestureOrder"/> for the
/// whole selection. Host thread, no world: it reads only the catalog and the live settings.
/// </summary>
sealed class GestureMenu(IReadOnlyList<CatalogVerb> verbs) : IUiExtension
{
    public string Id => "KuoRacesGestures";

    public void Register(UiRegistration r) => r.AddCharacterMenuVerbs(Rows);

    internal IEnumerable<UiMenuVerb> Rows(UiMenuContext c)
    {
        if (verbs.Count == 0 || !GestureSettings.Live.YourPeople || GestureSettings.Live.Frequency == "Off") yield break;
        var selected = c.Selected;
        if (selected.Count == 0 || !selected.Contains(c.Target.Id)) yield break;
        foreach (var v in verbs)
        {
            string key = v.Key;
            var who = selected.ToArray();
            yield return new UiMenuVerb(v.Caption, () => c.Enqueue(new GestureOrder(who, key) { Tick = c.Tick }));
        }
    }
}
