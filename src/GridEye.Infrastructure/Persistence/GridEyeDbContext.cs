using GridEye.Core.Enums;
using GridEye.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace GridEye.Infrastructure.Persistence;

/// <summary>
/// Entity Framework Core DbContext mapped to the GridEyeDb SQL Server schema.
/// </summary>
public class GridEyeDbContext : DbContext
{
    public GridEyeDbContext(DbContextOptions<GridEyeDbContext> options) : base(options)
    {
    }

    public DbSet<StudyArea> StudyAreas => Set<StudyArea>();
    public DbSet<Camera> Cameras => Set<Camera>();
    public DbSet<Seat> Seats => Set<Seat>();
    public DbSet<OccupancyEvent> OccupancyEvents => Set<OccupancyEvent>();
    public DbSet<OccupancySnapshot> OccupancySnapshots => Set<OccupancySnapshot>();
    public DbSet<Alert> Alerts => Set<Alert>();
    public DbSet<StaffUser> StaffUsers => Set<StaffUser>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        var utcDateTimeConverter = new ValueConverter<DateTimeOffset, DateTime>(
            v => v.UtcDateTime,
            v => new DateTimeOffset(DateTime.SpecifyKind(v, DateTimeKind.Utc)));

        var nullableUtcDateTimeConverter = new ValueConverter<DateTimeOffset?, DateTime?>(
            v => v.HasValue ? v.Value.UtcDateTime : null,
            v => v.HasValue ? new DateTimeOffset(DateTime.SpecifyKind(v.Value, DateTimeKind.Utc)) : null);

        var confidenceConverter = new ValueConverter<double?, decimal?>(
            v => v.HasValue ? Math.Round((decimal)v.Value, 3, MidpointRounding.AwayFromZero) : null,
            v => v.HasValue ? (double)v.Value : null);

        // Table from database/05_identity_schema.sql; unused columns keep their SQL defaults.
        modelBuilder.Entity<StaffUser>(entity =>
        {
            entity.ToTable("AspNetUsers");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasMaxLength(450);
            entity.Property(e => e.UserName).HasMaxLength(256).IsRequired();
            entity.Property(e => e.NormalizedUserName).HasMaxLength(256).IsRequired();
            entity.Property(e => e.FullName).HasMaxLength(150).IsRequired();
            entity.HasIndex(e => e.NormalizedUserName).IsUnique();
        });

        modelBuilder.Entity<StudyArea>(entity =>
        {
            entity.ToTable("StudyAreas");
            entity.HasKey(e => e.StudyAreaId);
            entity.Property(e => e.StudyAreaId).ValueGeneratedOnAdd();
            entity.Property(e => e.AreaCode).HasMaxLength(32).IsRequired();
            entity.HasIndex(e => e.AreaCode).IsUnique();
            entity.Property(e => e.Name).HasMaxLength(100).IsRequired();
            entity.Property(e => e.Floor).HasMaxLength(50);
            entity.Property(e => e.CreatedAtUtc)
                .HasColumnType("datetime2(3)")
                .HasConversion(utcDateTimeConverter);
        });

        modelBuilder.Entity<Camera>(entity =>
        {
            entity.ToTable("Cameras");
            entity.HasKey(e => e.CameraId);
            entity.Property(e => e.CameraId).HasMaxLength(32).IsRequired();
            entity.Property(e => e.Name).HasMaxLength(100).IsRequired();
            entity.Property(e => e.LocationDescription).HasMaxLength(200);
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .HasConversion<string>()
                .IsRequired();
            entity.Property(e => e.LastHeartbeatUtc)
                .HasColumnType("datetime2(3)")
                .HasConversion(nullableUtcDateTimeConverter);
            entity.Property(e => e.CreatedAtUtc)
                .HasColumnType("datetime2(3)")
                .HasConversion(utcDateTimeConverter);

            entity.HasOne<StudyArea>()
                .WithMany()
                .HasForeignKey(e => e.StudyAreaId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Seat>(entity =>
        {
            entity.ToTable("Seats");
            entity.HasKey(e => e.SeatId);
            entity.Property(e => e.SeatId).HasMaxLength(32).IsRequired();
            entity.Property(e => e.CameraId).HasMaxLength(32).IsRequired();
            entity.Property(e => e.Label).HasMaxLength(50).IsRequired();
            entity.Property(e => e.NormX).HasColumnType("decimal(6,5)");
            entity.Property(e => e.NormY).HasColumnType("decimal(6,5)");
            entity.Property(e => e.NormWidth).HasColumnType("decimal(6,5)");
            entity.Property(e => e.NormHeight).HasColumnType("decimal(6,5)");
            entity.Property(e => e.CurrentStatus)
                .HasMaxLength(32)
                .HasConversion<string>()
                .IsRequired();
            entity.Property(e => e.StatusChangedAtUtc)
                .HasColumnType("datetime2(3)")
                .HasConversion(utcDateTimeConverter);
            entity.Property(e => e.LastUpdatedUtc)
                .HasColumnType("datetime2(3)")
                .HasConversion(utcDateTimeConverter);

            entity.HasOne<StudyArea>()
                .WithMany()
                .HasForeignKey(e => e.StudyAreaId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<Camera>()
                .WithMany()
                .HasForeignKey(e => e.CameraId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OccupancyEvent>(entity =>
        {
            // Inform EF Core SQL Server provider about the append-only trigger so inserts avoid bare OUTPUT clauses.
            entity.ToTable("OccupancyEvents", tb => tb.HasTrigger("TR_OccupancyEvents_PreventModify"));
            entity.HasKey(e => e.EventId);
            entity.Property(e => e.EventId).ValueGeneratedOnAdd();
            entity.Property(e => e.SeatId).HasMaxLength(32).IsRequired();
            entity.Property(e => e.CameraId).HasMaxLength(32).IsRequired();
            entity.Property(e => e.PreviousStatus)
                .HasMaxLength(32)
                .HasConversion<string>()
                .IsRequired();
            entity.Property(e => e.NewStatus)
                .HasMaxLength(32)
                .HasConversion<string>()
                .IsRequired();
            entity.Property(e => e.Confidence)
                .HasColumnType("decimal(4,3)")
                .HasConversion(confidenceConverter);
            entity.Property(e => e.Reason).HasMaxLength(200);
            entity.Property(e => e.RecordedAtUtc)
                .HasColumnType("datetime2(3)")
                .HasConversion(utcDateTimeConverter);

            entity.HasOne<Seat>()
                .WithMany()
                .HasForeignKey(e => e.SeatId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<Camera>()
                .WithMany()
                .HasForeignKey(e => e.CameraId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OccupancySnapshot>(entity =>
        {
            entity.ToTable("OccupancySnapshots");
            entity.HasKey(e => e.SnapshotId);
            entity.Property(e => e.SnapshotId).ValueGeneratedOnAdd();
            entity.Property(e => e.CameraId).HasMaxLength(32).IsRequired();
            entity.Property(e => e.RecordedAtUtc)
                .HasColumnType("datetime2(3)")
                .HasConversion(utcDateTimeConverter);

            entity.HasOne<Camera>()
                .WithMany()
                .HasForeignKey(e => e.CameraId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<StudyArea>()
                .WithMany()
                .HasForeignKey(e => e.StudyAreaId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Alert>(entity =>
        {
            entity.ToTable("Alerts");
            entity.HasKey(e => e.AlertId);
            entity.Property(e => e.AlertId).ValueGeneratedOnAdd();
            entity.Property(e => e.SeatId).HasMaxLength(32).IsRequired();
            entity.Property(e => e.CameraId).HasMaxLength(32).IsRequired();
            entity.Property(e => e.AlertType)
                .HasMaxLength(50)
                .HasConversion<string>()
                .IsRequired();
            entity.Property(e => e.Severity)
                .HasMaxLength(20)
                .HasConversion<string>()
                .IsRequired();
            entity.Property(e => e.SeverityScore)
                .HasColumnType("tinyint");
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .HasConversion<string>()
                .IsRequired();
            entity.Property(e => e.Description).HasMaxLength(300).IsRequired();
            entity.Property(e => e.DetectedItemClass).HasMaxLength(50);
            entity.Property(e => e.Confidence)
                .HasColumnType("decimal(4,3)")
                .HasConversion(confidenceConverter);
            entity.Property(e => e.RecordedAtUtc)
                .HasColumnType("datetime2(3)")
                .HasConversion(utcDateTimeConverter);
            entity.Property(e => e.VerifiedBy).HasMaxLength(100);
            entity.Property(e => e.VerifiedAtUtc)
                .HasColumnType("datetime2(3)")
                .HasConversion(nullableUtcDateTimeConverter);
            entity.Property(e => e.ResolutionNotes).HasMaxLength(300);

            entity.HasOne<Seat>()
                .WithMany()
                .HasForeignKey(e => e.SeatId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<Camera>()
                .WithMany()
                .HasForeignKey(e => e.CameraId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnsureAppendOnlyOccupancyEvents();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        EnsureAppendOnlyOccupancyEvents();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void EnsureAppendOnlyOccupancyEvents()
    {
        var invalidEntry = ChangeTracker.Entries<OccupancyEvent>()
            .FirstOrDefault(e => e.State is EntityState.Modified or EntityState.Deleted);

        if (invalidEntry is not null)
        {
            throw new InvalidOperationException(
                "OccupancyEvents is append-only; historical occupancy records cannot be updated or deleted.");
        }
    }
}
