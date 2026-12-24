using LandscapingRouter.Application;
using LandscapingRouter.Domain;

namespace LandscapingRouter.Tests;

public class EmployeeRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 24);
    private static readonly int[] Crews = [1, 2];

    private static EmployeeForm Good() => new()
    {
        FirstName = "Moe",
        LastName = "Lawns",
        JobTitle = JobTitles.CrewLead,
        CrewId = 1,
        Phone = "404-555-0101",
        Email = "moe.lawns@example.com",
        HireDate = "2019-03-04",
        Active = true,
        Notes = "Runs the morning crew",
        Windows =
        [
            new AvailabilityForm { Day = DayOfWeek.Monday, Start = "07:00", End = "15:30" },
            new AvailabilityForm { Day = DayOfWeek.Saturday, Start = "08:00", End = "12:00" }
        ]
    };

    private static EmployeeValidation Check(EmployeeForm form) => EmployeeRules.Validate(form, Crews, Today);

    [Fact]
    public void A_good_form_is_accepted_and_cleaned()
    {
        var form = Good();
        form.FirstName = "  Moe\t";

        var result = Check(form);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        var update = result.Update!;
        Assert.Equal("Moe", update.FirstName);
        Assert.Equal(new DateOnly(2019, 3, 4), update.HireDate);
        Assert.Equal(2, update.Windows.Count);
        Assert.Equal(new TimeOnly(7, 0), update.Windows[0].Start);
    }

    [Fact]
    public void Empty_optional_fields_are_saved_as_nothing()
    {
        var form = Good();
        form.Phone = "";
        form.Email = "  ";
        form.Notes = "";
        form.CrewId = null;
        form.Windows = [];

        var update = Check(form).Update!;

        Assert.Null(update.Phone);
        Assert.Null(update.Email);
        Assert.Null(update.Notes);
        Assert.Null(update.CrewId);
        Assert.Empty(update.Windows);
    }

    [Theory]
    [InlineData("", "Last", "First name is required.")]
    [InlineData("First", "  ", "Last name is required.")]
    public void Names_are_required(string first, string last, string expected)
    {
        var form = Good();
        form.FirstName = first;
        form.LastName = last;

        Assert.Contains(expected, Check(form).Errors);
    }

    [Fact]
    public void A_name_that_is_too_long_is_turned_down()
    {
        var form = Good();
        form.LastName = new string('x', EmployeeRules.MaxNameLength + 1);

        Assert.Contains(Check(form).Errors, e => e.StartsWith("Last name can be at most"));
    }

    [Fact]
    public void The_job_title_must_come_from_the_list()
    {
        var form = Good();
        form.JobTitle = "<b>Boss</b>";

        Assert.Contains("Pick a job title from the list.", Check(form).Errors);
    }

    [Theory]
    [InlineData("404-555-0101", true)]
    [InlineData("+1 (404) 555.0101", true)]
    [InlineData("call me", false)]
    [InlineData("404-555-0101 ext <1>", false)]
    public void Phone_numbers_use_only_phone_characters(string phone, bool valid)
    {
        var form = Good();
        form.Phone = phone;

        Assert.Equal(valid, Check(form).IsValid);
    }

    [Theory]
    [InlineData("a@b.com", true)]
    [InlineData("moe.lawns@example.com", true)]
    [InlineData("no-at-sign", false)]
    [InlineData("two@@example.com", false)]
    [InlineData("a@b", false)]
    [InlineData("a b@example.com", false)]
    [InlineData("@example.com", false)]
    [InlineData("a@example.", false)]
    public void Emails_must_look_like_emails(string email, bool valid)
    {
        var form = Good();
        form.Email = email;

        Assert.Equal(valid, Check(form).IsValid);
    }

    [Theory]
    [InlineData("2026-12-24", true)]     // today
    [InlineData("1990-01-01", true)]
    [InlineData("2026-12-25", false)]    // tomorrow
    [InlineData("1989-12-31", false)]
    [InlineData("12/24/2026", false)]
    [InlineData("", false)]
    [InlineData("not a date", false)]
    public void The_hire_date_must_be_a_real_date_not_in_the_future(string hired, bool valid)
    {
        var form = Good();
        form.HireDate = hired;

        Assert.Equal(valid, Check(form).IsValid);
    }

    [Fact]
    public void The_crew_must_exist()
    {
        var form = Good();
        form.CrewId = 99;

        Assert.Contains("Pick a crew from the list, or none.", Check(form).Errors);
    }

    [Fact]
    public void Notes_are_cleaned_and_cut_to_the_limit()
    {
        var form = Good();
        form.Notes = "  <script>x</script>\r\n" + new string('y', 300);

        var notes = Check(form).Update!.Notes!;

        Assert.Equal(EmployeeRules.MaxNotesLength, notes.Length);
        Assert.StartsWith("<script>x</script>", notes);   // kept as plain text, encoded when shown
        Assert.DoesNotContain('\r', notes);
    }

    [Theory]
    [InlineData("15:30", "07:00")]   // ends before it starts
    [InlineData("07:00", "07:00")]   // takes no time
    [InlineData("", "07:00")]
    [InlineData("7am", "15:00")]
    [InlineData("25:00", "26:00")]
    public void A_window_needs_a_start_before_its_end(string start, string end)
    {
        var form = Good();
        form.Windows = [new AvailabilityForm { Day = DayOfWeek.Monday, Start = start, End = end }];

        Assert.False(Check(form).IsValid);
    }

    [Fact]
    public void Windows_on_one_day_may_touch_but_not_overlap()
    {
        var form = Good();
        form.Windows =
        [
            new AvailabilityForm { Day = DayOfWeek.Monday, Start = "07:00", End = "12:00" },
            new AvailabilityForm { Day = DayOfWeek.Monday, Start = "12:00", End = "15:00" }
        ];
        Assert.True(Check(form).IsValid);

        form.Windows[1].Start = "11:59";
        Assert.Contains("Monday: two windows overlap.", Check(form).Errors);
    }

    [Fact]
    public void The_same_times_on_different_days_are_fine_and_windows_come_back_in_week_order()
    {
        var form = Good();
        form.Windows =
        [
            new AvailabilityForm { Day = DayOfWeek.Sunday, Start = "09:00", End = "12:00" },
            new AvailabilityForm { Day = DayOfWeek.Friday, Start = "09:00", End = "12:00" },
            new AvailabilityForm { Day = DayOfWeek.Monday, Start = "09:00", End = "12:00" }
        ];

        var days = Check(form).Update!.Windows.Select(w => w.Day).ToArray();

        Assert.Equal([DayOfWeek.Monday, DayOfWeek.Friday, DayOfWeek.Sunday], days);
    }

    [Fact]
    public void Too_many_windows_are_turned_down()
    {
        var form = Good();
        form.Windows = Enumerable.Range(0, EmployeeRules.MaxWindows + 1)
            .Select(_ => new AvailabilityForm())
            .ToList();

        Assert.Contains(Check(form).Errors, e => e.StartsWith("At most"));
    }

    [Fact]
    public void An_unknown_day_number_is_turned_down()
    {
        var form = Good();
        form.Windows = [new AvailabilityForm { Day = (DayOfWeek)42, Start = "07:00", End = "08:00" }];

        Assert.False(Check(form).IsValid);
    }

    [Fact]
    public void Every_problem_is_reported_at_once()
    {
        var form = Good();
        form.FirstName = "";
        form.Email = "nope";
        form.HireDate = "";

        Assert.Equal(3, Check(form).Errors.Count);
    }
}

public class PlainTextTests
{
    [Fact]
    public void Control_characters_are_removed_and_the_ends_trimmed()
    {
        Assert.Equal("ab", PlainText.Clean("  a\tb\r\n ", 50));
        Assert.Equal("ab", PlainText.Clean("a\u0000\u0007b", 50));
        Assert.Equal("", PlainText.Clean(null, 50));
    }

    [Fact]
    public void The_result_is_cut_to_the_limit()
    {
        Assert.Equal(5, PlainText.Clean(new string('x', 80), 5).Length);
    }

    [Fact]
    public void Markup_is_left_alone_because_it_is_encoded_when_shown()
    {
        Assert.Equal("<b>hi</b>", PlainText.Clean("<b>hi</b>", 50));
    }
}

public class AvailabilitySummaryTests
{
    private static EmployeeAvailability W(DayOfWeek day, int startHour, int startMinute, int endHour, int endMinute) =>
        new() { Day = day, Start = new TimeOnly(startHour, startMinute), End = new TimeOnly(endHour, endMinute) };

    [Fact]
    public void Nothing_set_says_so()
    {
        Assert.Equal("Not set", AvailabilitySummary.Describe([]));
    }

    [Fact]
    public void A_work_week_is_a_range()
    {
        var days = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday };

        var text = AvailabilitySummary.Describe(days.Select(d => W(d, 7, 0, 15, 30)));

        Assert.Equal("Mon\u2013Fri 7:00 AM\u20133:30 PM", text);
    }

    [Fact]
    public void Different_times_are_listed_separately_in_week_order()
    {
        var windows = new[]
        {
            W(DayOfWeek.Saturday, 8, 0, 12, 0),
            W(DayOfWeek.Monday, 7, 0, 15, 30),
            W(DayOfWeek.Tuesday, 7, 0, 15, 30),
            W(DayOfWeek.Wednesday, 7, 0, 15, 30)
        };

        Assert.Equal("Mon\u2013Wed 7:00 AM\u20133:30 PM; Sat 8:00 AM\u201312:00 PM", AvailabilitySummary.Describe(windows));
    }

    [Fact]
    public void Days_that_are_not_next_to_each_other_are_listed()
    {
        var windows = new[] { DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday }.Select(d => W(d, 7, 0, 15, 0));

        Assert.Equal("Mon, Wed, Fri 7:00 AM\u20133:00 PM", AvailabilitySummary.Describe(windows));
    }

    [Fact]
    public void Two_days_in_a_row_are_listed_not_dashed()
    {
        var windows = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday }.Select(d => W(d, 9, 0, 17, 0));

        Assert.Equal("Mon, Tue 9:00 AM\u20135:00 PM", AvailabilitySummary.Describe(windows));
    }

    [Fact]
    public void Sunday_comes_last_in_the_week()
    {
        var windows = new[] { DayOfWeek.Sunday, DayOfWeek.Friday, DayOfWeek.Saturday }.Select(d => W(d, 9, 0, 12, 0));

        Assert.Equal("Fri\u2013Sun 9:00 AM\u201312:00 PM", AvailabilitySummary.Describe(windows));
    }
}
