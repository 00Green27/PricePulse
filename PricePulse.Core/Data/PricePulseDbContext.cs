using Microsoft.EntityFrameworkCore;
using PricePulse.Core.Domain.Entities;

namespace PricePulse.Core.Data;

public class PricePulseDbContext : DbContext
{
    public PricePulseDbContext(DbContextOptions<PricePulseDbContext> options)
        : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();
    public DbSet<TrackedItem> TrackedItems => Set<TrackedItem>();
    public DbSet<PriceSnapshot> PriceSnapshots => Set<PriceSnapshot>();
    public DbSet<NotificationRule> NotificationRules => Set<NotificationRule>();
    public DbSet<AlertHistory> AlertHistories => Set<AlertHistory>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(u => u.Id);
            entity.HasIndex(u => u.TelegramChatId);
            entity.HasIndex(u => u.Email);
        });

        modelBuilder.Entity<TrackedItem>(entity =>
        {
            entity.HasKey(t => t.Id);
            entity.Property(t => t.Title).IsRequired().HasMaxLength(500);
            entity.Property(t => t.Url).IsRequired();
            entity.Property(t => t.CanonicalUrl).IsRequired();
            entity.Property(t => t.Sku).HasMaxLength(100);
            entity.Property(t => t.CurrentPrice).HasPrecision(18, 2);
            entity.Property(t => t.OriginalPrice).HasPrecision(18, 2);

            entity.HasIndex(t => t.UserId);
            entity.HasIndex(t => new { t.UserId, t.IsActive });
            entity.HasIndex(t => new { t.Marketplace, t.Sku });

            entity.HasOne(t => t.User)
                .WithMany(u => u.TrackedItems)
                .HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PriceSnapshot>(entity =>
        {
            entity.HasKey(s => s.Id);
            entity.Property(s => s.Price).HasPrecision(18, 2);
            entity.Property(s => s.OriginalPrice).HasPrecision(18, 2);

            entity.HasIndex(s => new { s.TrackedItemId, s.RecordedAt });

            entity.HasOne(s => s.TrackedItem)
                .WithMany(t => t.Snapshots)
                .HasForeignKey(s => s.TrackedItemId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<NotificationRule>(entity =>
        {
            entity.HasKey(r => r.Id);
            entity.Property(r => r.TargetPrice).HasPrecision(18, 2);
            entity.Property(r => r.PercentDropThreshold).HasPrecision(5, 2);

            entity.HasIndex(r => new { r.TrackedItemId, r.IsActive });

            entity.HasOne(r => r.TrackedItem)
                .WithMany(t => t.NotificationRules)
                .HasForeignKey(r => r.TrackedItemId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AlertHistory>(entity =>
        {
            entity.HasKey(a => a.Id);
            entity.Property(a => a.TriggeredPrice).HasPrecision(18, 2);
            entity.Property(a => a.Channel).HasMaxLength(50);

            entity.HasIndex(a => new { a.UserId, a.SentAt });

            entity.HasOne(a => a.TrackedItem)
                .WithMany(t => t.AlertHistories)
                .HasForeignKey(a => a.TrackedItemId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(a => a.User)
                .WithMany(u => u.AlertHistories)
                .HasForeignKey(a => a.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        if (Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
        {
            foreach (var entityType in modelBuilder.Model.GetEntityTypes())
            {
                var properties = entityType.ClrType.GetProperties()
                    .Where(p => p.PropertyType == typeof(DateTimeOffset) || p.PropertyType == typeof(DateTimeOffset?));
                foreach (var property in properties)
                {
                    modelBuilder.Entity(entityType.ClrType)
                        .Property(property.Name)
                        .HasConversion(new Microsoft.EntityFrameworkCore.Storage.ValueConversion.DateTimeOffsetToStringConverter());
                }
            }
        }
    }
}
