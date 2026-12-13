using ExpenseTracker.Data.Model;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options), IDataProtectionKeyContext
{
    public DbSet<MonobankConnection> MonobankConnections => Set<MonobankConnection>();

    public DbSet<BankAccount> BankAccounts => Set<BankAccount>();

    public DbSet<MonobankWebhookEvent> MonobankWebhookEvents => Set<MonobankWebhookEvent>();

    public DbSet<Category> Categories => Set<Category>();

    public DbSet<Group> Groups => Set<Group>();

    public DbSet<GroupCategory> GroupCategories => Set<GroupCategory>();

    public DbSet<CategoryRule> CategoryRules => Set<CategoryRule>();

    public DbSet<Transaction> Transactions => Set<Transaction>();

    /// <summary>
    /// ASP.NET Core Data Protection keys. They are kept in the database so that cookies and the
    /// encrypted Monobank tokens survive restarts and work on every app instance.
    /// </summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<MonobankConnection>(connection =>
        {
            connection.HasKey(c => c.UserId);
            connection.HasOne(c => c.User)
                .WithOne(u => u.MonobankConnection)
                .HasForeignKey<MonobankConnection>(c => c.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            // The background sync must not save the result of a request made with a token the
            // user has just replaced (e.g. «token rejected» over the new one).
            connection.Property(c => c.ProtectedToken).IsConcurrencyToken();
            connection.Property(c => c.ClientId).HasMaxLength(MonobankConnection.ClientIdMaxLength);
            connection.HasIndex(c => c.ClientId).IsUnique();
            connection.Property(c => c.ClientName).HasMaxLength(MonobankConnection.ClientNameMaxLength);
            connection.Property(c => c.LastError).HasMaxLength(MonobankConnection.LastErrorMaxLength);
            connection.Property(c => c.WebhookSecretHash).HasMaxLength(64);
            connection.Property(c => c.WebhookBaseUrl).HasMaxLength(500);
            connection.HasIndex(c => c.WebhookSecretHash).IsUnique();
            // The background sync looks for connections whose next request is due.
            connection.HasIndex(c => new { c.Status, c.NextRequestAt });
        });

        builder.Entity<BankAccount>(account =>
        {
            account.Property(a => a.ExternalId).HasMaxLength(BankAccount.ExternalIdMaxLength);
            account.Property(a => a.Title).HasMaxLength(BankAccount.TitleMaxLength);
            account.Property(a => a.LastError).HasMaxLength(BankAccount.LastErrorMaxLength);
            account.Property(a => a.Iban).HasMaxLength(BankAccount.IbanMaxLength);
            account.HasOne(a => a.Connection)
                .WithMany(c => c.Accounts)
                .HasForeignKey(a => a.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            account.HasIndex(a => new { a.UserId, a.ExternalId }).IsUnique();
        });

        builder.Entity<MonobankWebhookEvent>(webhookEvent =>
        {
            webhookEvent.Property(e => e.Payload).HasColumnType("jsonb");
            webhookEvent.Property(e => e.Error).HasMaxLength(MonobankWebhookEvent.ErrorMaxLength);
            webhookEvent.HasOne(e => e.Connection)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            webhookEvent.HasIndex(e => e.ReceivedAt).HasFilter("\"ProcessedAt\" IS NULL");
        });

        builder.Entity<Category>(category =>
        {
            category.Property(c => c.Name).HasMaxLength(Category.NameMaxLength);
            category.HasData(BuiltInCategories.Seed);
        });

        builder.Entity<Group>(group =>
        {
            group.Property(g => g.Name).HasMaxLength(Group.NameMaxLength);
            group.Property(g => g.NameKey).HasMaxLength(Group.NameMaxLength);
            group.HasOne(g => g.User)
                .WithMany()
                .HasForeignKey(g => g.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            group.HasIndex(g => new { g.UserId, g.NameKey }).IsUnique();
        });

        builder.Entity<GroupCategory>(link =>
        {
            link.HasKey(l => new { l.GroupId, l.CategoryId });
            link.HasOne(l => l.Group)
                .WithMany(g => g.Categories)
                .HasForeignKey(l => l.GroupId)
                .OnDelete(DeleteBehavior.Cascade);
            link.HasOne(l => l.Category)
                .WithMany()
                .HasForeignKey(l => l.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<CategoryRule>(rule =>
        {
            rule.Property(r => r.Text).HasMaxLength(CategoryRule.TextMaxLength);
            rule.Property(r => r.Pattern).HasMaxLength(CategoryRule.TextMaxLength);
            rule.HasOne(r => r.User)
                .WithMany()
                .HasForeignKey(r => r.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            rule.HasOne(r => r.Category)
                .WithMany()
                .HasForeignKey(r => r.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
            rule.HasIndex(r => new { r.UserId, r.Match, r.Pattern }).IsUnique();
        });

        builder.Entity<Transaction>(transaction =>
        {
            transaction.Ignore(t => t.IsExpense);
            transaction.Property(t => t.ExternalId).HasMaxLength(Transaction.ExternalIdMaxLength);
            transaction.Property(t => t.Comment).HasMaxLength(Transaction.CommentMaxLength);
            transaction.Property(t => t.CounterName).HasMaxLength(Transaction.CounterNameMaxLength);
            transaction.Property(t => t.CounterIban).HasMaxLength(BankAccount.IbanMaxLength);
            transaction.Property(t => t.Amount).HasPrecision(18, 2);
            transaction.Property(t => t.OperationAmount).HasPrecision(18, 2);
            transaction.Property(t => t.CashbackAmount).HasPrecision(18, 2);
            transaction.Property(t => t.Balance).HasPrecision(18, 2);
            transaction.HasOne(t => t.User)
                .WithMany()
                .HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            transaction.HasOne(t => t.Account)
                .WithMany()
                .HasForeignKey(t => t.AccountId)
                .OnDelete(DeleteBehavior.Cascade);
            // Deleting a category must never delete transactions.
            transaction.HasOne(t => t.Category)
                .WithMany()
                .HasForeignKey(t => t.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
            // A deleted rule leaves its operations; they are categorized again right away.
            transaction.HasOne(t => t.CategoryRule)
                .WithMany()
                .HasForeignKey(t => t.CategoryRuleId)
                .OnDelete(DeleteBehavior.SetNull);
            transaction.HasIndex(t => new { t.UserId, t.Date });
            transaction.HasIndex(t => new { t.AccountId, t.ExternalId }).IsUnique();
        });
    }
}
