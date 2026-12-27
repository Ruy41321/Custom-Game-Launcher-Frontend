namespace GameLauncher.Core.Authentication;

/// <summary>
/// What goes in the <c>Authorization</c> header. The launcher answers with the session's access
/// token and the command line tool with a developer token; the clients cannot tell which.
/// </summary>
public interface IAccessTokenSource
{
    /// <summary>
    /// A currently valid access token, rotating the session first if it is about to expire.
    /// Throws <see cref="Api.ApiException"/> with
    /// <see cref="Api.ApiErrorCode.Unauthenticated"/> when there is no usable session.
    /// </summary>
    Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default);
}
