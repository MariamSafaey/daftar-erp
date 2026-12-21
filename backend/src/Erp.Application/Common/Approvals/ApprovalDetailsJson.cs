using System.Text.Json;

namespace Erp.Application.Common.Approvals;

/// <summary>
/// The one place the display facts behind a reason code are written to and read back from a JSON column, so
/// an approval request and a notification carry exactly the same shape.
/// </summary>
public static class ApprovalDetailsJson
{
    public static string? Serialize(IReadOnlyDictionary<string, string?>? facts) =>
        facts is null or { Count: 0 } ? null : JsonSerializer.Serialize(facts);

    public static IReadOnlyDictionary<string, string?>? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        try
        {
            var facts = JsonSerializer.Deserialize<Dictionary<string, string?>>(json);
            return facts is { Count: > 0 } ? facts : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
