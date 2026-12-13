using Microsoft.AspNetCore.Identity;

namespace ExpenseTracker.Data.Model;

/// <summary>
/// An application user. The login is <see cref="IdentityUser{TKey}.UserName"/>; e-mail is not used.
/// </summary>
public class AppUser : IdentityUser<Guid>
{
    public MonobankConnection? MonobankConnection { get; set; }

    /// <summary>
    /// The version of the categorization code the user's operations were last categorized with.
    /// When the code changes (new MCC codes, rules work differently), the background worker
    /// categorizes the operations of users with an older version again.
    /// </summary>
    public int CategorizedVersion { get; set; }

    /// <summary>Grows with every change of the user's rules.</summary>
    public int RulesRevision { get; set; }
}
