namespace VykazPrace.Api;

public record LoginInput(string? Username, string? Password);
public record PasswordInput(string? CurrentPassword, string? NewPassword);
public record UserInput(string? Username, string? DisplayName, string? Password, string? Role = "Worker");
public record ResetPasswordInput(string? Password);
public record ActiveInput(bool Active);
public record CustomerInput(string? Name, string? Alias, bool Active = true, string? OfficialName = null);
public record CustomerAssignmentsInput(Guid[]? CustomerIds);
public record WorkerAssignmentsInput(Guid[]? WorkerIds);
public record WorkOrderInput(Guid CustomerId, string? Number, string? Task, decimal EstimatedPrice,
    bool Approved = false, bool Active = true, Guid? Version = null);
public record EntryInput(DateOnly Date, Guid CustomerId, string? Description, decimal Hours, Guid? Version = null,
    TimeOnly? StartTime = null, TimeOnly? EndTime = null, decimal ExtraHours = 0, Guid? WorkOrderId = null,
    bool? IsNonBillable = null);
public record HoursCorrectionInput(decimal Hours, Guid Version);
public record ControllerTimeUpdateInput(TimeOnly? StartTime, TimeOnly? EndTime, Guid Version);
public record ControllerExtraUpdateInput(decimal ExtraHours, Guid Version);
public record UserView(Guid Id, string Username, string DisplayName, string Role, bool Active)
{
    public static UserView From(AppUser user) => new(user.Id, user.Username, user.DisplayName, user.Role, user.Active);
}
public record WorkOrderView(Guid Id, Guid CustomerId, string CustomerName, string CustomerAlias, bool CustomerActive,
    string Number, string Task, decimal EstimatedPrice, bool Approved, bool Active, Guid Version)
{
    public static WorkOrderView From(WorkOrder order) => new(order.Id, order.CustomerId, order.Customer.Name,
        order.Customer.Alias, order.Customer.Active, order.Number, order.Task, order.EstimatedPrice,
        order.Approved, order.Active, order.Version);
}
public record EntryView(Guid Id, Guid UserId, string UserName, Guid CustomerId, string CustomerName,
    string CustomerAlias, bool CustomerActive, DateOnly Date, string Description, decimal Hours,
    TimeOnly? StartTime, TimeOnly? EndTime, decimal? CalculatedHours, decimal ExtraHours, Guid Version,
    Guid? WorkOrderId = null, string? WorkOrderNumber = null, string? Task = null, decimal? EstimatedPrice = null,
    bool IsNonBillable = false);
public record DailyWorkEntry(DateOnly Date, Guid UserId, string UserName, decimal Hours);
public record DailyWorkSummary(DateOnly Date, Guid UserId, string UserName, decimal Hours);
public record ReportRow(DateOnly Date, Guid UserId, Guid CustomerId, string Alias, string CustomerName,
    string Description, decimal Hours, string? OfficialName = null);
public record TaskReportRow(DateOnly Date, TimeOnly? StartTime, TimeOnly? EndTime, string Alias,
    string? WorkOrderNumber, string Task, string Description, decimal Hours, decimal? EstimatedPrice,
    Guid? WorkOrderId);
