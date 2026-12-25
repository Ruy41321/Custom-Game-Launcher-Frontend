using GameLauncher.Core.Publishing;
using GameLauncher.DevTool.Operations;

namespace GameLauncher.DevTool.Cli;

/// <summary>One line that is written over, on stderr so that stdout stays the answer.</summary>
internal sealed class ProgressLine(TextWriter output) : IProgress<PublishProgress>
{
    private readonly Lock _lock = new();
    private string _shown = string.Empty;

    public static string Text(PublishProgress progress) => progress.Phase switch
    {
        PublishPhase.Packaging => $"Reading files: {progress.FilesHashed} of {progress.TotalFiles}",
        PublishPhase.Negotiating => "Asking the server what it already has",
        PublishPhase.Uploading => FormattableString.Invariant(
            $"Uploading: {progress.Fraction * 100:0}% ({Describe.Size(progress.UploadedBytes)} of {Describe.Size(progress.TotalBytes)})"),
        PublishPhase.Finalizing => "Completing the build",
        _ => "Done",
    };

    public void Report(PublishProgress value)
    {
        lock (_lock)
        {
            string text = Text(value);
            if (text == _shown)
            {
                return;
            }

            output.Write('\r' + text.PadRight(_shown.Length));
            _shown = text;
        }
    }

    public void Finish()
    {
        lock (_lock)
        {
            if (_shown.Length > 0)
            {
                output.Write('\r' + new string(' ', _shown.Length) + '\r');
                _shown = string.Empty;
            }
        }
    }
}
