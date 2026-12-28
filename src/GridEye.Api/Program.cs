using GridEye.Api.Auth;
using Microsoft.AspNetCore.Authentication.Cookies;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using GridEye.Api.Middleware;
using GridEye.Api.Services;
using GridEye.Core.Algorithms;
using GridEye.Core.Seats;
using GridEye.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Persistence (SQL Server + EF Core + Repositories + UnitOfWork)
builder.Services.AddGridEyeInfrastructure(builder.Configuration);

// Core DSA & State Machine singletons
builder.Services.AddSingleton<SeatManager>();
builder.Services.AddSingleton(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    return new OccupancyEngineOptions
    {
        OccupiedConfirmDuration = TimeSpan.FromSeconds(config.GetValue<int?>("Occupancy:OccupiedConfirmSeconds") ?? 5),
        FreeConfirmDuration = TimeSpan.FromSeconds(config.GetValue<int?>("Occupancy:FreeConfirmSeconds") ?? 10),
        ItemsLeftBehindConfirmDuration = TimeSpan.FromSeconds(config.GetValue<int?>("Occupancy:ItemsLeftBehindConfirmSeconds") ?? 30),
        LowConfidenceConfirmDuration = TimeSpan.FromSeconds(config.GetValue<int?>("Occupancy:LowConfidenceConfirmSeconds") ?? 10),
        CameraLostTimeout = TimeSpan.FromSeconds(config.GetValue<int?>("Occupancy:CameraLostTimeoutSeconds") ?? 15),
        MissGraceDuration = TimeSpan.FromSeconds(config.GetValue<double?>("Occupancy:MissGraceSeconds") ?? 2.5),
        MinPersonConfidence = config.GetValue<double?>("Occupancy:MinPersonConfidence") ?? 0.40,
        MinBagConfidence = config.GetValue<double?>("Occupancy:MinBagConfidence") ?? 0.35,
        MinSeatOverlapRatio = config.GetValue<double?>("Occupancy:MinSeatOverlapRatio") ?? 0.15
    };
});
builder.Services.AddSingleton<OccupancyEngine>();
builder.Services.AddSingleton(_ => new SlidingWindowStats(TimeSpan.FromMinutes(5)));
builder.Services.AddSingleton<AlertTriageQueue>();

// Staff sign-in (cookie session)
builder.Services.AddScoped<StaffAccounts>();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "GridEye.Session";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = false; // the dashboard polls constantly, so sliding would never expire
        options.Events.OnValidatePrincipal = StaffAccounts.ValidateSessionAsync;
    });

// Application services & background snapshot/timeout worker
builder.Services.AddSingleton<CameraSnapshotStore>();
builder.Services.AddSingleton<FrameValidator>();
builder.Services.AddSingleton<OccupancyCoordinator>();
builder.Services.AddHostedService<OccupancyBackgroundService>();

// Built-in ASP.NET Core Rate Limiting (429 Too Many Requests)
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.ContentType = "application/problem+json";
        await context.HttpContext.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = StatusCodes.Status429TooManyRequests,
            Title = "Too Many Requests",
            Detail = "Rate limit exceeded. Wait a moment and try again.",
            Instance = context.HttpContext.Request.Path
        }, cancellationToken);
    };

    options.AddPolicy("login", httpContext => RateLimitPartition.GetFixedWindowLimiter(
        partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        factory: _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));

    options.AddPolicy("ingestion", httpContext =>
    {
        var config = httpContext.RequestServices.GetRequiredService<IConfiguration>();
        int limit = Math.Max(1, config.GetValue<int?>("RateLimiting:PermitLimit") ?? 60);
        int windowSec = Math.Max(1, config.GetValue<int?>("RateLimiting:WindowSeconds") ?? 10);

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: "ingestion",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limit,
                Window = TimeSpan.FromSeconds(windowSec),
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0
            });
    });
});

var app = builder.Build();

if (UserCommands.IsCommand(args))
    return await UserCommands.RunAsync(app.Services, args);

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<ExceptionHandlingMiddleware>();

if (app.Environment.IsDevelopment() || builder.Configuration.GetValue<bool>("Swagger:Enabled"))
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseDefaultFiles();
app.UseStaticFiles();

if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing"))
{
    app.UseHttpsRedirection();
}

app.UseRateLimiter();
app.UseAuthentication();
app.UseMiddleware<ApiKeyMiddleware>();

app.MapControllers();

app.Run();
return 0;

public partial class Program { }
