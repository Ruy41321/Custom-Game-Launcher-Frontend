using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using GameLauncher.Core.Localization;
using GameLauncher.Core.Models;
using GameLauncher.UI.Controls;
using GameLauncher.UI.Services;

namespace GameLauncher.Views.Tests;

public sealed class SharedControlTests
{
    // A fork may configure any colour, and the launcher's own words have to survive it.
    [Theory]
    [InlineData("#7C5CFF")]
    [InlineData("#FBC614")]
    [InlineData("#DE2F2A")]
    [InlineData("#000000")]
    [InlineData("#FFFFFF")]
    [InlineData("#808080")]
    public void WhateverTheAccentTheWritingCanBeRead(string configured)
    {
        AccentPalette palette = AccentPalette.From(Color.Parse(configured));

        Assert.True(AccentPalette.Contrast(palette.OnAccent, palette.Accent) >= 4.5);
        Assert.True(AccentPalette.Contrast(palette.OnDarkPage, Color.Parse("#0F0D0F")) >= 4.5);
        Assert.True(AccentPalette.Contrast(palette.OnLightPage, Color.Parse("#F6F3F4")) >= 4.5);
    }

    [Theory]
    [InlineData(145, 145, 14, 1)]
    [InlineData(350, 145, 14, 2)]
    [InlineData(990, 210, 20, 4)]
    [InlineData(100, 145, 14, 1)]
    [InlineData(double.PositiveInfinity, 145, 14, 1)]
    public void AsManyColumnsAsFit(double width, double minimum, double spacing, int expected) =>
        Assert.Equal(expected, CardGrid.ColumnsFor(width, minimum, spacing));

    [Fact]
    public void ALongBulletWrapsInsteadOfLeavingThePage() =>
        AvaloniaFixture.Run(() =>
        {
            MarkdownPresenter page = new() { Markdown = "- " + string.Join(' ', Enumerable.Repeat("word", 80)) };

            page.Measure(new Size(300, double.PositiveInfinity));
            page.Arrange(new Rect(page.DesiredSize));

            Control text = ((Panel)page.Children[0]).Children[1];
            Assert.True(text.Bounds.Right <= 300);
            Assert.True(text.Bounds.Height > 60);
        });

    [Fact]
    public void ARowIsFilledToItsEnd() =>
        AvaloniaFixture.Run(() =>
        {
            CardGrid grid = new() { MinItemWidth = 100, Spacing = 10, RowSpacing = 20 };
            for (int at = 0; at < 4; at++)
            {
                grid.Children.Add(new Border { Height = 50 });
            }

            grid.Measure(new Size(340, double.PositiveInfinity));
            grid.Arrange(new Rect(grid.DesiredSize));

            Assert.Equal(120, grid.DesiredSize.Height);
            Assert.Equal(340, grid.Children[2].Bounds.Right, 3);
            Assert.Equal(70, grid.Children[3].Bounds.Top);
        });

    [Fact]
    public void APictureIsCroppedAndNeverStretched()
    {
        Rect wide = GameArt.Crop(new Size(200, 100), new Size(50, 50));
        Assert.Equal(new Rect(50, 0, 100, 100), wide);
        Assert.Equal(default, GameArt.Crop(new Size(0, 0), new Size(50, 50)));
    }

    // Pinned, because a different number is a different picture for the same game.
    [Fact]
    public void AGameKeepsItsBackdrop()
    {
        Assert.Equal(2166136261, GameArt.NumberOf(null));
        Assert.Equal(3826002220, GameArt.NumberOf("a"));
        Assert.NotEqual(GameArt.NumberOf("Fondale"), GameArt.NumberOf("Notturno"));
    }

    [Fact]
    public void ALabelNamesItsValue() =>
        AvaloniaFixture.Run(() =>
        {
            EnumLabel fromEnum = new() { Group = "Visibility", Value = GameVisibility.Draft };
            EnumLabel fromText = new() { Group = "Settings.Theme", Value = "dark" };

            Assert.Equal("Draft", fromEnum.Text);
            Assert.Equal("Dark", fromText.Text);
        });

    // The keys are composed, so nothing else notices that one of them is not there.
    [Theory]
    [InlineData("en")]
    [InlineData("it")]
    [InlineData("fr")]
    public void EveryValueALabelCanBeGivenHasAName(string language)
    {
        ResourceManagerLocalizationService words = new(language);
        IEnumerable<string> keys =
        [
            .. Enum.GetNames<GameVisibility>().Select(name => "Visibility." + name),
            .. Enum.GetNames<BuildStage>().Select(name => "Stage." + name),
            .. Enum.GetNames<GamePlatform>().Select(name => "Platform." + name),
            .. Enum.GetNames<MediaKind>().Select(name => "Publish.Kind." + name),
            "Settings.Theme.Dark", "Settings.Theme.Light", "Settings.Theme.System",
        ];

        Assert.DoesNotContain(keys, key => words.Translate(key).Contains(key, StringComparison.Ordinal));
    }
}
