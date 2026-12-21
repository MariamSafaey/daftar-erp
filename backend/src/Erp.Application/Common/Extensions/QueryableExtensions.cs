using System.Linq.Expressions;
using Erp.Application.Common.Models;
using Microsoft.EntityFrameworkCore;

namespace Erp.Application.Common.Extensions;

public static class QueryableExtensions
{
    public static async Task<PagedResult<T>> ToPagedResultAsync<T>(
        this IQueryable<T> query, PaginationParams paging, CancellationToken ct = default)
    {
        var total = await query.CountAsync(ct);
        var items = await query.Skip(paging.Skip).Take(paging.PageSize).ToListAsync(ct);

        return new PagedResult<T>
        {
            Items = items,
            Page = paging.Page,
            PageSize = paging.PageSize,
            TotalCount = total
        };
    }

    public static async Task<PagedResult<TOut>> ToPagedResultAsync<T, TOut>(
        this IQueryable<T> query, PaginationParams paging, Func<T, TOut> map, CancellationToken ct = default)
    {
        var total = await query.CountAsync(ct);
        var items = await query.Skip(paging.Skip).Take(paging.PageSize).ToListAsync(ct);

        return new PagedResult<TOut>
        {
            Items = items.Select(map).ToList(),
            Page = paging.Page,
            PageSize = paging.PageSize,
            TotalCount = total
        };
    }

    /// <summary>Sorts by a whitelisted key only; anything else falls back to the default ordering.</summary>
    public static IQueryable<T> ApplySort<T>(
        this IQueryable<T> query,
        PaginationParams paging,
        IReadOnlyDictionary<string, Expression<Func<T, object>>> allowed,
        Expression<Func<T, object>> fallback)
    {
        if (paging.SortBy is not null &&
            allowed.TryGetValue(paging.SortBy.Trim().ToLowerInvariant(), out var selector))
        {
            return paging.SortDescending ? query.OrderByDescending(selector) : query.OrderBy(selector);
        }

        return paging.SortDescending ? query.OrderByDescending(fallback) : query.OrderBy(fallback);
    }
}
