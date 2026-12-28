using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GridEye.Api.DTOs;

namespace GridEye.IntegrationTests;

public class ApiIntegrationTests
{
    private static HttpRequestMessage CreateAuthorizedIngestRequest(CameraFrameDto payload)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/camera/ingest")
        {
            Content = JsonContent.Create(payload)
        };
        request.Headers.Add("X-Api-Key", GridEyeWebApplicationFactory.TestApiKey);
        return request;
    }

    [Fact]
    public async Task HealthAndSwagger_Return200WithoutApiKey_AndIncludeCorrelationId()
    {
        await using var factory = new GridEyeWebApplicationFactory();
        using var client = factory.CreateClient();

        var healthResponse = await client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, healthResponse.StatusCode);
        Assert.True(healthResponse.Headers.Contains("X-Correlation-ID"));

        var swaggerResponse = await client.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.OK, swaggerResponse.StatusCode);
    }

    [Fact]
    public async Task Ingest_Returns401_WhenApiKeyMissingOrInvalid()
    {
        await using var factory = new GridEyeWebApplicationFactory();
        using var client = factory.CreateClient();

        var payload = new CameraFrameDto
        {
            SchemaVersion = 1,
            CameraId = "CAM01",
            Timestamp = DateTimeOffset.UtcNow,
            FrameNumber = 1,
            FrameWidth = 640,
            FrameHeight = 480
        };

        var missingKeyResp = await client.PostAsJsonAsync("/api/camera/ingest", payload);
        Assert.Equal(HttpStatusCode.Unauthorized, missingKeyResp.StatusCode);

        var badKeyReq = new HttpRequestMessage(HttpMethod.Post, "/api/camera/ingest")
        {
            Content = JsonContent.Create(payload)
        };
        badKeyReq.Headers.Add("X-Api-Key", "wrong-key");
        var badKeyResp = await client.SendAsync(badKeyReq);
        Assert.Equal(HttpStatusCode.Unauthorized, badKeyResp.StatusCode);
    }

    [Fact]
    public async Task Ingest_Returns400OnInvalidPayload_And404OnUnknownCameraOrSeat()
    {
        await using var factory = new GridEyeWebApplicationFactory();
        using var client = factory.CreateClient();

        // 400: negative frame number & invalid bounding box
        var invalidPayload = new CameraFrameDto
        {
            SchemaVersion = 1,
            CameraId = "CAM01",
            Timestamp = DateTimeOffset.UtcNow,
            FrameNumber = -5,
            FrameWidth = 640,
            FrameHeight = 480
        };
        var badResp = await client.SendAsync(CreateAuthorizedIngestRequest(invalidPayload));
        Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);

        // 404: unknown camera
        var unknownCamPayload = new CameraFrameDto
        {
            SchemaVersion = 1,
            CameraId = "CAM99",
            Timestamp = DateTimeOffset.UtcNow,
            FrameNumber = 1,
            FrameWidth = 640,
            FrameHeight = 480
        };
        var notFoundCamResp = await client.SendAsync(CreateAuthorizedIngestRequest(unknownCamPayload));
        Assert.Equal(HttpStatusCode.NotFound, notFoundCamResp.StatusCode);

        // 404: unknown seat referenced in detection
        var unknownSeatPayload = new CameraFrameDto
        {
            SchemaVersion = 1,
            CameraId = "CAM01",
            Timestamp = DateTimeOffset.UtcNow,
            FrameNumber = 2,
            FrameWidth = 640,
            FrameHeight = 480,
            People =
            [
                new PersonDetectionDto
                {
                    TrackId = 1,
                    Confidence = 0.9,
                    SeatId = "Z99",
                    BoundingBox = new BoundingBoxDto { X = 10, Y = 10, Width = 50, Height = 100 }
                }
            ]
        };
        var notFoundSeatResp = await client.SendAsync(CreateAuthorizedIngestRequest(unknownSeatPayload));
        Assert.Equal(HttpStatusCode.NotFound, notFoundSeatResp.StatusCode);
    }

    [Fact]
    public async Task Ingest_Returns429_WhenRateLimitExceeded()
    {
        await using var factory = new GridEyeWebApplicationFactory(new Dictionary<string, string?>
        {
            ["RateLimiting:PermitLimit"] = "2",
            ["RateLimiting:WindowSeconds"] = "60"
        });
        using var client = factory.CreateClient();

        var now = DateTimeOffset.UtcNow;

        for (int i = 1; i <= 2; i++)
        {
            var okResp = await client.SendAsync(CreateAuthorizedIngestRequest(new CameraFrameDto
            {
                SchemaVersion = 1,
                CameraId = "CAM01",
                Timestamp = now.AddMilliseconds(i * 10),
                FrameNumber = i,
                FrameWidth = 640,
                FrameHeight = 480
            }));
            Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);
        }

        var throttledResp = await client.SendAsync(CreateAuthorizedIngestRequest(new CameraFrameDto
        {
            SchemaVersion = 1,
            CameraId = "CAM01",
            Timestamp = now.AddMilliseconds(30),
            FrameNumber = 3,
            FrameWidth = 640,
            FrameHeight = 480
        }));
        Assert.Equal(HttpStatusCode.TooManyRequests, throttledResp.StatusCode);
    }

    [Fact]
    public async Task EndToEndFlow_IngestTransitionsSeat_RaisesAlert_AndStaffVerifiesAlert()
    {
        await using var factory = new GridEyeWebApplicationFactory();
        using var client = await factory.CreateStaffClientAsync();

        var t0 = DateTimeOffset.UtcNow.AddSeconds(-20);

        // 1. Person occupies seat A1 across hysteresis window (OccupiedConfirmSeconds = 2)
        var personOnA1 = new PersonDetectionDto
        {
            TrackId = 12,
            Confidence = 0.94,
            SeatId = "A1",
            BoundingBox = new BoundingBoxDto { X = 60, Y = 80, Width = 100, Height = 140 }
        };

        var r1 = await client.SendAsync(CreateAuthorizedIngestRequest(new CameraFrameDto
        {
            SchemaVersion = 1,
            CameraId = "CAM01",
            Timestamp = t0,
            FrameNumber = 100,
            FrameWidth = 640,
            FrameHeight = 480,
            People = [personOnA1]
        }));
        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);

        var r2 = await client.SendAsync(CreateAuthorizedIngestRequest(new CameraFrameDto
        {
            SchemaVersion = 1,
            CameraId = "CAM01",
            Timestamp = t0.AddSeconds(3),
            FrameNumber = 105,
            FrameWidth = 640,
            FrameHeight = 480,
            People = [personOnA1]
        }));
        Assert.Equal(HttpStatusCode.OK, r2.StatusCode);

        var r2Json = await r2.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, r2Json.GetProperty("transitionsCommitted").GetInt32());

        // Verify seat A1 is now Occupied via GET /api/seats/A1
        var seatResp = await client.GetAsync("/api/seats/A1");
        Assert.Equal(HttpStatusCode.OK, seatResp.StatusCode);
        var seatJson = await seatResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Occupied", seatJson.GetProperty("currentStatus").GetString());

        // 2. Person leaves, backpack stays on A1 past ItemsLeftBehindConfirmSeconds (3s)
        var bagOnA1 = new ObjectDetectionDto
        {
            ClassName = "backpack",
            Confidence = 0.91,
            SeatId = "A1",
            BoundingBox = new BoundingBoxDto { X = 80, Y = 120, Width = 60, Height = 70 }
        };

        await client.SendAsync(CreateAuthorizedIngestRequest(new CameraFrameDto
        {
            SchemaVersion = 1,
            CameraId = "CAM01",
            Timestamp = t0.AddSeconds(5),
            FrameNumber = 110,
            FrameWidth = 640,
            FrameHeight = 480,
            Objects = [bagOnA1]
        }));

        var rAlert = await client.SendAsync(CreateAuthorizedIngestRequest(new CameraFrameDto
        {
            SchemaVersion = 1,
            CameraId = "CAM01",
            Timestamp = t0.AddSeconds(9),
            FrameNumber = 120,
            FrameWidth = 640,
            FrameHeight = 480,
            Objects = [bagOnA1]
        }));
        Assert.Equal(HttpStatusCode.OK, rAlert.StatusCode);

        var rAlertJson = await rAlert.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, rAlertJson.GetProperty("alertsRaised").GetInt32());

        // 3. Check GET /api/alerts returns the open alert
        var alertsResp = await client.GetAsync("/api/alerts");
        Assert.Equal(HttpStatusCode.OK, alertsResp.StatusCode);
        var alerts = await alertsResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, alerts.GetArrayLength());
        long alertId = alerts[0].GetProperty("alertId").GetInt64();

        using var anonymous = factory.CreateClient();
        var noLogin = await anonymous.PostAsJsonAsync($"/api/alerts/{alertId}/verify", new AlertActionRequestDto());
        Assert.Equal(HttpStatusCode.Unauthorized, noLogin.StatusCode);

        // 4. Staff verifies the alert -> 200 OK; second verification -> 409 Conflict
        var verifyResp = await client.PostAsJsonAsync($"/api/alerts/{alertId}/verify", new AlertActionRequestDto
        {
            Notes = "Secured backpack at reception."
        });
        Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);
        var verifiedJson = await verifyResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Verified", verifiedJson.GetProperty("status").GetString());
        Assert.Equal(GridEyeWebApplicationFactory.StaffUser, verifiedJson.GetProperty("verifiedBy").GetString());

        var conflictResp = await client.PostAsJsonAsync($"/api/alerts/{alertId}/dismiss", new AlertActionRequestDto
        {
            Notes = "Duplicate action"
        });
        Assert.Equal(HttpStatusCode.Conflict, conflictResp.StatusCode);

        // 5. Verify history and analytics endpoints return 200 OK
        var eventsResp = await client.GetAsync("/api/history/events?seatId=A1");
        Assert.Equal(HttpStatusCode.OK, eventsResp.StatusCode);
        var eventsJson = await eventsResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(eventsJson.GetArrayLength() >= 2);

        var windowResp = await client.GetAsync("/api/analytics/window");
        Assert.Equal(HttpStatusCode.OK, windowResp.StatusCode);

        var peakResp = await client.GetAsync("/api/analytics/peak-hours");
        Assert.Equal(HttpStatusCode.OK, peakResp.StatusCode);

        var dailyResp = await client.GetAsync("/api/analytics/daily");
        Assert.Equal(HttpStatusCode.OK, dailyResp.StatusCode);
    }

    [Fact]
    public async Task Alert_IsResolvedAutomatically_WhenOwnerReturns()
    {
        await using var factory = new GridEyeWebApplicationFactory();
        using var client = await factory.CreateStaffClientAsync();
        var t0 = DateTimeOffset.UtcNow.AddSeconds(-30);
        var box = new BoundingBoxDto { X = 80, Y = 120, Width = 60, Height = 70 };

        async Task Send(int second, bool person)
        {
            var frame = new CameraFrameDto
            {
                SchemaVersion = 1, CameraId = "CAM01", Timestamp = t0.AddSeconds(second),
                FrameNumber = second, FrameWidth = 640, FrameHeight = 480,
                People = person ? [new PersonDetectionDto { Confidence = 0.9, SeatId = "A1", BoundingBox = box }] : [],
                Objects = person ? [] : [new ObjectDetectionDto { ClassName = "backpack", Confidence = 0.9, SeatId = "A1", BoundingBox = box }]
            };
            var response = await client.SendAsync(CreateAuthorizedIngestRequest(frame));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        await Send(0, false);
        await Send(5, false);
        var open = await client.GetFromJsonAsync<JsonElement>("/api/alerts");
        Assert.Equal(1, open.GetArrayLength());

        await Send(10, true);
        await Send(15, true);
        var after = await client.GetFromJsonAsync<JsonElement>("/api/alerts");
        Assert.Equal(0, after.GetArrayLength());
    }

    [Fact]
    public async Task SeatsCalibrate_UpdatesRectanglesAndPersists()
    {
        await using var factory = new GridEyeWebApplicationFactory();
        using var client = await factory.CreateStaffClientAsync();

        using var anonymous = factory.CreateClient();
        var unauthorized = await anonymous.PutAsJsonAsync("/api/seats/calibrate", new SeatCalibrationRequestDto { CameraId = "CAM01" });
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        client.DefaultRequestHeaders.Add("X-Api-Key", GridEyeWebApplicationFactory.TestApiKey);

        var calResp = await client.PutAsJsonAsync("/api/seats/calibrate", new SeatCalibrationRequestDto
        {
            CameraId = "CAM01",
            Seats =
            [
                new CalibratedSeatDto
                {
                    SeatId = "A3",
                    Label = "Desk A3",
                    RectX = 440,
                    RectY = 70,
                    RectWidth = 150,
                    RectHeight = 150
                }
            ]
        });

        Assert.Equal(HttpStatusCode.OK, calResp.StatusCode);

        var seatA3Resp = await client.GetAsync("/api/seats/A3");
        Assert.Equal(HttpStatusCode.OK, seatA3Resp.StatusCode);
    }

    private static object Credentials(string password) => new { userName = GridEyeWebApplicationFactory.StaffUser, password };

    [Fact]
    public async Task Data_RequiresSignIn_AndTemporaryPasswordMustBeChanged()
    {
        await using var factory = new GridEyeWebApplicationFactory();
        using var client = factory.CreateClient();
        foreach (var path in new[] { "/api/seats", "/api/alerts", "/api/camera", "/api/camera/latest", "/api/history/events", "/api/analytics/daily", "/api/auth/me" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path)).StatusCode);

        var temporary = await factory.CreateAccountAsync();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/login", Credentials(temporary))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/alerts")).StatusCode);

        var tooShort = await client.PostAsJsonAsync("/api/auth/change-password", new { currentPassword = temporary, newPassword = "short" });
        Assert.Equal(HttpStatusCode.BadRequest, tooShort.StatusCode);
        var changed = await client.PostAsJsonAsync("/api/auth/change-password",
            new { currentPassword = temporary, newPassword = GridEyeWebApplicationFactory.StaffPassword });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/alerts")).StatusCode);

        await client.PostAsJsonAsync("/api/auth/logout", new { });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/alerts")).StatusCode);
    }

    [Fact]
    public async Task Login_LocksAccountAfterRepeatedFailures()
    {
        await using var factory = new GridEyeWebApplicationFactory();
        using var client = factory.CreateClient();
        var temporary = await factory.CreateAccountAsync();
        for (int i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/login", Credentials("wrong"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/login", Credentials(temporary))).StatusCode);
    }

    [Fact]
    public async Task DisablingAccount_EndsExistingSession()
    {
        await using var factory = new GridEyeWebApplicationFactory();
        using var client = await factory.CreateStaffClientAsync();
        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<GridEye.Api.Auth.StaffAccounts>()
                .SetActiveAsync(GridEyeWebApplicationFactory.StaffUser, false);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/alerts")).StatusCode);
    }

    [Fact]
    public async Task CameraService_CanReadSeatsWithApiKey_ButNotAlerts()
    {
        await using var factory = new GridEyeWebApplicationFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", GridEyeWebApplicationFactory.TestApiKey);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/seats")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/alerts")).StatusCode);
    }

    [Fact]
    public async Task ImportUsers_CreatesAccountsFromUniversityCsv()
    {
        await using var factory = new GridEyeWebApplicationFactory();
        using var client = factory.CreateClient();
        var csv = Path.GetTempFileName();
        await File.WriteAllLinesAsync(csv, new[] { "username,full name", "lib.a,Ayesha Khan", "lib.b,\"Bilal Ahmed\"" });
        try
        {
            string[] args = ["import-users", csv];
            Assert.Equal(0, await GridEye.Api.Auth.UserCommands.RunAsync(factory.Services, args));
            Assert.Equal(1, await GridEye.Api.Auth.UserCommands.RunAsync(factory.Services, args)); // duplicates are refused
        }
        finally { File.Delete(csv); }
    }
}
