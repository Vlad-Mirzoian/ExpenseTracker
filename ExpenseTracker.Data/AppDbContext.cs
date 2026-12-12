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
            transaction.Property(t => t.ExternalId).HasMaxLength(64);
            transaction.Property(t => t.Amount).HasPrecision(18, 2);
            transaction.HasOne(t => t.User)
                .WithMany()
                .HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            // Deleting a category must never delete transactions.
            transaction.HasOne(t => t.Category)
                .WithMany()
                .HasForeignKey(t => t.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
            transaction.HasIndex(t => new { t.UserId, t.Date });
            transaction.HasIndex(t => new { t.UserId, t.ExternalId }).IsUnique();
        });
    }
}
