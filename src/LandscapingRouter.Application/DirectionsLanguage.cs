namespace LandscapingRouter.Application;

/// <summary>Which language the written turn-by-turn directions are shown in. A fixed list: nothing typed is ever sent to the routing service.</summary>
public enum DirectionsLanguage
{
    English,
    Spanish,
    Both
}

public static class DirectionsLanguages
{
    public static bool NeedsSpanish(this DirectionsLanguage language) => language is DirectionsLanguage.Spanish or DirectionsLanguage.Both;

    /// <summary>Reads the value a page control sends back. Anything that is not exactly one of the three choices becomes English.</summary>
    public static DirectionsLanguage Parse(string? text) =>
        Enum.TryParse<DirectionsLanguage>(text, ignoreCase: false, out var language) && Enum.IsDefined(language)
            ? language
            : DirectionsLanguage.English;

    public static string Label(DirectionsLanguage language) => language switch
    {
        DirectionsLanguage.Spanish => "Espa\u00f1ol",
        DirectionsLanguage.Both => "English and Espa\u00f1ol",
        _ => "English"
    };
}
