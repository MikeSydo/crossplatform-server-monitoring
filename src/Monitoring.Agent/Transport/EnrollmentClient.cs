using System.Net.Http.Json;
using System.Text.Json;
using Monitoring.Shared.Contracts;

namespace Monitoring.Agent.Transport;

/// <summary>Result of an enrollment call. <c>Error</c> is the problem code from the backend, never the secret.</summary>
public sealed record EnrollmentResult(EnrollResponse? Response, string? Error);

/// <summary>Calls <c>POST /api/agent/enroll</c>. The code travels only in the JSON body.</summary>
public static class EnrollmentClient
{
    public static async Task<EnrollmentResult> EnrollAsync(HttpClient http, EnrollRequest request, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.PostAsJsonAsync("/api/agent/enroll", request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadFromJsonAsync<EnrollResponse>(cancellationToken);
                return body is null ? new EnrollmentResult(null, "empty_response") : new EnrollmentResult(body, null);
            }

            return new EnrollmentResult(null, await ProblemCodeAsync(response, cancellationToken));
        }
        catch (HttpRequestException exception)
        {
            return new EnrollmentResult(null, $"connection_failed ({exception.HttpRequestError})");
        }
    }

    public static async Task<string> ProblemCodeAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            if (problem.ValueKind == JsonValueKind.Object && problem.TryGetProperty("code", out var code)
                && code.GetString() is { } text)
            {
                return text;
            }
        }
        catch (JsonException)
        {
        }

        return $"http_{(int)response.StatusCode}";
    }
}
