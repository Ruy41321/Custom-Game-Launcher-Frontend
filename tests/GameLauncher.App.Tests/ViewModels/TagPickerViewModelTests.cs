using GameLauncher.Core.Localization;
using GameLauncher.UI.ViewModels;

namespace GameLauncher.App.Tests.ViewModels;

public sealed class TagPickerViewModelTests
{
    private readonly ResourceManagerLocalizationService _localization = new("en");

    private TagPickerViewModel Offering(int maximum, params string[] tags)
    {
        TagPickerViewModel picker = new(_localization);
        picker.Offer(tags, maximum);
        return picker;
    }

    private static TagOptionViewModel Option(TagPickerViewModel picker, string tag) =>
        picker.Options.Single(option => option.Tag == tag);

    /// <summary>
    /// The names come from this launcher and the tags from the server, which may be newer: one
    /// without a name here is shown as itself and not as a missing key.
    /// </summary>
    [Fact]
    public void TagsAreNamedInTheLanguageAndSortedByName()
    {
        TagPickerViewModel picker = Offering(10, "strategy", "action", "deck-building");
        Assert.Equal("Action,Deck building,Strategy", Names(picker));

        picker.Options[0].IsSelected = true;
        Assert.True(_localization.TrySetLanguage("it"));

        Assert.Equal("Azione,Deck building,Strategia", Names(picker));
        Assert.Equal("action", Assert.Single(picker.Selected));
    }

    private static string Names(TagPickerViewModel picker) =>
        string.Join(',', picker.Options.Select(option => option.Name));

    [Fact]
    public void AFullListTakesNoMoreUntilOneIsTakenAway()
    {
        TagPickerViewModel picker = Offering(2, "action", "puzzle", "strategy");

        Option(picker, "action").IsSelected = true;
        Assert.True(Option(picker, "strategy").IsEnabled);
        Option(picker, "puzzle").IsSelected = true;

        Assert.False(Option(picker, "strategy").IsEnabled);
        Assert.True(Option(picker, "action").IsEnabled);

        Option(picker, "action").IsSelected = false;
        Assert.True(Option(picker, "strategy").IsEnabled);
    }

    /// <summary>Or saving something else about the game would take away what the page cannot show.</summary>
    [Fact]
    public void ATagTheServerNoLongerOffersStaysOnAGameThatHasIt()
    {
        TagPickerViewModel picker = Offering(10, "action");

        picker.Select(["retired", "action"]);

        Assert.Equal(2, picker.Count);
        Assert.Contains("retired", picker.Selected);
    }

    [Fact]
    public void OnlyWhatSomebodyPressesIsAChange()
    {
        TagPickerViewModel picker = new(_localization);
        int changes = 0;
        picker.Changed += (_, _) => changes++;

        picker.Offer(["action", "puzzle"], 10);
        picker.Select(["action"]);
        Assert.Equal(0, changes);

        Option(picker, "puzzle").IsSelected = true;
        Assert.Equal(1, changes);

        picker.ClearCommand.Execute(null);
        Assert.Equal(2, changes);
        Assert.False(picker.HasSelected);
    }
}
