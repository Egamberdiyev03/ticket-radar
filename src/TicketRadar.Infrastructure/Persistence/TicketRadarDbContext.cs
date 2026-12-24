using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Search;

namespace TicketRadar.Infrastructure.Persistence;

public class TicketRadarDbContext(DbContextOptions<TicketRadarDbContext> options) : DbContext(options)
{
    public DbSet<BotUser> Users => Set<BotUser>();
    public DbSet<Subscription> Subscriptions => Set<Subscription>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<DialogState> DialogStates => Set<DialogState>();
    public DbSet<Broadcast> Broadcasts => Set<Broadcast>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BotUser>(user =>
        {
            user.HasIndex(u => u.TelegramUserId).IsUnique();
            user.Property(u => u.Name).HasMaxLength(160);
            user.Property(u => u.Username).HasMaxLength(64);
        });

        modelBuilder.Entity<Broadcast>(broadcast => broadcast.Property(b => b.Text).HasMaxLength(4096));

        modelBuilder.Entity<Subscription>(subscription =>
        {
            subscription.Property(s => s.Transport).HasConversion<string>().HasMaxLength(16);
            subscription.Property(s => s.Status).HasConversion<string>().HasMaxLength(16);
            subscription.Property(s => s.FromCode).HasMaxLength(16);
            subscription.Property(s => s.ToCode).HasMaxLength(16);
            subscription.Property(s => s.FareClass).HasMaxLength(64);
            subscription.Property(s => s.MaxPrice).HasPrecision(18, 2);
            subscription.HasIndex(s => new { s.Status, s.TravelDate });
            subscription.HasOne(s => s.User).WithMany().HasForeignKey(s => s.UserId);
        });

        modelBuilder.Entity<Notification>(notification =>
        {
            notification.Property(n => n.Provider).HasMaxLength(64);
            notification.Property(n => n.OfferKey).HasMaxLength(256);
            notification.Property(n => n.Price).HasPrecision(18, 2);
            notification.Property(n => n.State).HasConversion<string>().HasMaxLength(16);
            notification.HasOne(n => n.Subscription).WithMany().HasForeignKey(n => n.SubscriptionId);

            // At most one open notification per offer: the database itself rules out repeats.
            notification.HasIndex(n => new { n.SubscriptionId, n.Provider, n.OfferKey })
                .IsUnique()
                .HasFilter("\"GoneAt\" IS NULL");
        });

        modelBuilder.Entity<DialogState>(state =>
        {
            state.HasKey(s => s.UserId);
            state.Property(s => s.UserId).ValueGeneratedNever();
            state.HasOne(s => s.User).WithOne().HasForeignKey<DialogState>(s => s.UserId);
            state.Property(s => s.Step).HasConversion<string>().HasMaxLength(16);
            state.Property(s => s.Draft).HasColumnType("jsonb").HasConversion(
                draft => JsonSerializer.Serialize(draft, JsonSerializerOptions.Web),
                json => JsonSerializer.Deserialize<SearchDraft>(json, JsonSerializerOptions.Web) ?? SearchDraft.Empty);
        });
    }
}
