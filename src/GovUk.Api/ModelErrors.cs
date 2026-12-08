using System.ClientModel;
using System.Text.Json;

namespace GovUk.Api;

public sealed class ModelSafetyRefusalException : Exception;

public static class ModelErrors
{
    // Emit only recognised codes, never the provider message or full response body.
    public static string ReadCode(string? body)
    {
        try
        {
            using var json = JsonDocument.Parse(body ?? "");
            var code = json.RootElement.GetProperty("error").GetProperty("code").GetString();
            return code switch {
                "content_filter" or "ResponsibleAIPolicyViolation" or "rate_limit_exceeded" or
                "DeploymentNotFound" or "invalid_request_error" or "insufficient_quota" => code,
                _ => "other"
            };
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { return "other"; }
    }
    public static string ReadCode(ClientResultException exception)
        => ReadCode(exception.GetRawResponse()?.Content?.ToString());
    public static bool IsSafetyRefusal(int status, string code)
        => status == 400 && code is "content_filter" or "ResponsibleAIPolicyViolation";
}
