using System.Globalization;
using LandscapingRouter.Domain;

namespace LandscapingRouter.Application;

/// <summary>
/// Changes to a stop's time on site and notes, made on the Day plan page for one visit on one day. They only change
/// what the screen and the printed sheet show. Nothing here reaches the database by itself: the Day plan page's Save
/// button reads the changes with <see cref="Export"/> and stores them through <see cref="ISavedEditRepository"/>.
/// One instance lives for one browser session (it is registered as a scoped service), so edits are private to the
/// person who typed them, survive moving to another day and back, and are gone after a page refresh unless they were saved.
/// </summary>
public sealed class VisitEdits
{
    public const int MinMinutes = 5;
    public const int MaxMinutes = 480;
    public const int MaxNoteLength = 200;

    /// <summary>A ceiling on how much one session can hold, so typed text can never use up the server's memory.</summary>
    public const int MaxEntries = 5000;

    // A null field means "not edited". An edited note can be an empty string, which means it was cleared on purpose.
    private sealed record Edit(int? Minutes, string? Notes);

    private readonly Dictionary<(DateOnly Date, int CustomerId), Edit> edits = new();

    /// <summary>The edited time when there is one, otherwise <paramref name="standardMinutes"/>.</summary>
    public int Minutes(DateOnly date, int customerId, int standardMinutes) =>
        edits.TryGetValue((date, customerId), out var edit) && edit.Minutes is { } minutes ? minutes : standardMinutes;

    public bool HasMinutesEdit(DateOnly date, int customerId) =>
        edits.TryGetValue((date, customerId), out var edit) && edit.Minutes is not null;

    /// <summary>The edited note when there is one, otherwise the customer's own note.</summary>
    public string? Notes(DateOnly date, Customer customer) =>
        edits.TryGetValue((date, customer.Id), out var edit) && edit.Notes is not null ? edit.Notes : customer.Notes;

    public bool HasNotesEdit(DateOnly date, int customerId) =>
        edits.TryGetValue((date, customerId), out var edit) && edit.Notes is not null;

    public bool HasEdits(DateOnly date) => edits.Keys.Any(key => key.Date == date);

    /// <summary>
    /// Sets the time from what was typed. Only whole minutes from <see cref="MinMinutes"/> to <see cref="MaxMinutes"/> are
    /// accepted; anything else returns false and changes nothing. A time equal to the standard one just removes the edit.
    /// </summary>
    public bool TrySetMinutes(DateOnly date, int customerId, string? typed, int standardMinutes)
    {
        if (!int.TryParse(typed?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)
            || minutes < MinMinutes || minutes > MaxMinutes)
            return false;

        var key = (date, customerId);
        edits.TryGetValue(key, out var current);
        Store(key, new Edit(minutes == standardMinutes ? null : minutes, current?.Notes));
        return true;
    }

    /// <summary>Sets the note from what was typed, cleaned up (see <see cref="CleanNote"/>). A note equal to the customer's own just removes the edit.</summary>
    public void SetNotes(DateOnly date, Customer customer, string? typed)
    {
        var cleaned = CleanNote(typed);
        var unchanged = string.Equals(cleaned, CleanNote(customer.Notes), StringComparison.Ordinal);

        var key = (date, customer.Id);
        edits.TryGetValue(key, out var current);
        Store(key, new Edit(current?.Minutes, unchanged ? null : cleaned));
    }

    // Days whose saved changes have already been copied in during this session. A day is copied in once, so changes
    // typed afterwards (or cleared with Reset edits) are never overwritten by the saved copy.
    private readonly HashSet<DateOnly> seeded = [];

    /// <summary>True the first time it is asked for a day in this session, so the page copies that day's saved changes in exactly once.</summary>
    public bool TrySeed(DateOnly date) => seeded.Add(date);

    /// <summary>The current changes for one day, in customer id order, in the shape that is saved.</summary>
    public IReadOnlyList<SavedEdit> Export(DateOnly date) =>
        edits.Where(e => e.Key.Date == date)
            .OrderBy(e => e.Key.CustomerId)
            .Select(e => new SavedEdit(e.Key.CustomerId, e.Value.Minutes, e.Value.Notes))
            .ToList();

    /// <summary>Makes one day's changes exactly these, dropping whatever was there before.</summary>
    public void Replace(DateOnly date, IEnumerable<SavedEdit> saved)
    {
        ResetDay(date);

        foreach (var s in saved)
            Store((date, s.CustomerId), new Edit(s.Minutes, s.Notes));
    }

    /// <summary>Drops the changes for one customer on one day, for example when that customer's stop was moved to another day.</summary>
    public void Remove(DateOnly date, int customerId) => edits.Remove((date, customerId));

    /// <summary>Puts back the original time and notes for every stop of one day.</summary>
    public void ResetDay(DateOnly date)
    {
        foreach (var key in edits.Keys.Where(key => key.Date == date).ToList())
            edits.Remove(key);
    }

    /// <summary>
    /// Plain text only: surrounding spaces and control characters (tabs, line breaks and the like) are removed, and the
    /// result is cut to <see cref="MaxNoteLength"/> characters. It is still encoded as text wherever it is shown.
    /// </summary>
    public static string CleanNote(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "";

        var cleaned = new string(text.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return cleaned.Length > MaxNoteLength ? cleaned[..MaxNoteLength] : cleaned;
    }

    private void Store((DateOnly Date, int CustomerId) key, Edit edit)
    {
        if (edit.Minutes is null && edit.Notes is null)
        {
            edits.Remove(key);
            return;
        }

        // Past the ceiling a new edit is simply not kept; edits already there can still be changed.
        if (!edits.ContainsKey(key) && edits.Count >= MaxEntries)
            return;

        edits[key] = edit;
    }
}
