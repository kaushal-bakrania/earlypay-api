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
        // ── User ──────────────────────────────────────────────────────────────
        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(u => u.Id);
            entity.HasIndex(u => u.Email).IsUnique();
            entity.Property(u => u.Email).IsRequired().HasMaxLength(256);
            entity.Property(u => u.FullName).IsRequired().HasMaxLength(200);
        });

        // ── Account ───────────────────────────────────────────────────────────
        modelBuilder.Entity<Account>(entity =>
        {
            entity.HasKey(a => a.Id);

            // Precision(18,4) gives us 14 digits before the decimal, 4 after —
            // enough for any realistic GBP balance while avoiding floating-point drift
            entity.Property(a => a.Balance).HasPrecision(18, 4);
            entity.Property(a => a.AvailableBalance).HasPrecision(18, 4);

            // One user → one account (1:1)
            entity.HasOne(a => a.User)
                  .WithOne(u => u.Account)
                  .HasForeignKey<Account>(a => a.UserId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        // ── Transaction ───────────────────────────────────────────────────────
        modelBuilder.Entity<Transaction>(entity =>
        {
            entity.HasKey(t => t.Id);
            entity.Property(t => t.Amount).HasPrecision(18, 4);

            // Store enums as strings so the DB is readable without a lookup table
            entity.Property(t => t.Type).HasConversion<string>();
            entity.Property(t => t.Status).HasConversion<string>();

            entity.Property(t => t.SenderReference).HasMaxLength(200);

            // Index on (AccountId, SenderReference) — salary detection queries on both
            entity.HasIndex(t => new { t.AccountId, t.SenderReference });

            entity.HasOne(t => t.Account)
                  .WithMany(a => a.Transactions)
                  .HasForeignKey(t => t.AccountId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        // ── SalaryPrediction ──────────────────────────────────────────────────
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

        // ── EarlyAccessGrant ──────────────────────────────────────────────────
        modelBuilder.Entity<EarlyAccessGrant>(entity =>
        {
            entity.HasKey(g => g.Id);
            entity.Property(g => g.GrantedAmount).HasPrecision(18, 4);
            entity.Property(g => g.Status).HasConversion<string>();

            entity.HasOne(g => g.Account)
                  .WithMany(a => a.EarlyAccessGrants)
                  .HasForeignKey(g => g.AccountId)
                  .OnDelete(DeleteBehavior.Cascade);

            // 1:1 with SalaryPrediction — one prediction can generate at most one grant
            entity.HasOne(g => g.SalaryPrediction)
                  .WithOne(sp => sp.EarlyAccessGrant)
                  .HasForeignKey<EarlyAccessGrant>(g => g.SalaryPredictionId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        // ── WebhookSubscription ───────────────────────────────────────────────
        modelBuilder.Entity<WebhookSubscription>(entity =>
        {
            entity.HasKey(ws => ws.Id);
            entity.Property(ws => ws.Url).IsRequired().HasMaxLength(2048);

            // Events is stored as a JSON string — Postgres will treat it as text
            // We validate the content in the service layer, not here
            entity.Property(ws => ws.Events).IsRequired().HasColumnType("jsonb");

            entity.HasOne(ws => ws.User)
                  .WithMany(u => u.WebhookSubscriptions)
                  .HasForeignKey(ws => ws.UserId)
                  .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
