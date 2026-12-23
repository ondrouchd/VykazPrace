namespace VykazPrace.Api;

public sealed class AppUser
{
    public Guid Id { get; set; }
    public string Username { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Role { get; set; } = "Worker";
    public bool Active { get; set; } = true;
    public Guid SecurityStamp { get; set; } = Guid.NewGuid();
    public byte[]? ProfilePhoto { get; set; }
    public string? ProfilePhotoContentType { get; set; }
}

public sealed class WorkerCustomerAssignment
{
    public Guid WorkerId { get; set; }
    public Guid CustomerId { get; set; }
}

public sealed class ControllerWorkerAssignment
{
    public Guid ControllerId { get; set; }
    public Guid WorkerId { get; set; }
}

public sealed class Customer
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string? OfficialName { get; set; }
    public string Alias { get; set; } = "";
    public bool Active { get; set; } = true;
}

public sealed class WorkOrder
{
    public Guid Id { get; set; }
    public Guid CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public string Number { get; set; } = "";
    public string Task { get; set; } = "";
    public decimal EstimatedPrice { get; set; }
    public bool Approved { get; set; }
    public bool Active { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public Guid Version { get; set; } = Guid.NewGuid();
}

public sealed class WorkEntry
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public Guid CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public Guid? WorkOrderId { get; set; }
    public WorkOrder? WorkOrder { get; set; }
    public DateOnly Date { get; set; }
    public string Description { get; set; } = "";
    public decimal Hours { get; set; }
    public TimeOnly? StartTime { get; set; }
    public TimeOnly? EndTime { get; set; }
    public decimal? CalculatedHours { get; set; }
    public decimal ExtraHours { get; set; }
    public bool IsNonBillable { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public Guid Version { get; set; } = Guid.NewGuid();
}
