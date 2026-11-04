namespace Monitoring.Backend.Endpoints;

internal static class ApiProblem
{
    /// <summary>A problem details response with a stable machine-readable <c>code</c>.</summary>
    public static IResult Create(int status, string code, string detail) =>
        Results.Problem(
            statusCode: status,
            title: code,
            detail: detail,
            extensions: new Dictionary<string, object?> { ["code"] = code });
}
