using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLauncher.Core.Configuration;
using GameLauncher.Core.Legal;
using GameLauncher.Core.Localization;

namespace GameLauncher.UI.ViewModels;

/// <summary>The privacy policy or the licence agreement, whichever was asked for last.</summary>
public sealed partial class LegalViewModel : ViewModelBase, IAccountScopedPage
{
    private readonly LauncherConfiguration _configuration;
    private readonly ILocalizationService _localization;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _body = string.Empty;

    private LegalDocumentKind _kind;

    public LegalViewModel(LauncherConfiguration configuration, ILocalizationService localization)
    {
        _configuration = configuration;
        _localization = localization;
        _localization.LanguageChanged += (_, _) => Show(_kind);
    }

    public event EventHandler? BackRequested;

    public void Show(LegalDocumentKind kind)
    {
        _kind = kind;
        Title = _localization.Translate("Legal." + kind);
        Body = LegalDocuments.Read(kind, _configuration, _localization);
    }

    /// <summary>The same words for everybody, so there is nothing of anybody's to forget.</summary>
    public void ResetForAccountChange()
    {
    }

    [RelayCommand]
    private void Back() => BackRequested?.Invoke(this, EventArgs.Empty);
}
