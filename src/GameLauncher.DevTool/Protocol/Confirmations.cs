using System.Security.Cryptography;
using System.Text.Json;
using GameLauncher.DevTool.Operations;

namespace GameLauncher.DevTool.Protocol;

/// <summary>
/// The values that carry a yes from one call to the next.
///
/// Each stands for one action with one set of arguments and the consequences that were shown, once
/// and for a few minutes. It proves that the consequences were written out before the action. It
/// cannot prove that a person read them: what bounds an assistant that does not ask is the token.
/// </summary>
internal sealed class Confirmations(TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    private readonly Lock _lock = new();
    private readonly Dictionary<string, (string Action, DateTimeOffset ExpiresAt)> _pending = [];

    public string Issue(
        Operation operation, IReadOnlyDictionary<string, IReadOnlyList<string>> arguments, OperationPlan plan)
    {
        string value = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        lock (_lock)
        {
            DateTimeOffset now = clock.GetUtcNow();
            foreach (string stale in _pending
                .Where(pair => pair.Value.ExpiresAt <= now).Select(pair => pair.Key).ToList())
            {
                _pending.Remove(stale);
            }

            _pending[value] = (ActionOf(operation, arguments, plan), now + Lifetime);
        }

        return value;
    }

    /// <summary>True once, for the action the value was given for, with nothing changed since.</summary>
    public bool Redeem(
        string value,
        Operation operation,
        IReadOnlyDictionary<string, IReadOnlyList<string>> arguments,
        OperationPlan plan)
    {
        lock (_lock)
        {
            return _pending.Remove(value, out (string Action, DateTimeOffset ExpiresAt) pending)
                && pending.ExpiresAt > clock.GetUtcNow()
                && pending.Action == ActionOf(operation, arguments, plan);
        }
    }

    private static string ActionOf(
        Operation operation,
        IReadOnlyDictionary<string, IReadOnlyList<string>> arguments,
        OperationPlan plan) =>
        JsonSerializer.Serialize(new
        {
            operation.ToolName,
            Arguments = arguments.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new { pair.Key, pair.Value }),
            Plan = plan.ToString(),
        });
}
