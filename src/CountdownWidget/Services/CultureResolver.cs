using System.Globalization;

namespace CountdownWidget.Services;

/// <summary>Maps the system culture to one of the supported cultures: en-GB, nb-NO, sv-SE or pl-PL.</summary>
public static class CultureResolver
{
    public static CultureInfo Resolve(CultureInfo systemCulture) =>
        systemCulture.TwoLetterISOLanguageName switch
        {
            "nb" or "no" => CultureInfo.GetCultureInfo("nb-NO"),
            "sv" => CultureInfo.GetCultureInfo("sv-SE"),
            "pl" => CultureInfo.GetCultureInfo("pl-PL"),
            _ => CultureInfo.GetCultureInfo("en-GB"),
        };
}
