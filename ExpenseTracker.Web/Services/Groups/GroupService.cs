using System.Linq.Expressions;
using ExpenseTracker.Data;
using ExpenseTracker.Data.Model;
using ExpenseTracker.Web.Services.Categorization;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ExpenseTracker.Web.Services.Groups;

/// <param name="Keywords">Normalized (see <see cref="MerchantText"/>).</param>
public sealed record GroupItem(Guid Id, string Name, IReadOnlyList<Guid> CategoryIds, IReadOnlyList<string> Keywords)
{
    /// <summary>Whether an operation that is already read belongs to the group. Agrees with <see cref="Filter"/>.</summary>
    public bool Matches(Guid categoryId, string searchText) =>
        CategoryIds.Contains(categoryId) || Keywords.Any(k => searchText.Contains(k, StringComparison.Ordinal));

    /// <summary>The operations of the group, for database queries. Agrees with <see cref="Matches"/>.</summary>
    public Expression<Func<Transaction, bool>> Filter()
    {
        var categoryIds = CategoryIds.ToArray();
        var keywords = Keywords.ToArray();
        return t => categoryIds.Contains(t.CategoryId) || keywords.Any(k => t.SearchText.Contains(k));
    }
}

/// <summary>
/// The user's groups. Every method works only with the given user's groups: another user's group
/// is reported as not found.
/// </summary>
public sealed class GroupService(AppDbContext db)
{
    public const string NotFoundMessage = "Групу не знайдено.";
    private const string DuplicateNameMessage = "Група з такою назвою вже існує.";

    /// <summary>The user's groups, sorted by name.</summary>
    public async Task<IReadOnlyList<GroupItem>> ListAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var rows = await db.Groups
            .AsNoTracking()
            .Where(g => g.UserId == userId)
            .Select(g => new { g.Id, g.Name, g.Keywords, CategoryIds = g.Categories.Select(c => c.CategoryId).ToList() })
            .ToListAsync(cancellationToken);

        return rows
            .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new GroupItem(g.Id, g.Name, g.CategoryIds, g.Keywords))
            .ToList();
    }

    /// <param name="keywords">Keywords one per line (or separated by commas).</param>
    public async Task<OperationResult> CreateAsync(
        Guid userId, string? name, IEnumerable<Guid>? categoryIds, string? keywords, CancellationToken cancellationToken = default)
    {
        var (input, error) = Validate(name, categoryIds, keywords);
        if (error is not null)
        {
            return OperationResult.Invalid(error);
        }
        if (await db.Groups.CountAsync(g => g.UserId == userId, cancellationToken) >= Group.MaxPerUser)
        {
            return OperationResult.Invalid($"Груп може бути щонайбільше {Group.MaxPerUser}.");
        }
        if (await NameTakenAsync(userId, input.NameKey, exceptGroupId: null, cancellationToken))
        {
            return OperationResult.Invalid(DuplicateNameMessage);
        }

        db.Groups.Add(new Group
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            Name = input.Name,
            NameKey = input.NameKey,
            Keywords = input.Keywords,
            Categories = input.CategoryIds.Select(id => new GroupCategory { CategoryId = id }).ToList(),
        });
        return await SaveAsync(cancellationToken);
    }

    public async Task<OperationResult> UpdateAsync(
        Guid userId, Guid groupId, string? name, IEnumerable<Guid>? categoryIds, string? keywords,
        CancellationToken cancellationToken = default)
    {
        var group = await db.Groups
            .Include(g => g.Categories)
            .FirstOrDefaultAsync(g => g.Id == groupId && g.UserId == userId, cancellationToken);
        if (group is null)
        {
            return OperationResult.NotFound(NotFoundMessage);
        }

        var (input, error) = Validate(name, categoryIds, keywords);
        if (error is not null)
        {
            return OperationResult.Invalid(error);
        }
        if (await NameTakenAsync(userId, input.NameKey, group.Id, cancellationToken))
        {
            return OperationResult.Invalid(DuplicateNameMessage);
        }

        group.Name = input.Name;
        group.NameKey = input.NameKey;
        group.Keywords = input.Keywords;
        group.Categories.RemoveAll(link => !input.CategoryIds.Contains(link.CategoryId));
        foreach (var categoryId in input.CategoryIds.Except(group.Categories.Select(link => link.CategoryId)).ToList())
        {
            group.Categories.Add(new GroupCategory { CategoryId = categoryId });
        }
        return await SaveAsync(cancellationToken);
    }

    /// <summary>Deletes a group. Its operations stay as they are: a group only gathers them.</summary>
    public async Task<OperationResult> DeleteAsync(Guid userId, Guid groupId, CancellationToken cancellationToken = default)
    {
        var deleted = await db.Groups
            .Where(g => g.Id == groupId && g.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);
        return deleted == 0 ? OperationResult.NotFound(NotFoundMessage) : OperationResult.Ok;
    }

    /// <summary>
    /// The group that the dialog fields describe, to count its operations before it is saved.
    /// <c>Group</c> is <c>null</c> while nothing is chosen or the fields cannot make a group
    /// (<c>Problem</c> says why). The name is not needed.
    /// </summary>
    public static (GroupItem? Group, string? Problem) Draft(IEnumerable<Guid>? categoryIds, string? keywords)
    {
        var ids = (categoryIds ?? []).ToList();
        if (ids.Count == 0 && string.IsNullOrWhiteSpace(keywords))
        {
            return (null, null);
        }
        var (input, error) = Validate("—", ids, keywords);
        return error is null
            ? (new GroupItem(Guid.Empty, input.Name, input.CategoryIds, input.Keywords), null)
            : (null, error);
    }

    /// <summary>
    /// Splits keywords by lines and commas and normalizes them; duplicates are dropped.
    /// </summary>
    public static (string[] Keywords, string? Error) ParseKeywords(string? text)
    {
        var keywords = new List<string>();
        foreach (var part in (text ?? string.Empty).Split(['\n', '\r', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var keyword = MerchantText.Normalize(part);
            if (keyword.Length < Group.KeywordMinLength)
            {
                return ([], $"Ключове слово «{Shorten(part)}» закоротке: потрібно щонайменше {Group.KeywordMinLength} літери чи цифри.");
            }
            if (keyword.Length > Group.KeywordMaxLength)
            {
                return ([], $"Ключове слово «{Shorten(part)}» задовге: щонайбільше {Group.KeywordMaxLength} символів.");
            }
            if (!keywords.Contains(keyword))
            {
                keywords.Add(keyword);
            }
        }
        return keywords.Count > Group.MaxKeywords
            ? ([], $"Ключових слів може бути щонайбільше {Group.MaxKeywords}.")
            : (keywords.ToArray(), null);
    }

    private static (GroupInput Input, string? Error) Validate(string? name, IEnumerable<Guid>? categoryIds, string? keywordsText)
    {
        var trimmedName = name?.Trim() ?? string.Empty;
        if (trimmedName.Length == 0)
        {
            return (GroupInput.Empty, "Вкажіть назву групи.");
        }
        if (trimmedName.Length > Group.NameMaxLength)
        {
            return (GroupInput.Empty, $"Назва групи має бути не довшою за {Group.NameMaxLength} символів.");
        }

        var ids = (categoryIds ?? []).Distinct().ToList();
        if (ids.Any(id => BuiltInCategories.Find(id) is null))
        {
            return (GroupInput.Empty, "Вибрано недійсну категорію.");
        }

        var (keywords, keywordError) = ParseKeywords(keywordsText);
        if (keywordError is not null)
        {
            return (GroupInput.Empty, keywordError);
        }
        if (ids.Count == 0 && keywords.Length == 0)
        {
            return (GroupInput.Empty, "Виберіть хоча б одну категорію або додайте ключове слово.");
        }
        return (new GroupInput(trimmedName, trimmedName.ToLowerInvariant(), ids, keywords), null);
    }

    private Task<bool> NameTakenAsync(Guid userId, string nameKey, Guid? exceptGroupId, CancellationToken cancellationToken) =>
        db.Groups.AnyAsync(g => g.UserId == userId && g.NameKey == nameKey && g.Id != exceptGroupId, cancellationToken);

    private async Task<OperationResult> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return OperationResult.Ok;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A parallel request took the same name between the check and the save.
            return OperationResult.Invalid(DuplicateNameMessage);
        }
    }

    private static string Shorten(string text) => text.Length <= 30 ? text : text[..30] + "…";

    private sealed record GroupInput(string Name, string NameKey, List<Guid> CategoryIds, string[] Keywords)
    {
        public static GroupInput Empty { get; } = new(string.Empty, string.Empty, [], []);
    }
}
