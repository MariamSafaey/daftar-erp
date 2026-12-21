namespace Erp.Application.Common.Models;

/// <summary>Shared paging and sorting input. Page size is capped so a client cannot ask for the whole table.</summary>
public class PaginationParams
{
    public const int MaxPageSize = 100;

    private int _page = 1;
    private int _pageSize = 20;

    public int Page
    {
        get => _page;
        set => _page = value < 1 ? 1 : value;
    }

    public int PageSize
    {
        get => _pageSize;
        set => _pageSize = value < 1 ? 1 : Math.Min(value, MaxPageSize);
    }

    public string? SortBy { get; set; }
    public string SortDir { get; set; } = "asc";
    public string? Search { get; set; }

    public int Skip => (Page - 1) * PageSize;
    public bool SortDescending => string.Equals(SortDir, "desc", StringComparison.OrdinalIgnoreCase);
}
