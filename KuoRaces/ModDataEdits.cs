using Meitou.Data.Fcs;
using Meitou.Modding;

namespace KuoRaces;

/// <summary>The data phase's ModDataContext behind <see cref="IDataEdits"/>. A record's type is the loaded record's own (GameRecord.Type) in the
/// FCS editor's spelling ("RACE_GROUP", <see cref="FcsNames"/>); c.Data holds the data files and every earlier mod's data-phase changes, so
/// Kenshi Races' records are there when it is loaded above KUO.</summary>
sealed class ModDataEdits(ModDataContext c) : IDataEdits
{
    public string? TypeOf(string id) => c.Data.Find(id) is { } r ? FcsNames.ToFcs(r.Type.ToString()) : null;

    public bool KnowsType(string type) => Parse(type) is not null;

    public IRecordEdit Add(string id, string type, string name) =>
        new RecordEdit(c.Add(id, Parse(type) ?? throw new ArgumentException($"record type {type}"), name));

    public IRecordEdit Edit(string id) => new RecordEdit(c.Edit(id));

    static FcsRecordType? Parse(string type) =>
        Enum.TryParse<FcsRecordType>(FcsNames.ToMember(type), ignoreCase: false, out var t) && Enum.IsDefined(t) ? t : null;

    sealed class RecordEdit(FcsRecord r) : IRecordEdit
    {
        public void Bool(string key, bool value) => r.Bools[key] = value;
        public void Int(string key, int value) => r.Ints[key] = value;
        public void Float(string key, float value) => r.Floats[key] = value;
        public void String(string key, string value) => r.Strings[key] = value;
        public void Filename(string key, string value) => r.Filenames[key] = value;

        public void Rename(string name)
        {
            r.Name = name;
            r.Flags |= 2;                  // the rename bit: the game reads only this to rename an existing record
        }

        public void References(string list, IReadOnlyList<(string Target, int V0, int V1, int V2)> entries) =>
            r.References[list] = [.. r.References.GetValueOrDefault(list) ?? [], .. entries.Select(e => new FcsReference(e.Target, e.V0, e.V1, e.V2))];
    }
}
