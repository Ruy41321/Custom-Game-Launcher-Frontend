using System.Text.Json;
using GameLauncher.Core.Models;
using GameLauncher.Core.Publishing;
using GameLauncher.DevTool.Credentials;
using GameLauncher.DevTool.Operations;
using GameLauncher.DevTool.Projects;
using GameLauncher.DevTool.Protocol;
using GameLauncher.Infrastructure.Configuration;

namespace GameLauncher.DevTool.Cli;

/// <summary>The command line: reads what was typed, asks when a yes is needed, prints the answer.</summary>
public sealed class CommandLine(
    IToolConsole console, CredentialStore store, Func<ToolConnection, ToolHost> connect)
{
    private static readonly Parameter[] InitParameters =
    [
        new("game", ParameterKind.Text, "The game's slug or id.") { Required = true },
        new("directory", ParameterKind.Path, "The finished build.") { Required = true },
        new("executable", ParameterKind.Text, "What starts the game, relative to it.") { Required = true },
        new("platform", ParameterKind.Text, "windows, linux, macos or android."),
        new("architecture", ParameterKind.Text, "x64 or arm64."),
        new("launch-args", ParameterKind.Text, "Arguments the game is started with."),
    ];

    private static readonly string[] OwnCommands = ["login", "logout", "init", "mcp"];

    public async Task<int> RunAsync(
        IReadOnlyList<string> arguments, CancellationToken cancellationToken = default)
    {
        // Read apart, so that a command that cannot be understood still answers in the form asked.
        bool json = arguments.Contains("--json");
        try
        {
            CommandArguments command = CommandArguments.Parse(arguments, IsFlag);
            return (int)await DispatchAsync(command, json, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            (ExitCode code, string message) = ToolErrors.Explain(exception);
            if (json)
            {
                WriteJson(new { ok = false, error = new { code, message } });
            }
            else
            {
                await console.Messages.WriteLineAsync(message).ConfigureAwait(false);
            }

            return (int)code;
        }
    }

    private static bool? IsFlag(IReadOnlyList<string> words, string name)
    {
        IReadOnlyList<Parameter> parameters = words is ["init"]
            ? InitParameters
            : CommandArguments.FindOperation(words)?.Parameters ?? [];
        return parameters.FirstOrDefault(parameter => parameter.Name == name) is { } known
            ? known.Kind == ParameterKind.Flag
            : null;
    }

    private async Task<ExitCode> DispatchAsync(
        CommandArguments command, bool json, CancellationToken cancellationToken)
    {
        Operation? operation = CommandArguments.FindOperation(command.Words);
        if (command.Has(CommandArguments.Help) || command.Words.Count == 0 || command.Words is ["help"])
        {
            await console.Output.WriteLineAsync(
                operation is null ? HelpText.General() : HelpText.For(operation)).ConfigureAwait(false);
            return ExitCode.Success;
        }

        if (command.Words is [string own] && OwnCommands.Contains(own))
        {
            return own switch
            {
                "login" => await LoginAsync(command, json, cancellationToken).ConfigureAwait(false),
                "logout" => Logout(command, json),
                "init" => Init(command, json),
                _ => await ServeAsync(command, cancellationToken).ConfigureAwait(false),
            };
        }

        if (operation is null)
        {
            throw new ToolException(
                ExitCode.Usage,
                $"There is no command `{string.Join(' ', command.Words)}`. `gldev help` lists them.");
        }

        return await RunOperationAsync(operation, command, json, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ExitCode> RunOperationAsync(
        Operation operation, CommandArguments command, bool json, CancellationToken cancellationToken)
    {
        ToolConnection connection = ToolConnection.Resolve(command.Value(CommandArguments.Server), store);
        using ToolHost host = connect(connection);
        ProgressLine? progress = operation.Slow && !json && console.ShowsProgress
            ? new ProgressLine(console.Messages)
            : null;
        OperationContext context = new(
            host.Services,
            ProjectFile.Load(command.Value(CommandArguments.Config)),
            command.ForOperation(),
            progress);

        if (operation.Plan is not null
            && !command.Has(CommandArguments.Yes)
            && await operation.Plan(context, cancellationToken).ConfigureAwait(false) is { } plan
            && !Confirm(plan, json))
        {
            return ExitCode.ConfirmationRequired;
        }

        OperationResult result;
        try
        {
            result = await operation.Run(context, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            progress?.Finish();
        }

        if (json)
        {
            WriteJson(new
            {
                ok = result.ExitCode == ExitCode.Success,
                message = result.Text,
                data = result.Data,
            });
        }
        else
        {
            await console.Output.WriteLineAsync(result.Text).ConfigureAwait(false);
        }

        return result.ExitCode;
    }

    private bool Confirm(OperationPlan plan, bool json)
    {
        if (json || !console.Interactive)
        {
            const string howTo = "Nothing was done. Add --yes to go ahead.";
            if (json)
            {
                WriteJson(new
                {
                    ok = false,
                    error = new { code = ExitCode.ConfirmationRequired, message = howTo },
                    plan,
                });
            }
            else
            {
                console.Messages.WriteLine($"{plan}\n{howTo}");
            }

            return false;
        }

        console.Messages.WriteLine(plan);
        console.Messages.Write("Go ahead? [y/N] ");
        if (console.ReadLine()?.Trim().ToLowerInvariant() is "y" or "yes")
        {
            return true;
        }

        console.Messages.WriteLine("Nothing was done.");
        return false;
    }

    // --- the tool's own commands -----------------------------------------------------------

    private async Task<ExitCode> LoginAsync(
        CommandArguments command, bool json, CancellationToken cancellationToken)
    {
        // Without the saved token and the variable: this one is about to be typed.
        string server = ToolConnection.Resolve(command.Value(CommandArguments.Server), store).Server;
        if (console.Interactive)
        {
            await console.Messages.WriteAsync($"Developer token for {server} (not shown): ").ConfigureAwait(false);
        }

        string token = console.ReadSecret()?.Trim() ?? string.Empty;
        if (!token.StartsWith(ToolConnection.TokenPrefix, StringComparison.Ordinal))
        {
            throw new ToolException(
                ExitCode.Usage,
                $"That is not a developer token: one starts with {ToolConnection.TokenPrefix}. Make it "
                + "in the launcher's developer section.");
        }

        using ToolHost host = connect(new ToolConnection(server, token));
        TokenDescription description = await host.Services.Tokens
            .DescribeAsync(cancellationToken).ConfigureAwait(false);

        SavedCredentials saved = store.Load();
        store.Save(saved with
        {
            Server = server,
            Tokens = new Dictionary<string, string>(saved.Tokens) { [server] = token },
        });

        string message = $"Saved the token \"{description.Name}\" of {description.Account.DisplayName}, "
            + $"valid until {description.ExpiresAt:yyyy-MM-dd}. It may: "
            + string.Join(", ", description.Scopes) + ".";
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(ToolConnection.TokenVariable)))
        {
            message += $" {ToolConnection.TokenVariable} is set too, and it comes first.";
        }

        Answer(json, message, description);
        return ExitCode.Success;
    }

    private ExitCode Logout(CommandArguments command, bool json)
    {
        string server = ToolConnection.Resolve(command.Value(CommandArguments.Server), store).Server;
        SavedCredentials saved = store.Load();
        Dictionary<string, string> left = new(saved.Tokens);
        bool removed = left.Remove(server);
        if (removed)
        {
            store.Save(saved with { Tokens = left });
        }

        Answer(
            json,
            removed
                ? $"Forgot the token for {server}. To stop it from working, revoke it in the launcher."
                : $"There was no saved token for {server}.",
            new { server, removed });
        return ExitCode.Success;
    }

    private ExitCode Init(CommandArguments command, bool json)
    {
        string file = Path.GetFullPath(command.Value(CommandArguments.Config) ?? ProjectFile.FileName);
        if (File.Exists(file))
        {
            throw new ToolException(ExitCode.Refused, $"{file} is already there.");
        }

        OperationContext values = new(null!, new ProjectFile(), command.ForOperation());
        ProjectFile project = new()
        {
            Game = values.Required("game"),
            Directory = values.Required("directory").Replace('\\', '/'),
            Executable = values.Required("executable").Replace('\\', '/'),
            Platform = values.Choice<GamePlatform>("platform"),
            Architecture = values.Choice<BuildArchitecture>("architecture"),
            LaunchArgs = values.Text("launch-args"),
        };
        project.Save(file);
        Answer(json, $"Wrote {file}.", project);
        return ExitCode.Success;
    }

    private async Task<ExitCode> ServeAsync(CommandArguments command, CancellationToken cancellationToken)
    {
        ToolConnection connection = ToolConnection.Resolve(command.Value(CommandArguments.Server), store);
        using ToolHost host = connect(connection);
        await ToolServer.RunOverStdioAsync(
            host, command.Value(CommandArguments.Config), cancellationToken).ConfigureAwait(false);
        return ExitCode.Success;
    }

    private void Answer(bool json, string message, object data)
    {
        if (json)
        {
            WriteJson(new { ok = true, message, data });
        }
        else
        {
            console.Output.WriteLine(message);
        }
    }

    private void WriteJson(object value) =>
        console.Output.WriteLine(JsonSerializer.Serialize(value, LauncherJsonSerializer.Options));
}
