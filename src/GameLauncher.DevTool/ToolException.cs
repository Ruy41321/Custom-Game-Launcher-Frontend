namespace GameLauncher.DevTool;

/// <summary>What a script can tell apart without reading a sentence.</summary>
public enum ExitCode
{
    Success = 0,
    Unexpected = 1,
    Usage = 2,

    /// <summary>No token, or one that is wrong, expired or revoked.</summary>
    NotAuthenticated = 3,

    /// <summary>The token is good and does not allow this.</summary>
    NotAllowed = 4,

    NotFound = 5,

    /// <summary>The server refused: a duplicate, a broken rule, no space left.</summary>
    Refused = 6,

    /// <summary>The build folder has a problem worth stopping for.</summary>
    CheckFailed = 7,

    /// <summary>Nothing was done, because it needs a yes that was not given.</summary>
    ConfirmationRequired = 8,

    Unavailable = 9,
    Cancelled = 130,
}

/// <summary>A failure that is explained by its message and needs no stack trace.</summary>
public sealed class ToolException(ExitCode code, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public ExitCode Code { get; } = code;
}
