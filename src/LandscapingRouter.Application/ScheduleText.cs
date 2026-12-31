using System.Globalization;
using System.Text;

namespace LandscapingRouter.Application;

/// <summary>One stop as it is sent to a crew: only what the screen already shows.</summary>
public sealed record ShareStop(int Number, string Name, string Address, int Minutes, string? Notes);

/// <summary>One crew's stops for one day, in route order.</summary>
public sealed record ShareCrew(string Name, IReadOnlyList<ShareStop> Stops);

/// <summary>One day to send. A day with no crews is "not planned yet".</summary>
public sealed record ShareDay(DateOnly Date, IReadOnlyList<ShareCrew> Crews)
{
    public bool IsPlanned => Crews.Any(c => c.Stops.Count > 0);
}

/// <summary>
/// Writes the schedule as plain text for texting, emailing and copying. The text is built only from the values passed
/// in (crew name, stop number, customer name, address, time and notes). Nothing is sent by the server and nothing
/// is looked up here. Line breaks inside a value are turned into spaces so a stored value can never add lines or
/// change how the message is laid out.
/// </summary>
public static class ScheduleText
{
    public static string ForDay(ShareDay day)
    {
        var text = new StringBuilder();
        AppendDay(text, day);
        return text.ToString().TrimEnd() + "\n";
    }

    public static string ForWeek(DateOnly monday, IReadOnlyList<ShareDay> days)
    {
        var text = new StringBuilder();
        text.Append("Week of ").Append(monday.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)).Append('\n');
        foreach (var day in days.OrderBy(d => d.Date))
        {
            text.Append('\n');
            AppendDay(text, day);
        }

        return text.ToString().TrimEnd() + "\n";
    }

    public static string DaySubject(DateOnly date) =>
        "Schedule for " + date.ToString("dddd, MMMM d, yyyy", CultureInfo.InvariantCulture);

    public static string WeekSubject(DateOnly monday) =>
        "Schedule for the week of " + monday.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

    private static void AppendDay(StringBuilder text, ShareDay day)
    {
        text.Append(day.Date.ToString("dddd, MMMM d", CultureInfo.InvariantCulture)).Append('\n');
        if (!day.IsPlanned)
        {
            text.Append("Not planned yet.\n");
            return;
        }

        foreach (var crew in day.Crews.Where(c => c.Stops.Count > 0))
        {
            text.Append('\n').Append(OneLine(crew.Name)).Append('\n');
            foreach (var stop in crew.Stops.OrderBy(s => s.Number))
            {
                text.Append(stop.Number.ToString(CultureInfo.InvariantCulture)).Append(". ")
                    .Append(OneLine(stop.Name)).Append(", ").Append(OneLine(stop.Address))
                    .Append(" (").Append(Duration(stop.Minutes)).Append(')');
                var notes = OneLine(stop.Notes);
                if (notes.Length > 0)
                    text.Append(" - ").Append(notes);
                text.Append('\n');
            }
        }
    }

    private static string Duration(int minutes)
    {
        var hours = minutes / 60;
        var rest = minutes % 60;
        if (hours == 0) return $"{rest} min";
        return rest == 0 ? $"{hours} h" : $"{hours} h {rest} min";
    }

    // Any run of white space, including line breaks and tabs, becomes one space.
    private static string OneLine(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var text = new StringBuilder(value.Length);
        var space = false;
        foreach (var ch in value.Trim())
        {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch))
            {
                space = true;
                continue;
            }

            if (space) text.Append(' ');
            space = false;
            text.Append(ch);
        }

        return text.ToString();
    }
}

/// <summary>
/// Builds the "sms:" and "mailto:" addresses that open the phone's own text or mail app with the schedule typed in.
/// The server sends nothing. Every value is percent-encoded, so symbols such as &amp; # ? or a quote in a customer name
/// or note cannot end the field early or add another one.
/// </summary>
public static class ScheduleLinks
{
    // The "?&body=" form is understood by both iPhone and Android.
    public static string Text(string body) => "sms:?&body=" + Uri.EscapeDataString(body);

    public static string Email(string subject, string body) =>
        "mailto:?subject=" + Uri.EscapeDataString(subject) + "&body=" + Uri.EscapeDataString(body);
}
