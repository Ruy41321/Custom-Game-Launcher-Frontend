using System.Text;
using GameLauncher.DevTool;
using GameLauncher.DevTool.Cli;
using GameLauncher.DevTool.Credentials;

// Titles and notes are in any language, and a Windows console starts in one code page.
Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

using CancellationTokenSource cancellation = new();
Console.CancelKeyPress += (_, pressed) =>
{
    // The first time stops cleanly, which leaves an upload that can go on later.
    if (!cancellation.IsCancellationRequested)
    {
        pressed.Cancel = true;
        cancellation.Cancel();
    }
};

CommandLine commandLine = new(
    new SystemConsole(), CredentialStore.ForCurrentUser(), connection => new ToolHost(connection));
return await commandLine.RunAsync(args, cancellation.Token).ConfigureAwait(false);
