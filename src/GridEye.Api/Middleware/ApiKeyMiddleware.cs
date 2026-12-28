using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;

using GridEye.Core.Models;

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
        var request = context.Request;
        var path = request.Path;

        // Pages and scripts are public; health checks and sign-in must work without a session.
        if (!path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/api/health", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/api/auth/login", StringComparison.OrdinalIgnoreCase))
        {
            await _next(context);
            return;
        }

        // The camera service has no user account: it uses the API key, and only for these calls.
        bool machineWrite =
            path.StartsWithSegments("/api/camera/ingest", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/api/seats/calibrate", StringComparison.OrdinalIgnoreCase);
        bool machineSeatRead =
            HttpMethods.IsGet(request.Method)
            && path.StartsWithSegments("/api/seats", StringComparison.OrdinalIgnoreCase)
            && context.User.Identity?.IsAuthenticated != true
            && request.Headers.ContainsKey(HeaderName());

        if (!machineWrite && !machineSeatRead)
        {
            if (context.Items[nameof(StaffUser)] is not StaffUser user)
            {
                await WriteProblemAsync(context, StatusCodes.Status401Unauthorized, "Unauthorized", "Sign in required.");
                return;
            }

            if (user.MustChangePassword && !path.StartsWithSegments("/api/auth", StringComparison.OrdinalIgnoreCase))
            {
                await WriteProblemAsync(context, StatusCodes.Status403Forbidden, "Forbidden", "Change your temporary password first.");
                return;
            }

            await _next(context);
            return;
        }

        var headerName = HeaderName();

        var expectedKey = _configuration["Security:IngestionApiKey"];
        if (string.IsNullOrWhiteSpace(expectedKey))
            expectedKey = Environment.GetEnvironmentVariable("GRIDEYE_API_KEY");

        if (string.IsNullOrWhiteSpace(expectedKey))
        {
            _logger.LogError("Ingestion API key is not configured on the server.");
            await WriteProblemAsync(
                context,
                StatusCodes.Status503ServiceUnavailable,
                "API key is not configured.",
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
            _logger.LogWarning("Rejected request with invalid API key from {RemoteIp}",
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

    private string HeaderName()
    {
        var name = _configuration["Security:ApiKeyHeaderName"];
        return string.IsNullOrWhiteSpace(name) ? "X-Api-Key" : name;
    }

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
