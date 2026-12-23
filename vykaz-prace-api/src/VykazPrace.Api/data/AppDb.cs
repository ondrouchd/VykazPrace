using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace VykazPrace.Api;

public sealed class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<WorkOrder> WorkOrders => Set<WorkOrder>();
    public DbSet<WorkEntry> Entries => Set<WorkEntry>();
    public DbSet<WorkerCustomerAssignment> WorkerCustomerAssignments => Set<WorkerCustomerAssignment>();
    public DbSet<ControllerWorkerAssignment> ControllerWorkerAssignments => Set<ControllerWorkerAssignment>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<AppUser>(entity =>
        {
            entity.ToTable("Users", table =>
                table.HasCheckConstraint("CK_Users_Role", "\"Role\" IN ('SuperAdmin', 'Controller', 'Worker')"));
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Username).HasMaxLength(100);
            entity.HasIndex(x => x.Username).IsUnique();
            entity.Property(x => x.DisplayName).HasMaxLength(200);
            entity.Property(x => x.Role).HasMaxLength(20);
        });
        model.Entity<Customer>(entity =>
        {
            entity.ToTable("Customers");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(200);
            entity.Property(x => x.OfficialName).HasMaxLength(200);
            entity.Property(x => x.Alias).HasMaxLength(20);
            entity.HasIndex(x => x.Alias).IsUnique();
        });
        model.Entity<WorkerCustomerAssignment>(entity =>
        {
            entity.ToTable("WorkerCustomerAssignments");
            entity.HasKey(x => new { x.WorkerId, x.CustomerId });
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.WorkerId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(x => x.CustomerId);
        });
        model.Entity<WorkOrder>(entity =>
        {
            entity.ToTable("Orders", table =>
                table.HasCheckConstraint("CK_Orders_EstimatedPrice", "\"EstimatedPrice\" > 0"));
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Number).HasMaxLength(100);
            entity.Property(x => x.Task).HasMaxLength(500);
            entity.Property(x => x.EstimatedPrice).HasPrecision(18, 2);
            entity.Property(x => x.Version).IsConcurrencyToken();
            entity.HasIndex(x => new { x.CustomerId, x.Number }).IsUnique();
            entity.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ControllerWorkerAssignment>(entity =>
        {
            entity.ToTable("ControllerWorkerAssignments");
            entity.HasKey(x => new { x.ControllerId, x.WorkerId });
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ControllerId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.WorkerId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(x => x.WorkerId);
        });
        model.Entity<WorkEntry>(entity =>
        {
            entity.ToTable("Entries", table =>
            {
                table.HasCheckConstraint("CK_Entries_Hours", "\"Hours\" > 0 AND \"Hours\" <= 24");
                table.HasCheckConstraint("CK_Entries_CalculatedHours",
                    "\"CalculatedHours\" IS NULL OR (\"CalculatedHours\" > 0 AND \"CalculatedHours\" <= 24)");
                table.HasCheckConstraint("CK_Entries_ExtraHours", "\"ExtraHours\" >= 0 AND \"ExtraHours\" <= 24");
                table.HasCheckConstraint("CK_Entries_TimeRange",
                    "(\"StartTime\" IS NULL AND \"EndTime\" IS NULL) OR (\"StartTime\" IS NOT NULL AND \"EndTime\" IS NOT NULL AND \"EndTime\" > \"StartTime\")");
            });
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Description).HasMaxLength(2000);
            entity.Property(x => x.Hours).HasPrecision(4, 2);
            entity.Property(x => x.CalculatedHours).HasPrecision(4, 2);
            entity.Property(x => x.ExtraHours).HasPrecision(4, 2).HasDefaultValue(0m);
            entity.Property(x => x.IsNonBillable).HasDefaultValue(false);
            entity.Property(x => x.Version).IsConcurrencyToken();
            entity.HasIndex(x => new { x.UserId, x.Date });
            entity.HasIndex(x => new { x.CustomerId, x.Date });
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.WorkOrder).WithMany().HasForeignKey(x => x.WorkOrderId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}

public sealed class DesignTimeDbFactory : IDesignTimeDbContextFactory<AppDb>
{
    public AppDb CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<AppDb>()
        .UseNpgsql(Environment.GetEnvironmentVariable("ConnectionStrings__Database")
            ?? "Host=localhost;Database=worklog;Username=worklog")
        .Options);
}
