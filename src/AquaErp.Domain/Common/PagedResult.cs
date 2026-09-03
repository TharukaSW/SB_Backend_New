namespace AquaErp.Domain.Common;

public sealed class PagedResult<T>
{
    public IReadOnlyList<T> Data { get; init; } = [];
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int Total { get; init; }
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(Total / (double)PageSize);

    public static PagedResult<T> Create(IReadOnlyList<T> data, int page, int pageSize, int total)
        => new() { Data = data, Page = page, PageSize = pageSize, Total = total };
}
