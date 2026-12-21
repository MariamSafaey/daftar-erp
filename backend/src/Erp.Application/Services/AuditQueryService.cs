using System.Text.Json;
using System.Text.RegularExpressions;
using Erp.Application.Common.Extensions;
using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Models;
using Erp.Application.DTOs.Governance;
using Erp.Application.Interfaces;
using Erp.Domain.Common;
using Erp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Erp.Application.Services;

public class AuditQueryService : IAuditQueryService
{
    private readonly IUnitOfWork _uow;

    public AuditQueryService(IUnitOfWork uow) => _uow = uow;

    public async Task<PagedResult<AuditLogDto>> GetPagedAsync(AuditLogQuery query, CancellationToken ct = default)
    {
        IQueryable<AuditLog> logs = _uow.Repository<AuditLog>().Query().AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.EntityName))
        {
            var entity = query.EntityName.Trim();
            logs = logs.Where(l => l.EntityName == entity);
        }

        if (!string.IsNullOrWhiteSpace(query.EntityId))
        {
            var entityId = query.EntityId.Trim();
            logs = logs.Where(l => l.EntityId == entityId);
        }

        if (query.UserId.HasValue) logs = logs.Where(l => l.UserId == query.UserId.Value);
        if (!string.IsNullOrWhiteSpace(query.Action)) logs = logs.Where(l => l.Action == query.Action);
        if (query.From.HasValue) logs = logs.Where(l => l.Timestamp >= query.From.Value);
        if (query.To.HasValue) logs = logs.Where(l => l.Timestamp <= query.To.Value);

        logs = logs.OrderByDescending(l => l.Timestamp);

        return await logs.ToPagedResultAsync(query, l => new AuditLogDto(
            l.Id, l.UserId, l.Action, l.EntityName, l.EntityId,
            l.OldValuesJson, l.NewValuesJson, l.IpAddress, l.TraceId, l.Timestamp,
            Changes(l.OldValuesJson, l.NewValuesJson)), ct);
    }

    public Task<IReadOnlyList<AuditEntityFieldsDto>> GetFieldCatalogueAsync(CancellationToken ct = default)
    {
        IReadOnlyList<AuditEntityFieldsDto> catalogue = AuditPolicy.AuditedEntityTypes()
            .Select(entity => new AuditEntityFieldsDto(
                entity.Name,
                AuditPolicy.AuditedFields(entity)
                    .Select(field => new AuditFieldDto(Key(field.Name), Label(field.Name)))
                    .ToList()))
            .ToList();

        return Task.FromResult(catalogue);
    }

    /// <summary>
    /// Turns the two stored dictionaries into a field-by-field list keyed the way the client translates it.
    /// The raw JSON stays on the row for anyone that already parses it.
    /// </summary>
    private static IReadOnlyList<AuditChangeDto>? Changes(string? oldJson, string? newJson)
    {
        var oldValues = Parse(oldJson);
        var newValues = Parse(newJson);
        if (oldValues.Count == 0 && newValues.Count == 0) return null;

        var fields = oldValues.Keys.Concat(newValues.Keys).Distinct(StringComparer.Ordinal).ToList();

        return fields
            .Select(field => new AuditChangeDto(
                Key(field),
                oldValues.TryGetValue(field, out var before) ? before : null,
                newValues.TryGetValue(field, out var after) ? after : null))
            .ToList();
    }

    private static Dictionary<string, string?> Parse(string? json)
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(json)) return values;

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return values;

            foreach (var property in document.RootElement.EnumerateObject())
                values[property.Name] = Text(property.Value);
        }
        catch (JsonException)
        {
            // An unreadable row must not take the whole page down; the raw JSON is still on the row.
        }

        return values;
    }

    private static string? Text(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.String => element.GetString(),
        _ => element.GetRawText()
    };

    /// <summary>The stable key a client translates: the property name in camelCase, never a sentence.</summary>
    private static string Key(string name) =>
        string.IsNullOrEmpty(name) ? name : char.ToLowerInvariant(name[0]) + name[1..];

    private static readonly HashSet<string> Acronyms = new(StringComparer.OrdinalIgnoreCase)
    {
        "utc", "id", "sku", "ip", "url", "json", "egp"
    };

    /// <summary>
    /// An English label for a key the client has no translation for. Only a fallback: the Arabic interface
    /// translates <c>key</c> and never shows this.
    /// </summary>
    private static string Label(string name)
    {
        var words = Regex.Split(name, "(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])");

        return string.Join(" ", words.Select((word, index) =>
            Acronyms.Contains(word) ? word.ToUpperInvariant()
            : index == 0 ? char.ToUpperInvariant(word[0]) + word[1..]
            : word.ToLowerInvariant()));
    }
}
