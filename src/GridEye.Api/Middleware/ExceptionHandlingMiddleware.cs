using Microsoft.AspNetCore.Mvc;

namespace GridEye.Api.Middleware;

/// <summary>
/// Global exception handler returning RFC 7807 ProblemDetails without leaking sensitive internals.
/// </summary>
public sealed class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;
    private readonly IHostEnvironment _environment;

    public ExceptionHandlingMiddleware(
        RequestDelegate next,
        ILogger<ExceptionHandlingMiddleware> logger,
        IHostEnvironment environment)
    {
        _next = next;
        _logger = logger;
        _environment = environment;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception ex) when (!context.Response.HasStarted)
        {
            _logger.LogError(ex, "Unhandled exception while processing {Method} {Path}",
                context.Request.Method, context.Request.Path);

            var (statusCode, title) = ex switch
            {
                ArgumentException or InvalidOperationException => (StatusCodes.Status400BadRequest, "Invalid request."),
                TimeoutException => (StatusCodes.Status503ServiceUnavailable, "Service temporarily unavailable."),
                _ => (StatusCodes.Status500InternalServerError, "An unexpected server error occurred.")
            };

            var problem = new ProblemDetails
            {
                Status = statusCode,
                Title = title,
                Detail = _environment.IsDevelopment() ? ex.Message : null,
                Instance = context.Request.Path
            };
            problem.Extensions["correlationId"] = context.TraceIdentifier;

            context.Response.StatusCode = statusCode;
            context.Response.ContentType = "application/problem+json";
            await context.Response.WriteAsJsonAsync(problem);
        }
    }
}
