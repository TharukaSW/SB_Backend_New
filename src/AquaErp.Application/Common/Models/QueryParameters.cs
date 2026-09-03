namespace AquaErp.Application.Common.Models;

/// <summary>Shared paging, search and sort inputs for every list endpoint.</summary>
public class QueryParameters
{
    private const int MaxPageSize = 200;
    private int _pageSize = 25;

    public int Page { get; set; } = 1;

    public int PageSize
    {
        get => _pageSize;
        set => _pageSize = value is < 1 or > MaxPageSize ? 25 : value;
    }

    public string? Search { get; set; }
    public string? SortBy { get; set; }
    public bool SortDescending { get; set; }
    public bool? IsActive { get; set; }

    public int Skip => (Page < 1 ? 0 : Page - 1) * PageSize;
}

/// <summary>Adds a date window, used by every transactional list.</summary>
public class DocumentQueryParameters : QueryParameters
{
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public int? Status { get; set; }
}
