namespace ExpenseTracker.Web;

/// <summary>
/// The <c>Database</c> configuration section plus <c>ConnectionStrings:DefaultConnection</c>.
/// Read when first needed, so tests and tools can supply the values; validated at startup.
/// </summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    public const string MissingConnectionStringMessage =
        "ConnectionStrings:DefaultConnection не задано. Задайте його через dotnet user-secrets або змінну оточення ConnectionStrings__DefaultConnection (див. README).";

    /// <summary>Taken from <c>ConnectionStrings:DefaultConnection</c>.</summary>
    public string? ConnectionString { get; set; }

    /// <summary>Apply pending migrations before the app starts.</summary>
    public bool MigrateOnStartup { get; set; }
}
