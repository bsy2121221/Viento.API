namespace Viento.Models.Common;

/// <summary>Standard list query. Every list stored procedure takes @PageNumber, @PageSize, @SortBy, @SortDir.</summary>
public class PagedRequest
{
    public const int MaxPageSize = 100;

    private int _pageNumber = 1;
    private int _pageSize = 20;

    public int PageNumber
    {
        get => _pageNumber;
        set => _pageNumber = value < 1 ? 1 : value;
    }

    public int PageSize
    {
        get => _pageSize;
        set => _pageSize = value < 1 ? 20 : Math.Min(value, MaxPageSize);
    }

    /// <summary>Column key. Each stored procedure white-lists the keys it accepts.</summary>
    public string? SortBy { get; set; }

    /// <summary>"asc" or "desc".</summary>
    public string SortDir { get; set; } = "asc";
}
