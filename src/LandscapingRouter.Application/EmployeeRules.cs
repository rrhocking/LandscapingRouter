using System.Globalization;
using LandscapingRouter.Domain;

namespace LandscapingRouter.Application;

/// <summary>One window of availability, as typed on the form: a day and two "HH:mm" times.</summary>
public sealed class AvailabilityForm
{
    public DayOfWeek Day { get; set; } = DayOfWeek.Monday;
    public string Start { get; set; } = "07:00";
    public string End { get; set; } = "15:30";
}

/// <summary>What was typed on the edit form. Nothing here is trusted until <see cref="EmployeeRules.Validate"/> has checked it.</summary>
public sealed class EmployeeForm
{
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string JobTitle { get; set; } = JobTitles.Laborer;
    public int? CrewId { get; set; }
    public string Phone { get; set; } = "";
    public string Email { get; set; } = "";
    public string HireDate { get; set; } = "";
    public bool Active { get; set; } = true;
    public string Notes { get; set; } = "";
    public List<AvailabilityForm> Windows { get; set; } = [];

    public static EmployeeForm From(Employee employee) => new()
    {
        FirstName = employee.FirstName,
        LastName = employee.LastName,
        JobTitle = employee.JobTitle,
        CrewId = employee.CrewId,
        Phone = employee.Phone ?? "",
        Email = employee.Email ?? "",
        HireDate = employee.HireDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        Active = employee.Active,
        Notes = employee.Notes ?? "",
        Windows = employee.Availability
            .OrderBy(w => EmployeeRules.DayOrder(w.Day)).ThenBy(w => w.Start)
            .Select(w => new AvailabilityForm
            {
                Day = w.Day,
                Start = w.Start.ToString("HH:mm", CultureInfo.InvariantCulture),
                End = w.End.ToString("HH:mm", CultureInfo.InvariantCulture)
            })
            .ToList()
    };
}

public sealed record AvailabilityWindow(DayOfWeek Day, TimeOnly Start, TimeOnly End);

/// <summary>The checked, cleaned values that are safe to save.</summary>
public sealed record EmployeeUpdate(
    string FirstName,
    string LastName,
    string JobTitle,
    string? Phone,
    string? Email,
    DateOnly HireDate,
    bool Active,
    string? Notes,
    int? CrewId,
    IReadOnlyList<AvailabilityWindow> Windows);

public sealed record EmployeeValidation(EmployeeUpdate? Update, IReadOnlyList<string> Errors)
{
    public bool IsValid => Update is not null;
}

/// <summary>
/// The rules for saving an employee. Everything typed on the page comes through here first, on the server, whatever the
/// browser boxes allowed. Pure logic, so it is unit tested.
/// </summary>
public static class EmployeeRules
{
    public const int MaxNameLength = 50;
    public const int MaxPhoneLength = 30;
    public const int MaxEmailLength = 100;
    public const int MaxNotesLength = 200;
    public const int MaxWindows = 14;

    private const string PhoneCharacters = "0123456789 +-().";
    private static readonly DateOnly EarliestHireDate = new(1990, 1, 1);
    private static readonly string[] TimeFormats = ["HH:mm", "HH:mm:ss"];

    /// <summary>Monday first, Sunday last, which is how people read a week.</summary>
    public static int DayOrder(DayOfWeek day) => day == DayOfWeek.Sunday ? 7 : (int)day;

    public static EmployeeValidation Validate(EmployeeForm form, IReadOnlyCollection<int> crewIds, DateOnly today)
    {
        var errors = new List<string>();

        var firstName = PlainText.Clean(form.FirstName, MaxNameLength + 1);
        var lastName = PlainText.Clean(form.LastName, MaxNameLength + 1);
        if (firstName.Length == 0) errors.Add("First name is required.");
        else if (firstName.Length > MaxNameLength) errors.Add($"First name can be at most {MaxNameLength} characters.");
        if (lastName.Length == 0) errors.Add("Last name is required.");
        else if (lastName.Length > MaxNameLength) errors.Add($"Last name can be at most {MaxNameLength} characters.");

        if (!JobTitles.All.Contains(form.JobTitle))
            errors.Add("Pick a job title from the list.");

        var phone = PlainText.Clean(form.Phone, MaxPhoneLength + 1);
        if (phone.Length > MaxPhoneLength || phone.Any(c => !PhoneCharacters.Contains(c)))
            errors.Add("Phone can only have digits, spaces and + - ( ) . and be at most 30 characters.");

        var email = PlainText.Clean(form.Email, MaxEmailLength + 1);
        if (email.Length > 0 && !LooksLikeEmail(email))
            errors.Add("Email must look like name@example.com and be at most 100 characters.");

        DateOnly hireDate = default;
        if (!DateOnly.TryParseExact(form.HireDate?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out hireDate)
            || hireDate < EarliestHireDate || hireDate > today)
            errors.Add($"Hire date must be a date from {EarliestHireDate:yyyy-MM-dd} up to today.");

        if (form.CrewId is { } crewId && !crewIds.Contains(crewId))
            errors.Add("Pick a crew from the list, or none.");

        var windows = ValidateWindows(form.Windows, errors);

        if (errors.Count > 0)
            return new EmployeeValidation(null, errors);

        return new EmployeeValidation(
            new EmployeeUpdate(
                firstName, lastName, form.JobTitle,
                phone.Length == 0 ? null : phone,
                email.Length == 0 ? null : email,
                hireDate, form.Active,
                PlainText.Clean(form.Notes, MaxNotesLength) is { Length: > 0 } notes ? notes : null,
                form.CrewId,
                windows),
            errors);
    }

    private static List<AvailabilityWindow> ValidateWindows(List<AvailabilityForm> forms, List<string> errors)
    {
        var windows = new List<AvailabilityWindow>();

        if (forms.Count > MaxWindows)
        {
            errors.Add($"At most {MaxWindows} availability windows are allowed.");
            return windows;
        }

        foreach (var form in forms)
        {
            var day = form.Day.ToString();
            if (!Enum.IsDefined(form.Day)
                || !TimeOnly.TryParseExact(form.Start?.Trim(), TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
                || !TimeOnly.TryParseExact(form.End?.Trim(), TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var end))
            {
                errors.Add($"{day}: enter a start and an end time.");
                continue;
            }

            if (start >= end)
            {
                errors.Add($"{day}: the end time must be after the start time.");
                continue;
            }

            windows.Add(new AvailabilityWindow(form.Day, start, end));
        }

        // Two windows on one day may not overlap (they may touch, such as 7-12 and 12-15).
        foreach (var dayGroup in windows.GroupBy(w => w.Day))
        {
            var ordered = dayGroup.OrderBy(w => w.Start).ToList();
            for (var i = 1; i < ordered.Count; i++)
            {
                if (ordered[i].Start < ordered[i - 1].End)
                {
                    errors.Add($"{dayGroup.Key}: two windows overlap.");
                    break;
                }
            }
        }

        return windows.OrderBy(w => DayOrder(w.Day)).ThenBy(w => w.Start).ToList();
    }

    // Deliberately simple: one @, something on each side, a dot in the domain, no spaces. Real checking is sending a message.
    private static bool LooksLikeEmail(string email)
    {
        if (email.Length > MaxEmailLength || email.Any(char.IsWhiteSpace))
            return false;

        var at = email.IndexOf('@');
        if (at <= 0 || at != email.LastIndexOf('@') || at == email.Length - 1)
            return false;

        var domain = email[(at + 1)..];
        return domain.Contains('.') && !domain.StartsWith('.') && !domain.EndsWith('.');
    }
}
