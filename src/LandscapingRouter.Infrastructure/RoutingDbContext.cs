using LandscapingRouter.Domain;
using Microsoft.EntityFrameworkCore;

namespace LandscapingRouter.Infrastructure;

public class RoutingDbContext(DbContextOptions<RoutingDbContext> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Crew> Crews => Set<Crew>();
    public DbSet<Visit> Visits => Set<Visit>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Keep the mapping provider-neutral so the same model works on SQLite and SQL Server.
        modelBuilder.Entity<Customer>(e =>
        {
            e.Property(c => c.Name).IsRequired().HasMaxLength(120);
            e.Property(c => c.Address).IsRequired().HasMaxLength(250);
            e.Property(c => c.Notes).HasMaxLength(500);
            e.Property(c => c.Frequency).HasConversion<string>().HasMaxLength(30);
            e.Property(c => c.Kind).HasConversion<string>().HasMaxLength(30);
        });

        modelBuilder.Entity<Crew>(e => e.Property(c => c.Name).IsRequired().HasMaxLength(80));

        modelBuilder.Entity<Visit>(e =>
        {
            e.Property(v => v.Status).HasConversion<string>().HasMaxLength(30);
            e.HasOne(v => v.Customer).WithMany().HasForeignKey(v => v.CustomerId);
            e.HasOne(v => v.Crew).WithMany().HasForeignKey(v => v.CrewId);
            e.HasIndex(v => new { v.Date, v.CrewId, v.Sequence });
        });
    }
}
