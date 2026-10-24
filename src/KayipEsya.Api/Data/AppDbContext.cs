using KayipEsya.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<ItemReport> Reports => Set<ItemReport>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AppUser>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Email).HasMaxLength(254).IsRequired();
            e.Property(x => x.DisplayName).HasMaxLength(80).IsRequired();
            e.Property(x => x.PasswordHash).HasMaxLength(500).IsRequired();
        });

        modelBuilder.Entity<ItemReport>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.ReportType, x.Status, x.Category });
            e.Property(x => x.Category).HasMaxLength(60).IsRequired();
            e.Property(x => x.Title).HasMaxLength(120).IsRequired();
            e.Property(x => x.Description).HasMaxLength(2000).IsRequired();
            e.Property(x => x.Color).HasMaxLength(40);
            e.Property(x => x.Brand).HasMaxLength(60);
            e.Property(x => x.LocationText).HasMaxLength(140).IsRequired();
            e.HasOne(x => x.Owner)
                .WithMany(x => x.Reports)
                .HasForeignKey(x => x.OwnerId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
