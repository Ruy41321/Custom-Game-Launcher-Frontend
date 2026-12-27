using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLauncher.Core.Localization;

namespace GameLauncher.UI.ViewModels;

/// <summary>One kind of game, as something that can be switched on.</summary>
public sealed partial class TagOptionViewModel(string tag, string name, Action changed)
    : ViewModelBase
{
    [ObservableProperty]
    private bool _isSelected;

    /// <summary>False once the list is full and this one is not on it.</summary>
    [ObservableProperty]
    private bool _isEnabled = true;

    public string Tag { get; } = tag;

    public string Name { get; } = name;

    partial void OnIsSelectedChanged(bool value) => changed();
}

/// <summary>
/// Choosing kinds of game: to look for in Explore and in the library, to give to a product in the
/// dashboard. The words come from whoever owns the list and only their translation is here.
/// </summary>
public sealed partial class TagPickerViewModel : ViewModelBase
{
    private readonly ILocalizationService _localization;

    private bool _isSilent;

    public TagPickerViewModel(ILocalizationService localization)
    {
        _localization = localization;
        localization.LanguageChanged += (_, _) =>
            Rebuild([.. Options.Select(option => option.Tag)], Selected);
    }

    /// <summary>Somebody switched one on or off. Not raised for what the page does by itself.</summary>
    public event EventHandler? Changed;

    /// <summary>In the order of their names, which is how somebody looks for one.</summary>
    public ObservableCollection<TagOptionViewModel> Options { get; } = [];

    /// <summary>How many can be on at once. Zero for as many as there are.</summary>
    public int Maximum { get; private set; }

    public IReadOnlyList<string> Selected =>
        [.. Options.Where(option => option.IsSelected).Select(option => option.Tag)];

    public int Count => Options.Count(option => option.IsSelected);

    public bool HasOptions => Options.Count > 0;

    public bool HasSelected => Count > 0;

    /// <summary>On the button that opens the list, so that a filter in force is not a surprise.</summary>
    public string Label => HasSelected
        ? _localization.Translate("Tags.LabelCount", Count)
        : _localization.Translate("Tags.Label");

    public string LimitText => _localization.Translate("Tags.Limit", Count, Maximum);

    /// <summary>The name of a tag, or the tag made readable where this launcher has no word for it.</summary>
    public static string NameOf(ILocalizationService localization, string tag)
    {
        string key = "Tag." + tag;
        string name = localization.Translate(key);
        if (name != ResourceManagerLocalizationService.FormatMissingKey(key) || tag.Length == 0)
        {
            return name;
        }

        string words = tag.Replace('-', ' ');
        return char.ToUpperInvariant(words[0]) + words[1..];
    }

    /// <summary>What there is to choose from. What was chosen stays chosen if it is still there.</summary>
    public void Offer(IReadOnlyList<string> tags, int maximum = 0)
    {
        Maximum = maximum;
        if (!tags.ToHashSet(StringComparer.Ordinal).SetEquals(Options.Select(option => option.Tag)))
        {
            Rebuild(tags, Selected);
        }
        else
        {
            RaiseDerived();
        }
    }

    /// <summary>
    /// Shows a list that was chosen before. A tag no longer offered is kept among the choices, or
    /// saving something else about the game would quietly take it away.
    /// </summary>
    public void Select(IReadOnlyList<string> tags) =>
        Rebuild([.. Options.Select(option => option.Tag).Union(tags, StringComparer.Ordinal)], tags);

    /// <summary>Everything off, as when somebody presses it.</summary>
    [RelayCommand]
    public void Clear()
    {
        if (!HasSelected)
        {
            return;
        }

        Rebuild([.. Options.Select(option => option.Tag)], []);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Rebuild(IReadOnlyList<string> tags, IReadOnlyList<string> selected)
    {
        StringComparer byName = StringComparer.Create(_localization.CurrentCulture, ignoreCase: true);

        _isSilent = true;
        Options.Clear();
        foreach (TagOptionViewModel option in tags
            .Select(tag => new TagOptionViewModel(tag, NameOf(_localization, tag), OnToggled))
            .OrderBy(option => option.Name, byName))
        {
            option.IsSelected = selected.Contains(option.Tag, StringComparer.Ordinal);
            Options.Add(option);
        }

        _isSilent = false;
        RaiseDerived();
    }

    private void OnToggled()
    {
        if (_isSilent)
        {
            return;
        }

        RaiseDerived();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void RaiseDerived()
    {
        bool isFull = Maximum > 0 && Count >= Maximum;
        foreach (TagOptionViewModel option in Options)
        {
            option.IsEnabled = option.IsSelected || !isFull;
        }

        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(Count));
        OnPropertyChanged(nameof(HasOptions));
        OnPropertyChanged(nameof(HasSelected));
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(LimitText));
    }
}
