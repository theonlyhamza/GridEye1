using System.Net.Http.Json;
using GridEye.Api.Auth;
using GridEye.Core.Enums;
using GridEye.Core.Models;
using GridEye.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GridEye.IntegrationTests;

public sealed class GridEyeWebApplicationFactory : WebApplicationFactory<Program>
{
    public const string TestApiKey = "test-integration-api-key";
    private readonly string _databaseName = $"GridEyeTestDb_{Guid.NewGuid():N}";
    private readonly Dictionary<string, string?> _overrides;

    public GridEyeWebApplicationFactory(Dictionary<string, string?>? configOverrides = null)
    {
        _overrides = configOverrides ?? new Dictionary<string, string?>();
    }

    public const string StaffUser = "lib.staff01";
    public const string StaffPassword = "Library-Test-Password-1";

    public async Task<string> CreateAccountAsync(string userName = StaffUser)
    {
        using var scope = Services.CreateScope();
        var accounts = scope.ServiceProvider.GetRequiredService<StaffAccounts>();
        return (await accounts.CreateAsync(userName, "Test Librarian"))!;
    }

    /// <summary>A client that has signed in and replaced the temporary password.</summary>
    public async Task<HttpClient> CreateStaffClientAsync()
    {
        var temporary = await CreateAccountAsync();
        var client = CreateClient();
        (await client.PostAsJsonAsync("/api/auth/login", new { userName = StaffUser, password = temporary })).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync("/api/auth/change-password",
            new { currentPassword = temporary, newPassword = StaffPassword })).EnsureSuccessStatusCode();
        return client;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            var defaults = new Dictionary<string, string?>
            {
                ["ConnectionStrings:GridEyeDb"] = "Server=(localdb)\\MSSQLLocalDB;Database=UnusedInMemory;",
                ["Security:IngestionApiKey"] = TestApiKey,
                ["Security:ApiKeyHeaderName"] = "X-Api-Key",
                ["Swagger:Enabled"] = "true",
                ["Occupancy:OccupiedConfirmSeconds"] = "2",
                ["Occupancy:FreeConfirmSeconds"] = "4",
                ["Occupancy:ItemsLeftBehindConfirmSeconds"] = "3",
                ["Occupancy:LowConfidenceConfirmSeconds"] = "4",
                ["Occupancy:CameraLostTimeoutSeconds"] = "30",
                ["Occupancy:MaxFrameAgeSeconds"] = "300",
                ["Occupancy:SnapshotIntervalSeconds"] = "600",
                ["RateLimiting:PermitLimit"] = "100",
                ["RateLimiting:WindowSeconds"] = "60"
            };

            foreach (var (key, value) in _overrides)
            {
                defaults[key] = value;
            }

            config.AddInMemoryCollection(defaults);
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<GridEyeDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<GridEyeDbContext>>();
            services.RemoveAll<GridEyeDbContext>();

            services.AddDbContext<GridEyeDbContext>(options =>
                options.UseInMemoryDatabase(_databaseName));

            using var sp = services.BuildServiceProvider();
            using var scope = sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<GridEyeDbContext>();
            db.Database.EnsureCreated();
            SeedTestDatabase(db);
        });
    }

    private static void SeedTestDatabase(GridEyeDbContext db)
    {
        if (db.StudyAreas.Any()) return;

        var area = new StudyArea
        {
            StudyAreaId = 1,
            AreaCode = "MAIN_HALL",
            Name = "Main Reading Hall",
            Floor = "Ground",
            Capacity = 3,
            IsActive = true
        };
        db.StudyAreas.Add(area);

        db.Cameras.Add(new Camera
        {
            CameraId = "CAM01",
            StudyAreaId = 1,
            Name = "Main Camera",
            FrameWidth = 640,
            FrameHeight = 480,
            Status = CameraStatus.Offline
        });

        db.Seats.AddRange(
            new Seat
            {
                SeatId = "A1",
                StudyAreaId = 1,
                CameraId = "CAM01",
                Label = "Desk A1",
                RectX = 40,
                RectY = 70,
                RectWidth = 160,
                RectHeight = 160,
                CurrentStatus = SeatStatus.Free,
                IsActive = true
            },
            new Seat
            {
                SeatId = "A2",
                StudyAreaId = 1,
                CameraId = "CAM01",
                Label = "Desk A2",
                RectX = 240,
                RectY = 70,
                RectWidth = 160,
                RectHeight = 160,
                CurrentStatus = SeatStatus.Free,
                IsActive = true
            });

        db.SaveChanges();
    }
}
