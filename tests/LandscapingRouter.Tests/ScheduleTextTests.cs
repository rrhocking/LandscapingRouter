using LandscapingRouter.Application;

namespace LandscapingRouter.Tests;

public class ScheduleTextTests
{
    private static readonly DateOnly Monday = new(2026, 12, 28);

    private static ShareDay Planned(DateOnly date) => new(date,
    [
        new ShareCrew("Crew 1",
        [
            new ShareStop(2, "Second House", "2 Oak St", 75, null),
            new ShareStop(1, "First House", "1 Elm St", 30, "Gate code at side"),
        ]),
        new ShareCrew("Crew 2", [new ShareStop(1, "Other", "9 Pine Rd", 60, "")]),
    ]);

    [Fact]
    public void DayText_ListsCrewsAndStopsInOrderWithAddressTimeAndNotes()
    {
        var text = ScheduleText.ForDay(Planned(Monday));

        Assert.Equal(
            "Monday, December 28\n" +
            "\nCrew 1\n" +
            "1. First House, 1 Elm St (30 min) - Gate code at side\n" +
            "2. Second House, 2 Oak St (1 h 15 min)\n" +
            "\nCrew 2\n" +
            "1. Other, 9 Pine Rd (1 h)\n",
            text);
    }

    [Fact]
    public void WeekText_HasEveryDayAndSaysWhenADayIsNotPlanned()
    {
        var days = new[] { Planned(Monday), new ShareDay(Monday.AddDays(1), []) };

        var text = ScheduleText.ForWeek(Monday, days);

        Assert.StartsWith("Week of December 28, 2026\n\nMonday, December 28\n", text);
        Assert.EndsWith("\nTuesday, December 29\nNot planned yet.\n", text);
    }

    [Fact]
    public void LineBreaksInAValueCannotAddLines()
    {
        var day = new ShareDay(Monday,
        [
            new ShareCrew("Crew\n1", [new ShareStop(1, "A\r\nB", "1 Elm\tSt", 30, "line one\nline two\n\nMONDAY")])
        ]);

        var text = ScheduleText.ForDay(day);

        Assert.Equal(
            "Monday, December 28\n\nCrew 1\n1. A B, 1 Elm St (30 min) - line one line two MONDAY\n",
            text);
    }

    [Fact]
    public void SymbolsAreKeptAsTheyAreInTheText()
    {
        var day = new ShareDay(Monday, [new ShareCrew("Crew 1", [new ShareStop(1, "Smith & Sons <b>", "5 \"Main\" St", 30, "a > b")])]);

        var text = ScheduleText.ForDay(day);

        Assert.Contains("Smith & Sons <b>, 5 \"Main\" St (30 min) - a > b", text);
    }

    [Fact]
    public void Links_EncodeEverySymbolSoNothingEndsAFieldEarly()
    {
        const string body = "Smith & Sons <b> \"x\"\n#1 ?a=b&subject=evil";

        var sms = ScheduleLinks.Text(body);
        var mail = ScheduleLinks.Email("Schedule & more", body);

        Assert.StartsWith("sms:?&body=", sms);
        Assert.Equal(1, sms.Count(c => c == '&'));
        Assert.DoesNotContain("<", sms + mail);
        Assert.DoesNotContain("\"", sms + mail);
        Assert.DoesNotContain("\n", sms + mail);
        Assert.StartsWith("mailto:?subject=Schedule%20%26%20more&body=", mail);
        Assert.Equal(1, mail.Count(c => c == '&')); // only the one between subject and body
        Assert.Equal(body, Uri.UnescapeDataString(mail[(mail.IndexOf("&body=", StringComparison.Ordinal) + 6)..]));
    }

    [Fact]
    public void Subjects_NameTheDayOrWeek()
    {
        Assert.Equal("Schedule for Monday, December 28, 2026", ScheduleText.DaySubject(Monday));
        Assert.Equal("Schedule for the week of December 28, 2026", ScheduleText.WeekSubject(Monday));
    }
}
