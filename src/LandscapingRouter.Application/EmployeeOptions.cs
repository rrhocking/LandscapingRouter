namespace LandscapingRouter.Application;

/// <summary>
/// Settings for the Employees page, read from the "Employees" section of the configuration. In Azure they are
/// application settings (Employees__EditPassphrase and Employees__ContactMessage). Neither value is ever stored
/// in the repository: the passphrase is a secret, and the message holds a phone number.
/// </summary>
public sealed class EmployeeOptions
{
    /// <summary>The passphrase that unlocks editing. When it is missing or blank, editing stays locked for everyone.</summary>
    public string? EditPassphrase { get; set; }

    /// <summary>Shown to anyone who clicks Edit, for example how to ask for a demo.</summary>
    public string? ContactMessage { get; set; }

    public const string DefaultContactMessage = "Editing is locked. Enter the edit passphrase to make changes.";

    public string ContactMessageOrDefault =>
        string.IsNullOrWhiteSpace(ContactMessage) ? DefaultContactMessage : ContactMessage.Trim();
}
