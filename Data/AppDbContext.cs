using EarlyPayAPI.Models;
using Microsoft.EntityFrameworkCore;

namespace EarlyPayAPI.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<SalaryPrediction> SalaryPredictions => Set<SalaryPrediction>();
    public DbSet<EarlyAccessGrant> EarlyAccessGrants => Set<EarlyAccessGrant>();
    public DbSet<WebhookSubscription> WebhookSubscriptions => Set<WebhookSubscription>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(u => u.Id);
            entity.HasIndex(u => u.Email).IsUnique();
            entity.Property(u => u.Email).IsRequired().HasMaxLength(256);
            entity.Property(u => u.FullName).IsRequired().HasMaxLength(200);
        });

        modelBuilder.Entity<Account>(entity =>
        {
            entity.HasKey(a => a.Id);

            // Precision(18,4) avoids floating-point drift for currency values.
            entity.Property(a => a.Balance).HasPrecision(18, 4);
            entity.Property(a => a.AvailableBalance).HasPrecision(18, 4);

            entity.HasOne(a => a.User)
                  .WithOne(u => u.Account)
                  .HasForeignKey<Account>(a => a.UserId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Transaction>(entity =>
        {
            entity.HasKey(t => t.Id);
            entity.Property(t => t.Amount).HasPrecision(18, 4);

            // Store enums as strings so the DB is human-readable without a lookup table.
            entity.Property(t => t.Type).HasConversion<string>();
            entity.Property(t => t.Status).HasConversion<string>();

            entity.Property(t => t.SenderReference).HasMaxLength(200);

            // Composite index — salary detection filters on both columns.
            entity.HasIndex(t => new { t.AccountId, t.SenderReference });

            entity.HasOne(t => t.Account)
                  .WithMany(a => a.Transactions)
                  .HasForeignKey(t => t.AccountId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SalaryPrediction>(entity =>
        {
            entity.HasKey(sp => sp.Id);
            entity.Property(sp => sp.PredictedAmount).HasPrecision(18, 4);
            entity.Property(sp => sp.Status).HasConversion<string>();
            entity.Property(sp => sp.SenderReference).IsRequired().HasMaxLength(200);

            entity.HasOne(sp => sp.Account)
                  .WithMany(a => a.SalaryPredictions)
                  .HasForeignKey(sp => sp.AccountId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EarlyAccessGrant>(entity =>
        {
            entity.HasKey(g => g.Id);
            entity.Property(g => g.GrantedAmount).HasPrecision(18, 4);
            entity.Property(g => g.Status).HasConversion<string>();

            entity.HasOne(g => g.Account)
                  .WithMany(a => a.EarlyAccessGrants)
                  .HasForeignKey(g => g.AccountId)
                  .OnDelete(DeleteBehavior.Cascade);

            // One prediction can produce at most one grant.
            entity.HasOne(g => g.SalaryPrediction)
                  .WithOne(sp => sp.EarlyAccessGrant)
                  .HasForeignKey<EarlyAccessGrant>(g => g.SalaryPredictionId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<WebhookSubscription>(entity =>
        {
            entity.HasKey(ws => ws.Id);
            entity.Property(ws => ws.Url).IsRequired().HasMaxLength(2048);
            entity.Property(ws => ws.Events).IsRequired().HasColumnType("jsonb");

            entity.HasOne(ws => ws.User)
                  .WithMany(u => u.WebhookSubscriptions)
                  .HasForeignKey(ws => ws.UserId)
                  .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
