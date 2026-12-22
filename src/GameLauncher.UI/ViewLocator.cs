using Avalonia.Controls;
using Avalonia.Controls.Templates;
using GameLauncher.UI.ViewModels;

namespace GameLauncher.UI;

/// <summary>
/// Maps a view model to its view. Each head derives from this and names its own pairs, because
/// the view models are shared and the views are not: a phone and a window lay the same page out
/// differently. Named rather than found by reflection, which cannot see a view in another
/// assembly and does not survive trimming.
/// </summary>
public abstract class ViewLocator : IDataTemplate
{
    private readonly Dictionary<Type, Func<Control>> _views = [];

    /// <summary>The view models that have a view. Public so a test can hold it to the pages.</summary>
    public IReadOnlyCollection<Type> Mapped => _views.Keys;

    public Control Build(object? param) =>
        param is not null && _views.TryGetValue(param.GetType(), out Func<Control>? create)
            ? create()
            : new TextBlock { Text = $"No view for {param?.GetType().Name ?? "nothing"}." };

    public bool Match(object? data) => data is ViewModelBase;

    protected void Map<TViewModel, TView>()
        where TViewModel : ViewModelBase
        where TView : Control, new() =>
        _views[typeof(TViewModel)] = static () => new TView();
}
