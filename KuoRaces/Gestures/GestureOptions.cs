using Meitou.Modding;

namespace KuoRaces.Gestures;

/// <summary>
/// The gestures' settings page (KUO 3.1.0: the KUO Kenshi Races add-on's own page, engine AddSettings once per mod; until 3.0.0 these sat in
/// KuoLivingWorld's page as a "Gestures (with Kenshi Races)" sub-group). Registered by the add-on, which is the only mod that starts the
/// gestures; every property forwards to <see cref="GestureSettings.Live"/>, and the serial step reads the copy it takes.
/// </summary>
public sealed class GestureOptions
{
    public static readonly GestureOptions Live = new();

    [Setting("How often people gesture", Hint = "People in town play Kenshi Races' clips when they stand or sit idle: townsfolk chat with their hands, barmen wave, guards stand alert, patrons drink. Off: none.",
        Options = ["Off", "Rare", "Normal", "Lively"])]
    public string GestureFrequency { get => GestureSettings.Live.Frequency; set => GestureSettings.Live.Frequency = value; }

    [Setting("Dancing in bars at night", Hint = "Bar patrons standing about may dance from 20:00 to 03:00.")]
    public bool GestureDancing { get => GestureSettings.Live.Dancing; set => GestureSettings.Live.Dancing = value; }

    [Setting("Seated patrons", Hint = "Patrons sitting in a bar drink, cross their arms or doze off.")]
    public bool GestureSeated { get => GestureSettings.Live.Seated; set => GestureSettings.Live.Seated = value; }

    [Setting("Shopkeepers bow to you", Hint = "A shopkeeper or barman bows once when one of your people comes close.")]
    public bool GestureBow { get => GestureSettings.Live.Bow; set => GestureSettings.Live.Bow = value; }

    [Setting("Soldiers drill at dawn", Hint = "From 06:00 to 09:00, soldiers standing about together do their exercises as a squad: jumping jacks, squats, boxing, sword drills.")]
    public bool GestureDrill { get => GestureSettings.Live.Drill; set => GestureSettings.Live.Drill = value; }

    [Setting("Cheers and war cries", Hint = "The winners of a fight cheer, victors cheer in a town they stormed, an army shouts as it marches, and a recruit bows to you when he joins.")]
    public bool GestureEvents { get => GestureSettings.Live.Events; set => GestureSettings.Live.Events = value; }

    [Setting("The peoples' own ways", Hint = "The Sunmane Pride shout and stomp, the Rook Court pick things up and keep watch, the Tidebound practise kung fu and sit cross-legged.")]
    public bool GestureFlavour { get => GestureSettings.Live.Flavour; set => GestureSettings.Live.Flavour = value; }

    [Setting("Your people's gestures", Hint = "Right-click one of your selected characters: Gesture: Bow, Wave, Cheer, Chat, War cry, Stomp. The selected who stand still play it; a move ends it.")]
    public bool GestureYourPeople { get => GestureSettings.Live.YourPeople; set => GestureSettings.Live.YourPeople = value; }
}
