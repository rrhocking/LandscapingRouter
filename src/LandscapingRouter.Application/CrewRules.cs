using System.Globalization;
using LandscapingRouter.Domain;

namespace LandscapingRouter.Application;

/// <summary>The only colours a crew can have. The page maps a key to a CSS class, so typed text never reaches a style.</summary>
public sealed record CrewColor(string Key, string Label);

public static class CrewColors
{
    public const string Default = "green";

    public static readonly IReadOnlyList<CrewColor> All =
    [
        new("green", "Green"),
        new("blue", "Blue"),
        new("orange", "Orange"),
        new("purple", "Purple"),
        new("red", "Red")
    ];

    public static bool IsValid(string? key) => All.Any(c => c.Key == key);

    /// <summary>The key if it is on the list, otherwise the default.</summary>
    public static string Normalize(string? key) => IsValid(key) ? key! : Default;
}

/// <summary>What is typed into the crew form. Everything starts as text.</summary>
public sealed class CrewForm
{
    public string Name { get; set; } = "";
    public string Size { get; set; } = "2";
    public string Color { get; set; } = CrewColors.Default;
    public string Notes { get; set; } = "";
}

/// <summary>A crew as shown on the Crews tab.</summary>
public sealed record CrewInfo(int Id, string Name, int Size, string Color, string? Notes);

/// <summary>The checked, cleaned values that are safe to save.</summary>
public sealed record CrewUpdate(string Name, int Size, string Color, string? Notes);

public sealed record CrewValidation(CrewUpdate? Update, IReadOnlyList<string> Errors)
{
    public bool IsValid => Update is not null;
}

public static class CrewRules
{
    public const int MaxCrews = 5;
    public const int MaxNameLength = 40;
    public const int MinSize = 1;
    public const int MaxSize = 10;
    public const int MaxNotesLength = 200;

    /// <param name="otherNames">The names of the other crews, so two crews cannot share a name.</param>
    public static CrewValidation Validate(CrewForm form, IEnumerable<string> otherNames)
    {
        var errors = new List<string>();

        var name = PlainText.Clean(form.Name, MaxNameLength + 1);
        if (name.Length == 0)
            errors.Add("Crew name is required.");
        else if (name.Length > MaxNameLength)
            errors.Add($"Crew name can be at most {MaxNameLength} characters.");
        else if (otherNames.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
            errors.Add("Another crew already has that name.");

        var size = 0;
        var sizeText = (form.Size ?? "").Trim();
        if (!int.TryParse(sizeText, NumberStyles.None, CultureInfo.InvariantCulture, out size)
            || size < MinSize || size > MaxSize)
            errors.Add($"Crew size must be a whole number from {MinSize} to {MaxSize}.");

        if (!CrewColors.IsValid(form.Color))
            errors.Add("Pick a color from the list.");

        var notes = PlainText.Clean(form.Notes, MaxNotesLength);

        if (errors.Count > 0)
            return new CrewValidation(null, errors);

        return new CrewValidation(
            new CrewUpdate(name, size, form.Color, notes.Length == 0 ? null : notes),
            errors);
    }
}

/// <summary>One employee on one crew on one day.</summary>
public sealed record AssignmentEntry(DateOnly Date, int EmployeeId, int CrewId);

public sealed record AssignmentValidation(IReadOnlyList<AssignmentEntry>? Entries, IReadOnlyList<string> Errors)
{
    public bool IsValid => Entries is not null;
}

public static class WeekRules
{
    /// <summary>A ceiling on one save, so a crafted request cannot be huge. Real weeks need a few hundred at most.</summary>
    public const int MaxEntries = 2000;

    public static DateOnly MondayOf(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

    public static AssignmentValidation Validate(
        DateOnly weekStart,
        IReadOnlyList<AssignmentEntry> entries,
        IReadOnlySet<int> employeeIds,
        IReadOnlySet<int> crewIds)
    {
        var errors = new List<string>();

        if (weekStart.DayOfWeek != DayOfWeek.Monday)
            errors.Add("A week must start on a Monday.");

        if (entries.Count > MaxEntries)
        {
            errors.Add("Too many assignments in one save.");
            return new AssignmentValidation(null, errors);
        }

        var weekEnd = weekStart.AddDays(6);
        if (entries.Any(e => e.Date < weekStart || e.Date > weekEnd))
            errors.Add("Every assignment must be on a day in the chosen week.");

        if (entries.Any(e => !employeeIds.Contains(e.EmployeeId)))
            errors.Add("An assignment names an employee who does not exist or is not active.");

        if (entries.Any(e => !crewIds.Contains(e.CrewId)))
            errors.Add("An assignment names a crew that does not exist.");

        if (entries.GroupBy(e => (e.Date, e.EmployeeId)).Any(g => g.Count() > 1))
            errors.Add("An employee can be on only one crew each day.");

        if (errors.Count > 0)
            return new AssignmentValidation(null, errors);

        return new AssignmentValidation(
            entries.OrderBy(e => e.Date).ThenBy(e => e.CrewId).ThenBy(e => e.EmployeeId).ToList(),
            errors);
    }
}
