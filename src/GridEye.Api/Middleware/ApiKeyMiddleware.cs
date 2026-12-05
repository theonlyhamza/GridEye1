using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;

namespace GridEye.Api.Middleware;

/// <summary>
/// Validates the X-Api-Key header on camera ingestion endpoints while leaving
/// /api/health, Swagger, and dashboard read endpoints accessible.
/// </summary>
public sealed class ApiKeyMiddleware
{
    private readonly RequestDelegate _next;
    private readonly IConfiguration _configuration;
    private readonly ILogger<ApiKeyMiddleware> _logger;

    public ApiKeyMiddleware(
        RequestDelegate next,
        IConfiguration configuration,
        ILogger<ApiKeyMiddleware> logger)
    {
        _next = next;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;

        if (IsExcludedPath(path) || !RequiresApiKey(path))
        {
            await _next(context);
            return;
        }

        var headerName = _configuration["Security:ApiKeyHeaderName"];
        if (string.IsNullOrWhiteSpace(headerName))
            headerName = "X-Api-Key";

        var expectedKey = _configuration["Security:IngestionApiKey"];
        if (string.IsNullOrWhiteSpace(expectedKey))
            expectedKey = Environment.GetEnvironmentVariable("GRIDEYE_API_KEY");

        if (string.IsNullOrWhiteSpace(expectedKey))
        {
            _logger.LogError("Ingestion API key is not configured on the server.");
            await WriteProblemAsync(
                context,
                StatusCodes.Status503ServiceUnavailable,
                "Ingestion API key is not configured.",
                "Configure Security:IngestionApiKey or GRIDEYE_API_KEY outside Git.");
            return;
        }

        if (!context.Request.Headers.TryGetValue(headerName, out var providedValues) ||
            string.IsNullOrWhiteSpace(providedValues))
        {
            await WriteProblemAsync(
                context,
                StatusCodes.Status401Unauthorized,
                "Unauthorized",
                $"Missing required '{headerName}' header.");
            return;
        }

        var providedKey = providedValues.ToString();
        if (!ConstantTimeEquals(expectedKey, providedKey))
        {
            _logger.LogWarning("Rejected ingestion request with invalid API key from {RemoteIp}",
                context.Connection.RemoteIpAddress);
            await WriteProblemAsync(
                context,
                StatusCodes.Status401Unauthorized,
                "Unauthorized",
                "Invalid API key.");
            return;
        }

        await _next(context);
    }

    private static bool IsExcludedPath(PathString path) =>
        path.StartsWithSegments("/api/health", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/swagger", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/openapi", StringComparison.OrdinalIgnoreCase);

    private static bool RequiresApiKey(PathString path) =>
        path.StartsWithSegments("/api/camera/ingest", StringComparison.OrdinalIgnoreCase);

    private static bool ConstantTimeEquals(string expected, string actual)
    {
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var actualBytes = Encoding.UTF8.GetBytes(actual);
        return CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }

    private static async Task WriteProblemAsync(HttpContext context, int statusCode, string title, string detail)
    {
        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Instance = context.Request.Path
        };
        problem.Extensions["correlationId"] = context.TraceIdentifier;

        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/problem+json";
        await context.Response.WriteAsJsonAsync(problem);
    }
}
