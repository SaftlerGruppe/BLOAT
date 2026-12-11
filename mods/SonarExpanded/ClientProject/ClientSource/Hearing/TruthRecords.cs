using Barotrauma;

namespace SonarExpanded.Hearing;

/// <summary>What one source (a creature or a sub) did on the waterfall and on the display this round (issue 52).</summary>
internal sealed class TruthRecord
{
    public required string Species;
    public bool Hidden;
    public float Distance;
    public float RockDb;
    public int RockCells;

    /// <summary>At some frame the source would show (gain 1), showed under the beam, was marked on the display, was named in the corner.</summary>
    public bool EverWouldShow, EverShown, EverMarked, EverLabelled;

    /// <summary>Named in the corner while a trace of it was drawn on the beam's rows, and marked.</summary>
    public bool EverLabelledWithTrace;
}

/// <summary>
/// A small per-round memory for the test command (issue 52). A contact that is never heard (a hidden creature behind
/// rock) exists only for the length of one call and is made again at the next, so the report cannot read its state at the
/// instant it is printed. One record per source that had a contact, kept until the round hooks clear it. Bounded, and no
/// allocation per frame: a record is made once per source, the rest is field writes and one dictionary lookup.
/// </summary>
internal static class TruthRecords
{
    private const int MaxRecords = 64;

    private static readonly Dictionary<Entity, TruthRecord> records = new();

    public static IEnumerable<TruthRecord> All => records.Values;

    public static void Clear() => records.Clear();

    private static TruthRecord? Get(Contact contact)
    {
        if (records.TryGetValue(contact.Source, out TruthRecord? record)) { return record; }
        if (records.Count >= MaxRecords) { return null; }
        record = new TruthRecord
        {
            Species = contact.Source switch
            {
                Character character => character.SpeciesName.Value,
                Submarine sub => sub.Info?.Name ?? "sub",
                _ => "?"
            }
        };
        records.Add(contact.Source, record);
        return record;
    }

    /// <summary>Called by the model for every judged contact, every frame.</summary>
    public static void Note(Contact contact, double now)
    {
        if (Get(contact) is not { } record) { return; }
        record.Hidden = HiddenGroups.IsHidden(contact.Source);
        record.Distance = contact.Distance;
        record.RockDb = contact.RockDb;
        record.RockCells = contact.RockCells;
        record.EverWouldShow |= contact.WouldShowNow;
        record.EverShown |= contact.ShowsNow;
        record.EverMarked |= contact.Visibility(now) > 0.0f;
    }

    /// <summary>Called by the waterfall while a contact is named in the corner.</summary>
    public static void NoteLabelled(Contact contact, bool traced, double now)
    {
        if (Get(contact) is not { } record) { return; }
        record.EverLabelled = true;
        if (traced && contact.Visibility(now) > 0.0f) { record.EverLabelledWithTrace = true; }
    }

    /// <summary>True if one source was shown, marked and named at the same time with a trace drawn, this round.</summary>
    public static bool AnyShownMarkedAndLabelled()
    {
        foreach (TruthRecord record in records.Values)
        {
            if (record.EverWouldShow && record.EverShown && record.EverMarked && record.EverLabelledWithTrace) { return true; }
        }
        return false;
    }
}
