using GameLauncher.Core.Api;
using GameLauncher.Core.Publishing;

namespace GameLauncher.DevTool;

/// <summary>Turns whatever failed into one sentence and one exit code, for both front ends.</summary>
public static class ToolErrors
{
    public const string ScopeMissingRule = "token_scope_missing";

    public static (ExitCode Code, string Message) Explain(Exception exception) => exception switch
    {
        ToolException tool => (tool.Code, tool.Message),
        ApiException { Rule: ScopeMissingRule } api => (
            ExitCode.NotAllowed,
            $"This token may not do that: it lacks the scope {string.Join(", ", api.RuleArgs)}. Scopes "
            + "cannot be added to a token, so make a new one in the launcher's developer section."),
        ApiException api => (CodeOf(api.Code), api.Message),
        PublishingException publishing => (ExitCode.CheckFailed, publishing.Message),
        OperationCanceledException => (ExitCode.Cancelled, "Cancelled."),
        IOException or UnauthorizedAccessException => (ExitCode.Unexpected, exception.Message),
        _ => (ExitCode.Unexpected, $"Unexpected failure: {exception.Message}"),
    };

    private static ExitCode CodeOf(ApiErrorCode code) => code switch
    {
        ApiErrorCode.Unauthenticated => ExitCode.NotAuthenticated,
        ApiErrorCode.Forbidden or ApiErrorCode.PasswordChangeRequired => ExitCode.NotAllowed,
        ApiErrorCode.NotFound => ExitCode.NotFound,
        ApiErrorCode.InvalidInput or ApiErrorCode.Conflict or ApiErrorCode.QuotaExceeded =>
            ExitCode.Refused,
        ApiErrorCode.Network or ApiErrorCode.RateLimited or ApiErrorCode.DependencyFailure
            or ApiErrorCode.Internal => ExitCode.Unavailable,
        _ => ExitCode.Unexpected,
    };
}
