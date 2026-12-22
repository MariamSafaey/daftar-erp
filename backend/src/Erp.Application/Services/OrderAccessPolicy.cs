using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Sales;
using Erp.Application.Common.Security;
using Erp.Domain.Entities;
using Erp.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace Erp.Application.Services;

/// <summary>How far an order-edit right reaches for this caller.</summary>
public enum OrderScope
{
    /// <summary>Not an actor: nothing may be changed.</summary>
    None,

    /// <summary>Only the orders this person raised themselves.</summary>
    Own,

    /// <summary>Any order belonging to the branch this person runs.</summary>
    Branch,

    /// <summary>Any order, anywhere.</summary>
    Any
}

/// <summary>How much of the order list a caller may see.</summary>
public enum OrderListScope
{
    /// <summary>Everything the filters allow.</summary>
    Any,

    /// <summary>Their branch's orders.</summary>
    Branch,

    /// <summary>Only the orders they raised themselves.</summary>
    Own
}

/// <summary>
/// Who may change an order, decided from the roles the caller already has.
///
/// This reuses the existing model rather than adding a permission: orders.write is what opens the door, and
/// the roles that hold it are separated by what they are responsible for. A salesperson raised the order, so
/// they may change their own; a branch manager runs a branch, so their branch; an administrator, anywhere.
/// The scope is read from role names because that is the only place the company's structure lives - a
/// permission says "you may write orders", never "whose".
/// </summary>
public interface IOrderAccessPolicy
{
    Task<OrderScope> ScopeAsync(CancellationToken ct = default);

    /// <summary>
    /// The list this caller may see, which is not the write scope. A salesperson's list is the orders they
    /// raised, the same ownership rule the write path applies to their edits. A branch manager's is their
    /// branch. Everyone else keeps the list they had: an accountant and an auditor read the whole company's
    /// orders without being able to change any of them, so widening the list for them is not a write risk.
    /// </summary>
    Task<OrderListScope> ListScopeAsync(CancellationToken ct = default);

    /// <summary>The branch the caller runs, from their employee record. Null when they run none.</summary>
    Task<Guid?> CallerBranchIdAsync(CancellationToken ct = default);

    /// <summary>
    /// Throws the Arabic refusal that fits when this caller may not change this order. Editable state is a
    /// separate question, answered by the service with <see cref="OrderRefusals.NotEditable"/>.
    /// </summary>
    Task EnsureCanModifyAsync(Order order, CancellationToken ct = default);
}

public class OrderAccessPolicy : IOrderAccessPolicy
{
    private readonly IUnitOfWork _uow;
    private readonly ICurrentUserService _currentUser;

    public OrderAccessPolicy(IUnitOfWork uow, ICurrentUserService currentUser)
    {
        _uow = uow;
        _currentUser = currentUser;
    }

    public Task<OrderScope> ScopeAsync(CancellationToken ct = default)
    {
        var roles = _currentUser.Roles;

        // The general manager sits above the branch managers and decides what no branch manager can, but is
        // not attached to a branch, so a branch scope would lock them out of every order in the company.
        if (roles.Contains(RoleNames.SuperAdmin, StringComparer.OrdinalIgnoreCase)
            || roles.Contains(RoleNames.Admin, StringComparer.OrdinalIgnoreCase)
            || roles.Contains(RoleNames.GeneralManager, StringComparer.OrdinalIgnoreCase))
            return Task.FromResult(OrderScope.Any);

        if (roles.Contains(RoleNames.BranchManager, StringComparer.OrdinalIgnoreCase))
            return Task.FromResult(OrderScope.Branch);

        return Task.FromResult(_currentUser.UserId is null ? OrderScope.None : OrderScope.Own);
    }

    public Task<OrderListScope> ListScopeAsync(CancellationToken ct = default)
    {
        var roles = _currentUser.Roles;

        // A branch manager's list is the branch they run. Checked first: someone who runs a branch and also
        // sells sees the branch, because that is the job they were given.
        if (roles.Contains(RoleNames.BranchManager, StringComparer.OrdinalIgnoreCase))
            return Task.FromResult(OrderListScope.Branch);

        if (roles.Contains(RoleNames.SalesAgent, StringComparer.OrdinalIgnoreCase)
            && _currentUser.UserId is not null)
            return Task.FromResult(OrderListScope.Own);

        return Task.FromResult(OrderListScope.Any);
    }

    public async Task<Guid?> CallerBranchIdAsync(CancellationToken ct = default)
    {
        if (_currentUser.UserId is not { } userId) return null;

        return await _uow.Repository<Employee>().Query().AsNoTracking()
            .Where(e => e.UserId == userId && e.IsActive)
            .Select(e => (Guid?)e.BranchId)
            .FirstOrDefaultAsync(ct);
    }

    public async Task EnsureCanModifyAsync(Order order, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId;
        if (userId is null)
            throw new ForbiddenException(OrderRefusals.NoActor, OrderRefusals.NoActorCode);

        switch (await ScopeAsync(ct))
        {
            case OrderScope.Any:
                return;

            case OrderScope.Branch:
                var branchId = await CallerBranchIdAsync(ct);

                // A branch manager with no branch on their employee record manages no branch: they fall back
                // to their own orders rather than to everyone's.
                if (branchId is null)
                {
                    if (order.CreatedBy == userId) return;
                    throw new ForbiddenException(OrderRefusals.OutOfBranch, OrderRefusals.OutOfBranchCode);
                }

                if (order.BranchId == branchId.Value) return;
                throw new ForbiddenException(OrderRefusals.OutOfBranch, OrderRefusals.OutOfBranchCode);

            case OrderScope.Own:
                if (order.CreatedBy == userId) return;
                throw new ForbiddenException(OrderRefusals.NotOwned, OrderRefusals.NotOwnedCode);

            default:
                throw new ForbiddenException(OrderRefusals.NoActor, OrderRefusals.NoActorCode);
        }
    }
}
