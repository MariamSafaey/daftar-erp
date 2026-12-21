namespace Erp.Application.Common.Security;

public static class RoleNames
{
    public const string SuperAdmin = "SuperAdmin";
    public const string Admin = "Admin";
    public const string BranchManager = "BranchManager";
    public const string GeneralManager = "GeneralManager";
    public const string WarehouseKeeper = "WarehouseKeeper";
    public const string SalesAgent = "SalesAgent";
    public const string Accountant = "Accountant";
    public const string Auditor = "Auditor";

    public static readonly IReadOnlyList<string> All = new[]
    {
        SuperAdmin, Admin, GeneralManager, BranchManager, WarehouseKeeper, SalesAgent, Accountant, Auditor
    };
}
