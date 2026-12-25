using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using GameLauncher.Core.Models;
using GameLauncher.DevTool.Operations;
using GameLauncher.DevTool.Projects;
using GameLauncher.Infrastructure.Configuration;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace GameLauncher.DevTool.Protocol;

/// <summary>
/// The operations as tools for an AI assistant, over the Model Context Protocol.
///
/// Only the ones the token allows are listed. That is a courtesy, so that an assistant does not
/// plan around something it will be refused: the refusal itself is the server's.
/// </summary>
public sealed class ToolServer
{
    private const string ConfirmationName = "confirmation";
    private const string ConfigName = "config";
    private const string JobName = "job";
    private const string JobTool = "job_status";

    private const string Instructions =
        """
        These tools publish games to a game launcher for the developer you are working with.

        - An upload is always a draft first: players see nothing until version_publish.
        - Anything players notice or that cannot be undone takes two calls. The first changes nothing
          and returns what will happen with a confirmation value. Show that text to the developer,
          wait for their yes, and only then call again with the same arguments and the value. A
          request made before they saw it is not a yes to it.
        - Run check before publish, and tell the developer about every problem it finds. Do not use
          ignore_problems unless they said so after reading it.
        - rollback withdraws a version. PCs go back by themselves; Android phones that already
          updated cannot, and need a new version with a higher versionCode.
        - A long upload returns a job id. Call job_status until it is done.
        - gldev.json holds the game, directory, executable and platform of a project. Pass its path
          as config and leave those arguments out.
        - Never ask for the developer token or put one in a file. If it is missing or lacks a scope,
          the developer makes one in the launcher's developer section and runs `gldev login`.
        """;

    private readonly ToolHost _host;
    private readonly string? _defaultConfig;
    private readonly Confirmations _confirmations;
    private readonly ToolJobs _jobs;
    private readonly TimeSpan _patience;

    public ToolServer(
        ToolHost host,
        string? defaultConfig,
        CancellationToken stopping,
        TimeProvider? clock = null,
        TimeSpan? patience = null)
    {
        _host = host;
        _defaultConfig = defaultConfig;
        _confirmations = new Confirmations(clock ?? TimeProvider.System);
        _jobs = new ToolJobs(stopping);
        _patience = patience ?? ToolJobs.Patience;
    }

    public static async Task RunOverStdioAsync(
        ToolHost host, string? defaultConfig, CancellationToken cancellationToken)
    {
        using CancellationTokenSource stopping =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        ToolServer tools = new(host, defaultConfig, stopping.Token);
        await using StdioServerTransport transport = new("gldev");
        await tools.RunAsync(transport, stopping.Token).ConfigureAwait(false);

        // The assistant is gone, and so is anyone who could be told how an upload ended.
        await stopping.CancelAsync().ConfigureAwait(false);
    }

    public async Task RunAsync(ITransport transport, CancellationToken cancellationToken)
    {
        await using McpServer server = McpServer.Create(transport, new McpServerOptions
        {
            ServerInfo = new Implementation
            {
                Name = "gldev",
                Title = "Game launcher publishing",
                Version = typeof(ToolServer).Assembly.GetName().Version?.ToString(3) ?? "0.0.0",
            },
            ServerInstructions = Instructions,
            Capabilities = new ModelContextProtocol.Protocol.ServerCapabilities { Tools = new ToolsCapability() },
            Handlers = new McpServerHandlers
            {
                ListToolsHandler = async (_, token) => await ListAsync(token).ConfigureAwait(false),
                CallToolHandler = async (request, token) => await CallAsync(
                    request.Params?.Name ?? string.Empty,
                    request.Params?.Arguments ?? new Dictionary<string, JsonElement>(),
                    token).ConfigureAwait(false),
            },
        });
        await server.RunAsync(cancellationToken).ConfigureAwait(false);
    }

    // --- listing ---------------------------------------------------------------------------

    private async Task<ListToolsResult> ListAsync(CancellationToken cancellationToken)
    {
        DeveloperToken token;
        try
        {
            _host.RetryNow();
            token = await _host.Services.Tokens.DescribeAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // An empty list would leave the assistant with nothing to say. What works without a
            // token stays, and status explains what is wrong.
            token = new DeveloperToken { Scopes = [TokenScopes.Read] };
            return new ListToolsResult
            {
                Tools =
                [
                    .. OperationCatalogue.All
                        .Where(operation => operation.Scopes.Count == 0 || operation.Verb == "status")
                        .Select(ToolOf),
                ],
            };
        }

        return new ListToolsResult
        {
            Tools =
            [
                .. OperationCatalogue.All.Where(operation => operation.AllowedBy(token)).Select(ToolOf),
                .. token.Allows(TokenScopes.UploadBuilds) || token.Allows(TokenScopes.Media)
                    ? [JobStatusTool()]
                    : Array.Empty<Tool>(),
            ],
        };
    }

    private static Tool ToolOf(Operation operation)
    {
        JsonObject properties = [];
        JsonArray required = [];
        foreach (Parameter parameter in operation.Parameters.Where(item => !item.CommandLineOnly))
        {
            string name = ArgumentName(parameter);
            JsonObject schema = new()
            {
                ["type"] = parameter.Kind switch
                {
                    ParameterKind.Flag => "boolean",
                    ParameterKind.Number => "integer",
                    ParameterKind.List => "array",
                    _ => "string",
                },
                ["description"] = parameter.Description
                    + (parameter.FromProject ? " Left out when gldev.json has it." : string.Empty),
            };
            if (parameter.Kind == ParameterKind.List)
            {
                schema["items"] = new JsonObject { ["type"] = "string" };
            }

            if (parameter.Choices.Count > 0)
            {
                schema["enum"] = new JsonArray([.. parameter.Choices.Select(choice => (JsonNode)choice!)]);
            }

            properties[name] = schema;
            if (parameter is { Required: true, FromProject: false })
            {
                required.Add(name);
            }
        }

        if (operation.Parameters.Any(parameter => parameter.FromProject))
        {
            properties[ConfigName] = StringSchema(
                "Absolute path of a gldev.json, or of the directory it is in. Relative paths in the "
                + "other arguments start from there.");
        }

        string description = operation.Summary;
        if (operation.Plan is not null)
        {
            properties[ConfirmationName] = StringSchema(
                "Leave it out on the first call. It is the value that call returns, to be sent only "
                + "after the developer has read what will happen and said yes.");
            description += " Takes two calls when players would notice or something would be lost: the "
                + "first changes nothing and returns what will happen. Show it to the developer and get "
                + "their yes before the second.";
        }

        return new Tool
        {
            Name = operation.ToolName,
            Description = description,
            InputSchema = Schema(properties, required),
            Annotations = new ToolAnnotations
            {
                ReadOnlyHint = operation.ReadOnly,
                DestructiveHint = operation.Plan is not null,
                OpenWorldHint = true,
            },
        };
    }

    private static Tool JobStatusTool() => new()
    {
        Name = JobTool,
        Description = "Follow an upload that is still going. Waits a while for it to end before answering.",
        InputSchema = Schema(new JsonObject { [JobName] = StringSchema("The job id.") }, [JobName]),
        Annotations = new ToolAnnotations { ReadOnlyHint = true, DestructiveHint = false },
    };

    private static JsonObject StringSchema(string description) =>
        new() { ["type"] = "string", ["description"] = description };

    private static JsonElement Schema(JsonObject properties, JsonArray required) =>
        JsonSerializer.SerializeToElement(new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = required,
            ["additionalProperties"] = false,
        });

    // --- calling ---------------------------------------------------------------------------

    private async Task<CallToolResult> CallAsync(
        string name, IDictionary<string, JsonElement> arguments, CancellationToken cancellationToken)
    {
        try
        {
            _host.RetryNow();
            if (name == JobTool)
            {
                string id = arguments.TryGetValue(JobName, out JsonElement job) ? Text(JobName, job) : string.Empty;
                return await FollowAsync(_jobs.Find(id), cancellationToken).ConfigureAwait(false);
            }

            Operation operation = OperationCatalogue.All.FirstOrDefault(item => item.ToolName == name)
                ?? throw new ToolException(ExitCode.Usage, $"There is no tool {name}.");
            return await RunAsync(operation, arguments, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            (ExitCode code, string message) = ToolErrors.Explain(exception);
            return Answer(message, new { code }, isError: true);
        }
    }

    private async Task<CallToolResult> RunAsync(
        Operation operation, IDictionary<string, JsonElement> given, CancellationToken cancellationToken)
    {
        string? config = _defaultConfig;
        string? confirmation = null;
        Dictionary<string, IReadOnlyList<string>> values = [];
        foreach ((string name, JsonElement value) in given)
        {
            if (value.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            if (name == ConfigName)
            {
                config = Text(name, value);
                continue;
            }

            if (name == ConfirmationName && operation.Plan is not null)
            {
                confirmation = Text(name, value);
                continue;
            }

            Parameter parameter = operation.Parameters
                .FirstOrDefault(item => !item.CommandLineOnly && ArgumentName(item) == name)
                ?? throw new ToolException(
                    ExitCode.Usage, $"{operation.ToolName} has no argument {name}.");
            values[parameter.Name] = value.ValueKind == JsonValueKind.Array
                ? value.GetArrayLength() == 0
                    ? [string.Empty]
                    : [.. value.EnumerateArray().Select(item => Text(name, item))]
                : [Text(name, value)];
        }

        OperationContext Context(IProgress<Core.Publishing.PublishProgress>? progress = null) =>
            new(_host.Services, ProjectFile.Load(config), values, progress);

        if (operation.Plan is not null
            && await operation.Plan(Context(), cancellationToken).ConfigureAwait(false) is { } plan
            && (confirmation is null || !_confirmations.Redeem(confirmation, operation, values, plan)))
        {
            string value = _confirmations.Issue(operation, values, plan);
            string reason = confirmation is null
                ? "NOTHING WAS DONE YET."
                : "NOTHING WAS DONE: that confirmation is not for this. It was used, is over "
                    + $"{Confirmations.Lifetime.TotalMinutes:0} minutes old, or something changed since.";
            return Answer(
                $"{reason} This is what will happen:\n\n{plan}\n\nShow this to the developer and ask. "
                + $"Only after their yes, call {operation.ToolName} again with the same arguments and "
                + $"{ConfirmationName} \"{value}\".",
                new { confirmationRequired = true, plan, confirmation = value });
        }

        if (!operation.Slow)
        {
            return Answer(await operation.Run(Context(), cancellationToken).ConfigureAwait(false));
        }

        return await FollowAsync(
            _jobs.Start(operation.CommandName, (progress, token) => operation.Run(Context(progress), token)),
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<CallToolResult> FollowAsync(ToolJobs.Job job, CancellationToken cancellationToken) =>
        await job.WaitAsync(_patience, cancellationToken).ConfigureAwait(false)
            ? Answer(await job.Work.ConfigureAwait(false))
            : Answer(
                $"Still going: {job.Progress}. Call {JobTool} with {JobName} \"{job.Id}\" to follow it.",
                new { running = true, job = job.Id, progress = job.Progress });

    private static CallToolResult Answer(OperationResult result) =>
        Answer(result.Text, result.Data, isError: result.ExitCode != ExitCode.Success);

    /// <summary>The words are in both parts: some clients show one, and some the other.</summary>
    private static CallToolResult Answer(string message, object? data, bool isError = false) => new()
    {
        IsError = isError,
        Content = [new TextContentBlock { Text = message }],
        StructuredContent = JsonSerializer.SerializeToElement(
            new { message, data }, LauncherJsonSerializer.Compact),
    };

    private static string ArgumentName(Parameter parameter) => parameter.Name.Replace('-', '_');

    private static string Text(string name, JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Number => value.GetRawText().ToString(CultureInfo.InvariantCulture),
        _ => throw new ToolException(ExitCode.Usage, $"{name} has a value of the wrong kind."),
    };
}
