namespace KuoRaces;

/// <summary>The FCS editor's record type names (fcs.def: "RACE_GROUP") and the engine's FcsRecordType member names ("RaceGroup"), each way.
/// Pure string work, so the patch and the check need no game DLL; the check proves the round trip over every FcsRecordType member.</summary>
public static class FcsNames
{
    /// <summary>"RACE_GROUP" -> "RaceGroup".</summary>
    public static string ToMember(string fcsName) =>
        string.Concat(fcsName.Split('_', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant()));

    /// <summary>"RaceGroup" -> "RACE_GROUP".</summary>
    public static string ToFcs(string member)
    {
        var b = new System.Text.StringBuilder(member.Length + 4);
        for (int i = 0; i < member.Length; i++)
        {
            char ch = member[i];
            if (i > 0 && char.IsUpper(ch)) b.Append('_');
            b.Append(char.ToUpperInvariant(ch));
        }

        return b.ToString();
    }
}
