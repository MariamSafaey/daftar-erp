using System.Reflection;

namespace Erp.Domain.Common;

/// <summary>
/// Which entities the audit trail records, and which of their fields it never stores. Kept next to the
/// entities rather than in the persistence layer because two readers depend on it: the interceptor that
/// writes a row, and the field catalogue the interface translates its labels from. One list, so a new entity
/// cannot be audited without also appearing in the catalogue.
/// </summary>
public static class AuditPolicy
{
    /// <summary>Entities that are written constantly or hold secrets, so they are not audited.</summary>
    private static readonly HashSet<string> NotAuditedNames = new()
    {
        nameof(Entities.AuditLog),
        nameof(Entities.ProcessedEvent),
        nameof(Entities.RefreshToken),
        nameof(Entities.PasswordResetToken),
        nameof(Entities.Notification)
    };

    /// <summary>Fields that must never be copied into an audit row.</summary>
    private static readonly HashSet<string> RedactedNames = new()
    {
        nameof(Entities.User.PasswordHash),
        nameof(Entities.User.SecurityStamp),
        nameof(Entities.RefreshToken.TokenHash),
        nameof(Entities.PasswordResetToken.TokenHash),
        nameof(Entities.RefreshToken.ReplacedByTokenHash)
    };

    public static bool IsAudited(Type entityType) => !NotAuditedNames.Contains(entityType.Name);

    public static bool IsRedacted(string propertyName) => RedactedNames.Contains(propertyName);

    /// <summary>
    /// The audited entity types, in a stable order. Reflection over the domain assembly, so the catalogue
    /// cannot drift from the entities.
    /// </summary>
    public static IReadOnlyList<Type> AuditedEntityTypes() =>
        typeof(AuditPolicy).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(BaseEntity).IsAssignableFrom(t))
            .Where(IsAudited)
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// The fields of an entity that can appear in an audit row: scalars only, no navigations, no collections,
    /// nothing redacted. This is the list the interface needs a translation for.
    /// </summary>
    public static IReadOnlyList<PropertyInfo> AuditedFields(Type entityType) =>
        entityType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetIndexParameters().Length == 0)
            .Where(p => p.CanWrite)
            .Where(p => IsScalar(p.PropertyType))
            .Where(p => !IsRedacted(p.Name))
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .ToList();

    private static bool IsScalar(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;

        return underlying.IsPrimitive
               || underlying.IsEnum
               || underlying == typeof(string)
               || underlying == typeof(decimal)
               || underlying == typeof(DateTime)
               || underlying == typeof(DateTimeOffset)
               || underlying == typeof(TimeSpan)
               || underlying == typeof(Guid);
    }
}
