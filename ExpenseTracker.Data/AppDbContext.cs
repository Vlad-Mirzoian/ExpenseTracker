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

    public DbSet<CategoryRelationship> CategoryRelationships => Set<CategoryRelationship>();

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
            category.HasOne(c => c.User)
                .WithMany()
                .HasForeignKey(c => c.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            category.HasIndex(c => new { c.UserId, c.Name }).IsUnique();
            category.ToTable(t => t.HasCheckConstraint(
                "CK_Categories_BuiltInHasNoOwner", "\"IsBuiltIn\" = (\"UserId\" IS NULL)"));
            category.HasData(BuiltInCategories.Seed);
        });

        builder.Entity<CategoryRelationship>(link =>
        {
            link.HasKey(l => new { l.CustomCategoryId, l.BaseCategoryId });
            link.HasOne(l => l.CustomCategory)
                .WithMany(c => c.BaseCategories)
                .HasForeignKey(l => l.CustomCategoryId)
                .OnDelete(DeleteBehavior.Cascade);
            link.HasOne(l => l.BaseCategory)
                .WithMany()
                .HasForeignKey(l => l.BaseCategoryId)
                .OnDelete(DeleteBehavior.Restrict);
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
            transaction.HasIndex(t => new { t.UserId, t.Date });
            transaction.HasIndex(t => new { t.AccountId, t.ExternalId }).IsUnique();
        });
    }
}
