using GridEye.Core.Interfaces;
using GridEye.Infrastructure.Persistence;
using GridEye.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GridEye.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddGridEyeInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("GridEyeDb")
            ?? throw new InvalidOperationException("Connection string 'GridEyeDb' is not configured.");

        services.AddDbContext<GridEyeDbContext>(options =>
            options.UseSqlServer(connectionString, sql =>
                sql.EnableRetryOnFailure(maxRetryCount: 3, maxRetryDelay: TimeSpan.FromSeconds(5), errorNumbersToAdd: null)));

        services.AddScoped<IStudyAreaRepository, StudyAreaRepository>();
        services.AddScoped<ICameraRepository, CameraRepository>();
        services.AddScoped<ISeatRepository, SeatRepository>();
        services.AddScoped<IOccupancyEventRepository, OccupancyEventRepository>();
        services.AddScoped<IOccupancySnapshotRepository, OccupancySnapshotRepository>();
        services.AddScoped<IAlertRepository, AlertRepository>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();

        return services;
    }
}
