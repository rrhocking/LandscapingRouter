namespace LandscapingRouter.Application;

/// <summary>Cleans typed text so it is safe and tidy to keep. It is still HTML-encoded wherever it is shown.</summary>
public static class PlainText
{
    /// <summary>
    /// Removes control characters (tabs, line breaks and the like), trims the ends, and cuts the result to
    /// <paramref name="maxLength"/> characters. Never returns null.
    /// </summary>
    public static string Clean(string? text, int maxLength)
    {
        if (string.IsNullOrEmpty(text))
            return "";

        var cleaned = new string(text.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return cleaned.Length > maxLength ? cleaned[..maxLength].TrimEnd() : cleaned;
    }
}
