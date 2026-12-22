using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;

namespace GameLauncher.Mobile.Views;

/// <summary>
/// The frame around every page. The code here is what XAML cannot say: the room the keyboard
/// takes.
/// </summary>
public partial class MobileShell : UserControl
{
    private TopLevel? _topLevel;

    public MobileShell() => InitializeComponent();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        _topLevel = TopLevel.GetTopLevel(this);
        if (_topLevel is null)
        {
            return;
        }

        if (_topLevel.InputPane is { } keyboard)
        {
            keyboard.StateChanged += OnKeyboardChanged;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_topLevel is { } topLevel)
        {
            if (topLevel.InputPane is { } keyboard)
            {
                keyboard.StateChanged -= OnKeyboardChanged;
            }
        }

        _topLevel = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnKeyboardChanged(object? sender, InputPaneStateEventArgs e)
    {
        bool open = e.NewState == InputPaneState.Open;
        double covered = 0;
        if (open && _topLevel is { } topLevel)
        {
            // The page already ends above the system's own bar.
            double bottom = topLevel.ClientSize.Height
                - (topLevel.InsetsManager?.SafeAreaPadding.Bottom ?? 0);
            covered = Math.Max(0, bottom - e.EndRect.Top);
        }

        Margin = new Thickness(0, 0, 0, covered);
    }
}
