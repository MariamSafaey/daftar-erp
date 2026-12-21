using Erp.Application.Common.Models;

namespace Erp.Application.DTOs.Organization;

/// <summary>
/// Everything a branch shows on its own page and on the map: where it is, how to reach it, when it is
/// open and who runs it. <c>HasCoordinates</c> is what the map checks before it tries to place a marker,
/// so an unplaced branch is drawn as unplaced rather than dropped at 0,0.
/// </summary>
public record BranchProfileDto(
    string? Address, string? Phone, string? WorkingHours, string? ManagerName,
    double? Latitude, double? Longitude, bool HasCoordinates);

public record BranchDto(
    Guid Id, string Code, string Name, string? Address, string? Phone, bool IsActive,
    int WarehouseCount, int EmployeeCount, DateTime CreatedAt,
    BranchProfileDto? Profile = null);

public record CreateBranchRequest(
    string Code, string Name, string? Address, string? Phone,
    string? WorkingHours = null, string? ManagerName = null, double? Latitude = null, double? Longitude = null);

/// <summary>
/// The one write path for a branch, profile included. Every profile field is optional and absent means
/// "leave the branch unplaced / unset", so a form that does not carry a map still saves.
/// </summary>
public record UpdateBranchRequest(
    string Name, string? Address, string? Phone, bool IsActive,
    string? WorkingHours = null, string? ManagerName = null, double? Latitude = null, double? Longitude = null);

public class BranchQuery : PaginationParams
{
    public bool? IsActive { get; set; }
}

public record WarehouseDto(
    Guid Id, string Code, string Name, Guid BranchId, string BranchName, bool IsActive, DateTime CreatedAt);

public record CreateWarehouseRequest(string Code, string Name, Guid BranchId);

public record UpdateWarehouseRequest(string Name, Guid BranchId, bool IsActive);

public class WarehouseQuery : PaginationParams
{
    public Guid? BranchId { get; set; }
    public bool? IsActive { get; set; }
}

public record EmployeeDto(
    Guid Id, string EmployeeNumber, string FullName, Guid BranchId, string BranchName, Guid? UserId,
    string Position, DateTime HireDate, decimal Salary, bool IsActive);

public record CreateEmployeeRequest(
    string EmployeeNumber, string FullName, Guid BranchId, Guid? UserId, string Position, DateTime HireDate, decimal Salary);

public record UpdateEmployeeRequest(
    string FullName, Guid BranchId, string Position, DateTime HireDate, decimal Salary, bool IsActive, Guid? UserId);

public class EmployeeQuery : PaginationParams
{
    public Guid? BranchId { get; set; }
    public string? Position { get; set; }
    public bool? IsActive { get; set; }
}
