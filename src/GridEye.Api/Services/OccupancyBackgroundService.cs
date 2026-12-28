using GridEye.Core.Interfaces;

namespace GridEye.Api.Services;

/// <summary>
/// Periodically evaluates camera heartbeat timeouts (marking stale seats Unknown)
/// and persists OccupancySnapshots to SQL Server.
/// </summary>
public sealed class OccupancyBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly OccupancyCoordinator _coordinator;
    private readonly ILogger<OccupancyBackgroundService> _logger;
    private readonly TimeSpan _interval;

    public OccupancyBackgroundService(
        IServiceScopeFactory scopeFactory,
        OccupancyCoordinator coordinator,
        IConfiguration configuration,
        ILogger<OccupancyBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _coordinator = coordinator;
        _logger = logger;
        int seconds = configuration.GetValue<int?>("Occupancy:SnapshotIntervalSeconds") ?? 30;
        _interval = TimeSpan.FromSeconds(Math.Max(5, seconds));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var initScope = _scopeFactory.CreateScope();
            var initUow = initScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            await _coordinator.EnsureInitializedAsync(initUow, stoppingToken);
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Initial seat/alert hydration deferred until database is available.");
        }

        // Camera timeouts are checked often; snapshots are stored at the configured interval.
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        var nextSnapshotUtc = DateTimeOffset.UtcNow + _interval;
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var now = DateTimeOffset.UtcNow;
                bool snapshot = now >= nextSnapshotUtc;
                await _coordinator.RunPeriodicMaintenanceAsync(now, unitOfWork, snapshot, stoppingToken);
                if (snapshot) nextSnapshotUtc = now + _interval;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during periodic occupancy maintenance.");
            }
        }
    }
}
