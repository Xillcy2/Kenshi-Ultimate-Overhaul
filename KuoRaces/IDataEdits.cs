namespace KuoRaces;

/// <summary>What the applier needs of the data phase: ModDataContext in the game (<see cref="ModDataEdits"/>), a fake in the check.</summary>
public interface IDataEdits
{
    /// <summary>The FCS type name (e.g. "RACE", "RACE_GROUP") of a loaded record, or null when no record has that id.</summary>
    string? TypeOf(string id);

    /// <summary>Whether Add can make a record of this FCS type name.</summary>
    bool KnowsType(string type);

    IRecordEdit Add(string id, string type, string name);

    IRecordEdit Edit(string id);
}

public interface IRecordEdit
{
    void Bool(string key, bool value);
    void Int(string key, int value);
    void Float(string key, float value);
    void String(string key, string value);
    void Filename(string key, string value);

    /// <summary>Renames the record (an edit's `name`: FcsRecord.Name with the rename flag, as a data file's rename does).</summary>
    void Rename(string name);

    /// <summary>Adds reference entries to a list (an entry with every value int.MaxValue removes that target), as a data file's change does.</summary>
    void References(string list, IReadOnlyList<(string Target, int V0, int V1, int V2)> entries);
}
