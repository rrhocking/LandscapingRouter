using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using Microsoft.EntityFrameworkCore;

namespace LandscapingRouter.Infrastructure;

public class RoutingDbContext(DbContextOptions<RoutingDbContext> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Crew> Crews => Set<Crew>();
    public DbSet<Visit> Visits => Set<Visit>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<EmployeeAvailability> EmployeeAvailabilities => Set<EmployeeAvailability>();
    public DbSet<CrewProfile> CrewProfiles => Set<CrewProfile>();
    public DbSet<CrewAssignment> CrewAssignments => Set<CrewAssignment>();
    public DbSet<SavedVisitEdit> SavedVisitEdits => Set<SavedVisitEdit>();
    public DbSet<ConfirmedDay> ConfirmedDays => Set<ConfirmedDay>();
    public DbSet<HandPlacedStop> HandPlacedStops => Set<HandPlacedStop>();
    public DbSet<VisitOutcome> VisitOutcomes => Set<VisitOutcome>();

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

        modelBuilder.Entity<Employee>(e =>
        {
            e.HasKey(x => x.EmployeeId);
            e.Property(x => x.FirstName).IsRequired().HasMaxLength(50);
            e.Property(x => x.LastName).IsRequired().HasMaxLength(50);
            e.Property(x => x.JobTitle).IsRequired().HasMaxLength(50);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.Property(x => x.Email).HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(200);
            e.Ignore(x => x.FullName);

            // A person can work on one crew, or none. Removing a crew leaves its people unassigned.
            e.HasOne(x => x.Crew).WithMany().HasForeignKey(x => x.CrewId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(x => x.Availability).WithOne(a => a.Employee).HasForeignKey(a => a.EmployeeId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EmployeeAvailability>(e => e.HasIndex(a => new { a.EmployeeId, a.Day }));

        modelBuilder.Entity<CrewProfile>(e =>
        {
            e.HasKey(p => p.CrewId);
            e.Property(p => p.Color).IsRequired().HasMaxLength(20);
            e.Property(p => p.Notes).HasMaxLength(200);
            e.HasOne<Crew>().WithOne().HasForeignKey<CrewProfile>(p => p.CrewId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CrewAssignment>(e =>
        {
            e.HasOne<Employee>().WithMany().HasForeignKey(a => a.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Crew>().WithMany().HasForeignKey(a => a.CrewId).OnDelete(DeleteBehavior.Cascade);
            // One crew per person per day, enforced by the database as well as by the rules.
            e.HasIndex(a => new { a.Date, a.EmployeeId }).IsUnique();
        });

        modelBuilder.Entity<SavedVisitEdit>(e =>
        {
            e.Property(x => x.Notes).HasMaxLength(VisitEdits.MaxNoteLength);
            e.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
            // One saved change per customer per day, enforced by the database as well as by the rules.
            e.HasIndex(x => new { x.Date, x.CustomerId }).IsUnique();
        });

        modelBuilder.Entity<ConfirmedDay>(e => e.HasKey(x => x.Date));

        modelBuilder.Entity<HandPlacedStop>(e =>
        {
            e.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.Date, x.CustomerId }).IsUnique();
        });

        modelBuilder.Entity<VisitOutcome>(e =>
        {
            e.Property(x => x.Status).IsRequired().HasMaxLength(20);
            e.Property(x => x.Reason).HasMaxLength(OutcomeRules.MaxReasonLength);
            e.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.Date, x.CustomerId }).IsUnique();
        });

        modelBuilder.Entity<Visit>(e =>
        {
            e.Property(v => v.Status).HasConversion<string>().HasMaxLength(30);
            e.HasOne(v => v.Customer).WithMany().HasForeignKey(v => v.CustomerId);
            e.HasOne(v => v.Crew).WithMany().HasForeignKey(v => v.CrewId);
            e.HasIndex(v => new { v.Date, v.CrewId, v.Sequence });
        });
    }
}
