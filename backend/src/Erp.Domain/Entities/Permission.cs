namespace Erp.Domain.Entities;

public class Permission : Common.BaseEntity
{
    public string Code { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Group { get; set; } = string.Empty;

    public ICollection<RolePermission> RolePermissions { get; set; } = new List<RolePermission>();
}
