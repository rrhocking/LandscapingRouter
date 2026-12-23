using LandscapingRouter.Application;
using LandscapingRouter.Domain;

namespace LandscapingRouter.Tests;

public class VisitEditsTests
{
    private static readonly DateOnly Monday = new(2026, 12, 14);
    private static readonly DateOnly Tuesday = new(2026, 12, 15);

    private static Customer Gate() => new() { Id = 7, Name = "Library", Notes = "Gate code 1234" };

    [Fact]
    public void Without_edits_the_standard_values_are_used()
    {
        var edits = new VisitEdits();

        Assert.Equal(40, edits.Minutes(Monday, 7, standardMinutes: 40));
        Assert.Equal("Gate code 1234", edits.Notes(Monday, Gate()));
        Assert.False(edits.HasEdits(Monday));
    }

    [Fact]
    public void An_edited_time_is_used_for_that_stop_and_day_only()
    {
        var edits = new VisitEdits();

        Assert.True(edits.TrySetMinutes(Monday, 7, "55", standardMinutes: 40));

        Assert.Equal(55, edits.Minutes(Monday, 7, 40));
        Assert.True(edits.HasMinutesEdit(Monday, 7));
        Assert.Equal(40, edits.Minutes(Tuesday, 7, 40));   // another day
        Assert.Equal(40, edits.Minutes(Monday, 8, 40));    // another customer
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("4")]       // below the minimum
    [InlineData("481")]     // above the maximum
    [InlineData("-5")]
    [InlineData("1.5")]
    [InlineData("1e2")]
    [InlineData("99999999999")]
    public void A_time_that_is_not_whole_minutes_in_range_is_turned_down(string typed)
    {
        var edits = new VisitEdits();
        edits.TrySetMinutes(Monday, 7, "50", 40);

        Assert.False(edits.TrySetMinutes(Monday, 7, typed, 40));

        Assert.Equal(50, edits.Minutes(Monday, 7, 40)); // the earlier edit is untouched
    }

    [Theory]
    [InlineData("5", 5)]
    [InlineData("480", 480)]
    [InlineData(" 45 ", 45)]
    [InlineData("045", 45)]
    public void The_edges_of_the_range_and_stray_spaces_are_accepted(string typed, int expected)
    {
        var edits = new VisitEdits();

        Assert.True(edits.TrySetMinutes(Monday, 7, typed, 40));
        Assert.Equal(expected, edits.Minutes(Monday, 7, 40));
    }

    [Fact]
    public void A_time_equal_to_the_standard_one_removes_the_edit()
    {
        var edits = new VisitEdits();
        edits.TrySetMinutes(Monday, 7, "55", 40);

        edits.TrySetMinutes(Monday, 7, "40", 40);

        Assert.False(edits.HasMinutesEdit(Monday, 7));
        Assert.False(edits.HasEdits(Monday));
    }

    [Fact]
    public void An_edited_note_replaces_the_customers_note_without_changing_the_customer()
    {
        var edits = new VisitEdits();
        var customer = Gate();

        edits.SetNotes(Monday, customer, "Call first");

        Assert.Equal("Call first", edits.Notes(Monday, customer));
        Assert.True(edits.HasNotesEdit(Monday, 7));
        Assert.Equal("Gate code 1234", customer.Notes);       // the customer object is never changed
        Assert.Equal("Gate code 1234", edits.Notes(Tuesday, customer));
    }

    [Fact]
    public void A_note_can_be_cleared_on_purpose()
    {
        var edits = new VisitEdits();
        var customer = Gate();

        edits.SetNotes(Monday, customer, "");

        Assert.Equal("", edits.Notes(Monday, customer));
        Assert.True(edits.HasNotesEdit(Monday, 7));
    }

    [Fact]
    public void A_note_equal_to_the_original_removes_the_edit()
    {
        var edits = new VisitEdits();
        var customer = Gate();
        edits.SetNotes(Monday, customer, "Call first");

        edits.SetNotes(Monday, customer, "  Gate code 1234 ");

        Assert.False(edits.HasNotesEdit(Monday, 7));
    }

    [Fact]
    public void Notes_are_plain_text_trimmed_and_cut_to_the_limit()
    {
        Assert.Equal("a b", VisitEdits.CleanNote("   a b   "));
        Assert.Equal("ab", VisitEdits.CleanNote("  a\tb\r\n  "));        // tabs and line breaks are removed
        Assert.Equal("ab", VisitEdits.CleanNote("a\u0000\u0007b"));
        Assert.Equal("", VisitEdits.CleanNote(null));

        var tooLong = new string('x', VisitEdits.MaxNoteLength + 30);
        Assert.Equal(VisitEdits.MaxNoteLength, VisitEdits.CleanNote(tooLong).Length);
    }

    [Fact]
    public void Markup_in_a_note_is_kept_as_plain_text()
    {
        // It is encoded when shown. Here we only check that nothing is removed or interpreted on the way in.
        Assert.Equal("<script>alert(1)</script>", VisitEdits.CleanNote("<script>alert(1)</script>"));
    }

    [Fact]
    public void Resetting_a_day_puts_back_that_days_values_only()
    {
        var edits = new VisitEdits();
        var customer = Gate();
        edits.TrySetMinutes(Monday, 7, "55", 40);
        edits.SetNotes(Monday, customer, "Call first");
        edits.TrySetMinutes(Tuesday, 7, "60", 40);

        edits.ResetDay(Monday);

        Assert.False(edits.HasEdits(Monday));
        Assert.Equal(40, edits.Minutes(Monday, 7, 40));
        Assert.Equal("Gate code 1234", edits.Notes(Monday, customer));
        Assert.Equal(60, edits.Minutes(Tuesday, 7, 40));
    }

    [Fact]
    public void A_session_cannot_hold_more_than_the_ceiling()
    {
        var edits = new VisitEdits();

        for (var id = 1; id <= VisitEdits.MaxEntries + 10; id++)
            edits.TrySetMinutes(Monday, id, "55", 40);

        Assert.Equal(55, edits.Minutes(Monday, 1, 40));                              // kept
        Assert.Equal(40, edits.Minutes(Monday, VisitEdits.MaxEntries + 10, 40));     // not kept, still the standard value

        // Edits that already exist can still be changed.
        Assert.True(edits.TrySetMinutes(Monday, 1, "60", 40));
        Assert.Equal(60, edits.Minutes(Monday, 1, 40));
    }
}
