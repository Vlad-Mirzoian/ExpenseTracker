namespace ExpenseTracker.Web.Services;

public enum OperationStatus
{
    Succeeded,
    Invalid,
    NotFound,
}

/// <summary>
/// The outcome of a user action. <see cref="Error"/> is written for the user and can be shown as is.
/// </summary>
public sealed record OperationResult(OperationStatus Status, string? Error = null)
{
    public static OperationResult Ok { get; } = new(OperationStatus.Succeeded);

    public bool Succeeded => Status == OperationStatus.Succeeded;

    public static OperationResult Invalid(string error) => new(OperationStatus.Invalid, error);

    public static OperationResult NotFound(string error) => new(OperationStatus.NotFound, error);
}
