namespace Chubb.Claims.Api.Common;

public sealed class ApiException : Exception
{
    public ApiException(int statusCode, string detail, string? title = null, IDictionary<string, string[]>? errors = null)
        : base(detail)
    {
        StatusCode = statusCode;
        Detail = detail;
        Title = title ?? DefaultTitle(statusCode);
        Errors = errors;
    }

    public int StatusCode { get; }
    public string Title { get; }
    public string Detail { get; }
    public IDictionary<string, string[]>? Errors { get; }

    private static string DefaultTitle(int statusCode) => statusCode switch
    {
        400 => "Validation failed",
        401 => "Unauthorized",
        403 => "Forbidden",
        404 => "Not found",
        409 => "Conflict",
        422 => "Unprocessable entity",
        _ => "Request failed"
    };
}

public sealed class PagedResult<T>
{
    public IReadOnlyList<T> Items { get; init; } = Array.Empty<T>();
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

public static class Paging
{
    public static (int Page, int PageSize, int Skip) Normalize(int page, int pageSize)
    {
        var normalizedPage = page < 1 ? 1 : page;
        var normalizedSize = pageSize is < 1 or > 100 ? 20 : pageSize;
        return (normalizedPage, normalizedSize, (normalizedPage - 1) * normalizedSize);
    }
}
