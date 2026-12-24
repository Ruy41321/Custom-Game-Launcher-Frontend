using GameLauncher.Core.Configuration;
using GameLauncher.Core.Legal;
using GameLauncher.Core.Localization;
using GameLauncher.Core.Text;

namespace GameLauncher.Core.Tests.Legal;

public sealed class LegalDocumentsTests
{
    private static readonly LauncherConfiguration Configured = new()
    {
        AppName = "Test Launcher",
        Legal = new LegalConfiguration
        {
            Operator = "Example Studio",
            Contact = "privacy@example.com",
            Providers = "Example Hosting",
        },
    };

    public static TheoryData<LegalDocumentKind, string> Every()
    {
        TheoryData<LegalDocumentKind, string> all = [];
        foreach (LegalDocumentKind kind in Enum.GetValues<LegalDocumentKind>())
        {
            foreach (string language in new[] { "en", "it", "fr" })
            {
                all.Add(kind, language);
            }
        }

        return all;
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void EveryLanguageNamesWhoAnswersForTheLauncher(LegalDocumentKind kind, string language)
    {
        string text = LegalDocuments.Read(
            kind, Configured, new ResourceManagerLocalizationService(language));

        Assert.Contains("Test Launcher", text, StringComparison.Ordinal);
        Assert.Contains("Example Studio", text, StringComparison.Ordinal);
        Assert.Contains("privacy@example.com", text, StringComparison.Ordinal);
        Assert.Equal(
            kind == LegalDocumentKind.PrivacyPolicy,
            text.Contains("Example Hosting", StringComparison.Ordinal));
        Assert.DoesNotContain('{', text);
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void WhatAForkLeftOutIsSaidInWords(LegalDocumentKind kind, string language)
    {
        string text = LegalDocuments.Read(
            kind, new LauncherConfiguration(), new ResourceManagerLocalizationService(language));

        Assert.DoesNotContain('{', text);
        Assert.DoesNotContain('!', text);
    }

    // A section added to one language and forgotten in another is a promise only some people read.
    [Theory]
    [MemberData(nameof(Every))]
    public void EveryLanguageHasTheSameShape(LegalDocumentKind kind, string language) =>
        Assert.Equal(Shape(kind, "en"), Shape(kind, language));

    private static IEnumerable<MarkdownBlockKind> Shape(LegalDocumentKind kind, string language) =>
        MarkdownParser.Parse(LegalDocuments.Read(
                kind, Configured, new ResourceManagerLocalizationService(language)))
            .Select(block => block.Kind);
}
