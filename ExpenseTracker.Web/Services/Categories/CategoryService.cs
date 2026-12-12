using ExpenseTracker.Data;
using ExpenseTracker.Data.Model;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ExpenseTracker.Web.Services.Categories;

/// <param name="BaseCategoryIds">For a custom category, the built-in categories it groups; empty for built-in ones.</param>
public sealed record CategoryItem(Guid Id, string Name, bool IsBuiltIn, IReadOnlyList<Guid> BaseCategoryIds);

/// <summary>
/// Built-in and custom categories. Every method works only with categories the given user may see:
/// another user's category is reported as not found.
/// </summary>
public sealed class CategoryService(AppDbContext db)
{
    public const string NotFoundMessage = "Категорію не знайдено.";
    private const string DuplicateNameMessage = "Категорія з такою назвою вже існує.";

    /// <summary>
    /// Built-in categories, then the user's own ones; each group sorted by name.
    /// </summary>
    public async Task<IReadOnlyList<CategoryItem>> GetVisibleAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var rows = await db.Categories
            .AsNoTracking()
            .Where(c => c.IsBuiltIn || c.UserId == userId)
            .Select(c => new
            {
                c.Id,
                c.Name,
                c.IsBuiltIn,
                BaseCategoryIds = c.BaseCategories.Select(l => l.BaseCategoryId).ToList(),
            })
            .ToListAsync(cancellationToken);

        return rows
            .OrderByDescending(c => c.IsBuiltIn)
            .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new CategoryItem(c.Id, c.Name, c.IsBuiltIn, c.BaseCategoryIds))
            .ToList();
    }

    public async Task<OperationResult> CreateAsync(
        Guid userId, string? name, IEnumerable<Guid>? baseCategoryIds, CancellationToken cancellationToken = default)
    {
        var trimmedName = name?.Trim() ?? string.Empty;
        var baseIds = (baseCategoryIds ?? []).Distinct().ToList();

        var error = await ValidateAsync(userId, existingCategoryId: null, trimmedName, baseIds, cancellationToken);
        if (error is not null)
        {
            return OperationResult.Invalid(error);
        }

        db.Categories.Add(new Category
        {
            Id = Guid.CreateVersion7(),
            Name = trimmedName,
            UserId = userId,
            BaseCategories = baseIds.Select(id => new CategoryRelationship { BaseCategoryId = id }).ToList(),
        });
        return await SaveAsync(cancellationToken);
    }

    public async Task<OperationResult> UpdateAsync(
        Guid userId, Guid categoryId, string? name, IEnumerable<Guid>? baseCategoryIds, CancellationToken cancellationToken = default)
    {
        var category = await db.Categories
            .Include(c => c.BaseCategories)
            .FirstOrDefaultAsync(c => c.Id == categoryId && (c.IsBuiltIn || c.UserId == userId), cancellationToken);
        if (category is null)
        {
            return OperationResult.NotFound(NotFoundMessage);
        }
        if (category.IsBuiltIn)
        {
            return OperationResult.Invalid("Базові категорії змінювати не можна.");
        }

        var trimmedName = name?.Trim() ?? string.Empty;
        var baseIds = (baseCategoryIds ?? []).Distinct().ToList();

        var error = await ValidateAsync(userId, category.Id, trimmedName, baseIds, cancellationToken);
        if (error is not null)
        {
            return OperationResult.Invalid(error);
        }

        category.Name = trimmedName;
        category.BaseCategories.RemoveAll(link => !baseIds.Contains(link.BaseCategoryId));
        var missingIds = baseIds.Except(category.BaseCategories.Select(link => link.BaseCategoryId)).ToList();
        foreach (var baseId in missingIds)
        {
            category.BaseCategories.Add(new CategoryRelationship { BaseCategoryId = baseId });
        }
        return await SaveAsync(cancellationToken);
    }

    /// <summary>
    /// Deletes a custom category. Its transactions keep their built-in category, so nothing else changes.
    /// </summary>
    public async Task<OperationResult> DeleteAsync(Guid userId, Guid categoryId, CancellationToken cancellationToken = default)
    {
        var category = await db.Categories
            .FirstOrDefaultAsync(c => c.Id == categoryId && (c.IsBuiltIn || c.UserId == userId), cancellationToken);
        if (category is null)
        {
            return OperationResult.NotFound(NotFoundMessage);
        }
        if (category.IsBuiltIn)
        {
            return OperationResult.Invalid("Базові категорії видаляти не можна.");
        }

        db.Categories.Remove(category);
        await db.SaveChangesAsync(cancellationToken);
        return OperationResult.Ok;
    }

    private async Task<string?> ValidateAsync(
        Guid userId, Guid? existingCategoryId, string name, List<Guid> baseIds, CancellationToken cancellationToken)
    {
        if (name.Length == 0)
        {
            return "Вкажіть назву категорії.";
        }
        if (name.Length > Category.NameMaxLength)
        {
            return $"Назва категорії має бути не довшою за {Category.NameMaxLength} символів.";
        }

        var lowerName = name.ToLower();
        var sameName = db.Categories.Where(c => c.UserId == userId && c.Name.ToLower() == lowerName);
        if (existingCategoryId is { } id)
        {
            sameName = sameName.Where(c => c.Id != id);
        }
        if (await sameName.AnyAsync(cancellationToken))
        {
            return DuplicateNameMessage;
        }

        if (baseIds.Count > 0)
        {
            var validCount = await db.Categories.CountAsync(c => c.IsBuiltIn && baseIds.Contains(c.Id), cancellationToken);
            if (validCount != baseIds.Count)
            {
                return "Вибрано недійсну базову категорію.";
            }
        }
        return null;
    }

    private async Task<OperationResult> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return OperationResult.Ok;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A parallel request created the same name between the check and the save.
            return OperationResult.Invalid(DuplicateNameMessage);
        }
    }
}
