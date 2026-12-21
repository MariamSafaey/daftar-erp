namespace Erp.Application.Common.Security;

/// <summary>Every permission in the system, in dot form. Seeded into the database and used by policies.</summary>
public static class Permissions
{
    public static class Users
    {
        public const string Read = "users.read";
        public const string Write = "users.write";
    }

    public static class Roles
    {
        public const string Read = "roles.read";
        public const string Write = "roles.write";
    }

    public static class Branches
    {
        public const string Read = "branches.read";
        public const string Write = "branches.write";
    }

    public static class Warehouses
    {
        public const string Read = "warehouses.read";
        public const string Write = "warehouses.write";
    }

    public static class Employees
    {
        public const string Read = "employees.read";
        public const string Write = "employees.write";
    }

    public static class Products
    {
        public const string Read = "products.read";
        public const string Write = "products.write";
    }

    public static class Stock
    {
        public const string Read = "stock.read";
        public const string Adjust = "stock.adjust";
    }

    public static class Orders
    {
        public const string Read = "orders.read";
        public const string Write = "orders.write";
    }

    public static class Payments
    {
        public const string Read = "payments.read";
        public const string Write = "payments.write";
    }

    public static class Approvals
    {
        public const string Read = "approvals.read";
        public const string Decide = "approvals.decide";
    }

    public static class Audit
    {
        public const string Read = "audit.read";
    }

    public static class Reports
    {
        public const string Read = "reports.read";
    }

    public static class Hangfire
    {
        public const string Manage = "hangfire.manage";
    }

    public static readonly IReadOnlyList<(string Code, string Group, string Description)> All = new List<(string, string, string)>
    {
        (Users.Read, "Users", "View users"),
        (Users.Write, "Users", "Create, edit, lock and delete users"),
        (Roles.Read, "Roles", "View roles and permissions"),
        (Roles.Write, "Roles", "Create roles and change their permissions"),
        (Branches.Read, "Organization", "View branches"),
        (Branches.Write, "Organization", "Create and edit branches"),
        (Warehouses.Read, "Organization", "View warehouses"),
        (Warehouses.Write, "Organization", "Create and edit warehouses"),
        (Employees.Read, "Organization", "View employees"),
        (Employees.Write, "Organization", "Create and edit employees"),
        (Products.Read, "Catalogue", "View categories and products"),
        (Products.Write, "Catalogue", "Create and edit categories and products"),
        (Stock.Read, "Stock", "View stock levels and movements"),
        (Stock.Adjust, "Stock", "Record stock receipts, issues, transfers and adjustments"),
        (Orders.Read, "Sales", "View customers and orders"),
        (Orders.Write, "Sales", "Create orders and move them through their lifecycle"),
        (Payments.Read, "Sales", "View payments"),
        (Payments.Write, "Sales", "Record and refund payments"),
        (Approvals.Read, "Governance", "View approval requests"),
        (Approvals.Decide, "Governance", "Approve or reject requests"),
        (Audit.Read, "Governance", "Read the audit trail"),
        (Reports.Read, "Reports", "View sales and stock reports"),
        (Hangfire.Manage, "Operations", "Open the background jobs dashboard")
    };
}
