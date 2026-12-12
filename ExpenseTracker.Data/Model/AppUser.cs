using Microsoft.AspNetCore.Identity;

namespace ExpenseTracker.Data.Model;

/// <summary>
/// An application user. The login is <see cref="IdentityUser{TKey}.UserName"/>; e-mail is not used.
/// </summary>
public class AppUser : IdentityUser<Guid>
{
    public MonobankConnection? MonobankConnection { get; set; }
}
