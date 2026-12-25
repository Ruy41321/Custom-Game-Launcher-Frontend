using System.Text;
using GameLauncher.DevTool.Credentials;
using GameLauncher.DevTool.Operations;
using GameLauncher.DevTool.Projects;

namespace GameLauncher.DevTool.Cli;

internal static class HelpText
{
    public static string General()
    {
        StringBuilder text = new();
        text.AppendLine("gldev: publish a game to the launcher from a terminal, a script or an AI.");
        text.AppendLine();
        text.AppendLine("Setting up");
        Row(text, "login", "Save a developer token for this user. Reads it without showing it.");
        Row(text, "logout", "Forget it. It keeps working until it is revoked in the launcher.");
        Row(text, "init", $"Write a {ProjectFile.FileName}, so that the options below can be left out.");
        Row(text, "mcp", "Serve the same commands to an AI assistant, over stdin and stdout.");

        foreach (IGrouping<string, Operation> group in OperationCatalogue.All.GroupBy(item => item.Group))
        {
            text.AppendLine();
            text.AppendLine(group.Key.Length == 0 ? "Everyday" : group.Key);
            foreach (Operation operation in group)
            {
                Row(text, operation.CommandName, operation.Summary);
            }
        }

        text.AppendLine();
        text.AppendLine("Every command takes");
        Row(text, "--json", "Answer as JSON on stdout.");
        Row(text, "--yes", "Do not ask before publishing, withdrawing or deleting.");
        Row(text, "--config <file>", $"Use this {ProjectFile.FileName}, or the one in this directory.");
        Row(text, "--server <address>", "Use another server.");
        Row(text, "--help", "Its options.");
        text.AppendLine();
        text.AppendLine($"The token comes from {ToolConnection.TokenVariable} or from `gldev login`.");
        text.AppendLine();
        text.AppendLine("Exit codes: 0 done, 1 unexpected, 2 wrong command, 3 no valid token, 4 not allowed,");
        text.AppendLine("5 not found, 6 refused, 7 the build has a problem, 8 needs a yes, 9 server not reachable,");
        text.Append("130 cancelled.");
        return text.ToString();
    }

    public static string For(Operation operation)
    {
        StringBuilder text = new();
        text.AppendLine($"gldev {operation.CommandName}");
        text.AppendLine(operation.Summary);
        text.AppendLine();
        foreach (Parameter parameter in operation.Parameters)
        {
            string value = parameter.Kind switch
            {
                ParameterKind.Flag => string.Empty,
                _ when parameter.Choices.Count > 0 => $" <{string.Join('|', parameter.Choices)}>",
                ParameterKind.Number => " <number>",
                ParameterKind.Path => " <path>",
                ParameterKind.List => " <a,b,c>",
                _ => " <text>",
            };
            string note = (parameter.Required, parameter.FromProject) switch
            {
                (true, true) => $" Needed, here or in {ProjectFile.FileName}.",
                (true, false) => " Needed.",
                (false, true) => $" Also read from {ProjectFile.FileName}.",
                _ => string.Empty,
            };
            text.AppendLine($"  --{parameter.Name}{value}");
            text.AppendLine($"      {parameter.Description}{note}");
        }

        List<string> scopes = [.. operation.Scopes];
        if (operation.AnyScopeOf.Count > 0)
        {
            scopes.Add(string.Join(" or ", operation.AnyScopeOf));
        }

        text.Append(scopes.Count == 0 ? "Needs no token." : $"Token scopes: {string.Join(", ", scopes)}.");
        return text.ToString();
    }

    private static void Row(StringBuilder text, string name, string description) =>
        text.AppendLine($"  {name,-18} {description}");
}
