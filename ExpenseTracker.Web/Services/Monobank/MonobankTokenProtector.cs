using Microsoft.AspNetCore.DataProtection;

namespace ExpenseTracker.Web.Services.Monobank;

/// <summary>
/// Encrypts Monobank tokens for storage. The keys live in the database (see AppDbContext.DataProtectionKeys).
/// </summary>
public sealed class MonobankTokenProtector(IDataProtectionProvider provider)
{
    private readonly IDataProtector protector = provider.CreateProtector("ExpenseTracker.MonobankToken.v1");

    public string Protect(string token) => protector.Protect(token);

    /// <exception cref="System.Security.Cryptography.CryptographicException">The key is gone or the value was altered.</exception>
    public string Unprotect(string protectedToken) => protector.Unprotect(protectedToken);
}
