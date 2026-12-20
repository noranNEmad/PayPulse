namespace PayPulse.Application.Common.Models;

public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount)
{
    public int TotalPages => TotalCount == 0 ? 1 : (int)Math.Ceiling((double)TotalCount / PageSize);
    public bool HasPreviousPage => Page > 1;
    public bool HasNextPage => Page < TotalPages;

    public static (int Page, int PageSize) Normalize(int page, int pageSize, int defaultSize = 10, int maxSize = 100)
    {
        var safePage = page < 1 ? 1 : page;
        var safeSize = pageSize < 1 ? defaultSize : Math.Min(pageSize, maxSize);
        return (safePage, safeSize);
    }
}
