using System.Globalization;
using System.Reflection;
using GameLauncher.Core.Configuration;
using GameLauncher.Core.Localization;

namespace GameLauncher.Core.Legal;

public enum LegalDocumentKind
{
    PrivacyPolicy,
    LicenseAgreement,
}

/// <summary>
/// The privacy policy and the licence agreement, as Markdown. They are inside the binary because
/// they have to be readable before an account exists and while the server cannot be reached.
/// </summary>
public static class LegalDocuments
{
    private const string DefaultLanguage = "en";

    /// <summary>
    /// The document in the language in use, with the names a fork configured. What a fork left out
    /// is said in words: a policy with a hole in it reads as a broken page.
    /// </summary>
    public static string Read(
        LegalDocumentKind kind, LauncherConfiguration configuration, ILocalizationService localization)
    {
        LegalConfiguration legal = configuration.Legal;

        string providers = string.IsNullOrWhiteSpace(legal.Providers)
            ? localization.Translate("Legal.ProvidersUnnamed")
            : localization.Translate("Legal.Providers", legal.Providers);

        return Template(kind, localization.CurrentCulture)
            .Replace("{app}", configuration.AppName, StringComparison.Ordinal)
            .Replace("{operator}", Named(legal.Operator, "Legal.OperatorUnnamed"), StringComparison.Ordinal)
            .Replace("{contact}", Named(legal.Contact, "Legal.ContactUnnamed"), StringComparison.Ordinal)
            .Replace("{providers}", providers, StringComparison.Ordinal);

        string Named(string? configured, string fallbackKey) =>
            string.IsNullOrWhiteSpace(configured) ? localization.Translate(fallbackKey) : configured;
    }

    private static string Template(LegalDocumentKind kind, CultureInfo culture)
    {
        string name = kind == LegalDocumentKind.PrivacyPolicy ? "privacy" : "license";
        Assembly assembly = typeof(LegalDocuments).Assembly;

        using Stream stream =
            assembly.GetManifestResourceStream($"Legal.{name}-{culture.TwoLetterISOLanguageName}")
            ?? assembly.GetManifestResourceStream($"Legal.{name}-{DefaultLanguage}")
            ?? throw new InvalidOperationException($"The document '{name}' is not in this build.");

        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }
}
