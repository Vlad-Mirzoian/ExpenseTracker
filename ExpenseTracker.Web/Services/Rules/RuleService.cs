using ExpenseTracker.Data;
using ExpenseTracker.Data.Model;
using ExpenseTracker.Web.Services.Categorization;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ExpenseTracker.Web.Services.Rules;

/// <param name="TransactionCount">Operations the rule categorizes now.</param>
public sealed record RuleItem(Guid Id, RuleMatch Match, string Text, Guid CategoryId, int TransactionCount);

/// <param name="Recategorized">Operations that changed their category when the rules were applied.</param>
public sealed record RuleChange(OperationResult Result, int Recategorized = 0);

/// <summary>An offer to make a rule from an operation whose category was just changed by hand.</summary>
/// <param name="SimilarCount">Other operations with the same description in another category.</param>
public sealed record RuleSuggestion(Guid TransactionId, string Description, Guid CategoryId, int SimilarCount);

/// <summary>
/// The user's rules. Each change raises AppUser.RulesRevision and categorizes the user's
/// operations again. Another user's rule is reported as not found.
/// </summary>
public sealed class RuleService(AppDbContext db, CategorizationService categorization, TimeProvider time)
{
    public const string NotFoundMessage = "Правило не знайдено.";
    public const string TransactionNotFoundMessage = "Транзакцію не знайдено.";
    private const string DuplicateMessage = "Таке правило вже є.";

    /// <summary>The rules in the order they are tried: «equals» first, then the longer patterns.</summary>
    public async Task<IReadOnlyList<RuleItem>> ListAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var counts = await db.Transactions
            .Where(t => t.UserId == userId && t.CategoryRuleId != null)
            .GroupBy(t => t.CategoryRuleId!.Value)
            .Select(g => new { RuleId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.RuleId, x => x.Count, cancellationToken);
        var rules = await db.CategoryRules
            .AsNoTracking()
            .Where(r => r.UserId == userId)
            .ToListAsync(cancellationToken);

        return rules
            .OrderBy(r => r.Match)
            .ThenByDescending(r => r.Match == RuleMatch.Contains ? r.Pattern.Length : 0)
            .ThenBy(r => r.CreatedAt)
            .Select(r => new RuleItem(r.Id, r.Match, r.Text, r.CategoryId, counts.GetValueOrDefault(r.Id)))
            .ToList();
    }

    public async Task<RuleChange> CreateAsync(
        Guid userId, string? text, RuleMatch? match, Guid categoryId, CancellationToken cancellationToken = default)
    {
        if (match is not { } knownMatch || !Enum.IsDefined(knownMatch))
        {
            return new RuleChange(OperationResult.Invalid("Виберіть умову правила."));
        }
        var trimmed = text?.Trim() ?? string.Empty;
        var pattern = MerchantText.Normalize(trimmed);
        var error = Validate(trimmed, pattern, knownMatch, categoryId)
                    ?? await LimitErrorAsync(userId, cancellationToken);
        if (error is not null)
        {
            return new RuleChange(OperationResult.Invalid(error));
        }
        if (await db.CategoryRules.AnyAsync(r => r.UserId == userId && r.Match == knownMatch && r.Pattern == pattern, cancellationToken))
        {
            return new RuleChange(OperationResult.Invalid(DuplicateMessage));
        }

        db.CategoryRules.Add(NewRule(userId, knownMatch, trimmed, pattern, categoryId));
        return await SaveAsync(userId, cancellationToken);
    }

    public async Task<RuleChange> ChangeCategoryAsync(
        Guid userId, Guid ruleId, Guid categoryId, CancellationToken cancellationToken = default)
    {
        var rule = await db.CategoryRules.FirstOrDefaultAsync(r => r.Id == ruleId && r.UserId == userId, cancellationToken);
        if (rule is null)
        {
            return new RuleChange(OperationResult.NotFound(NotFoundMessage));
        }
        if (BuiltInCategories.Find(categoryId) is null)
        {
            return new RuleChange(OperationResult.Invalid("Вибрано недійсну категорію."));
        }

        rule.CategoryId = categoryId;
        return await SaveAsync(userId, cancellationToken);
    }

    /// <summary>Deletes a rule: its operations go back to the category of their MCC code or of another rule.</summary>
    public async Task<RuleChange> DeleteAsync(Guid userId, Guid ruleId, CancellationToken cancellationToken = default)
    {
        var rule = await db.CategoryRules.FirstOrDefaultAsync(r => r.Id == ruleId && r.UserId == userId, cancellationToken);
        if (rule is null)
        {
            return new RuleChange(OperationResult.NotFound(NotFoundMessage));
        }

        db.CategoryRules.Remove(rule);
        return await SaveAsync(userId, cancellationToken);
    }

    /// <summary>
    /// Puts every operation with the description of <paramref name="transactionId"/> into its
    /// current category: creates the rule «equals», or changes the category of the existing one.
    /// The operation itself then follows the rule instead of being marked as changed by hand.
    /// </summary>
    public async Task<RuleChange> CreateFromTransactionAsync(Guid userId, Guid transactionId, CancellationToken cancellationToken = default)
    {
        var transaction = await db.Transactions
            .FirstOrDefaultAsync(t => t.Id == transactionId && t.UserId == userId, cancellationToken);
        if (transaction is null)
        {
            return new RuleChange(OperationResult.NotFound(TransactionNotFoundMessage));
        }
        if (transaction.MerchantKey.Length == 0)
        {
            return new RuleChange(OperationResult.Invalid("В операції немає опису, тож правило для неї створити не можна."));
        }
        if (transaction.MerchantKey.Length > CategoryRule.TextMaxLength)
        {
            return new RuleChange(OperationResult.Invalid("Опис операції задовгий для правила."));
        }

        var rule = await db.CategoryRules.FirstOrDefaultAsync(
            r => r.UserId == userId && r.Match == RuleMatch.Equals && r.Pattern == transaction.MerchantKey, cancellationToken);
        if (rule is null)
        {
            if (await LimitErrorAsync(userId, cancellationToken) is { } error)
            {
                return new RuleChange(OperationResult.Invalid(error));
            }
            var text = transaction.Description.Length <= CategoryRule.TextMaxLength ? transaction.Description : transaction.MerchantKey;
            db.CategoryRules.Add(NewRule(userId, RuleMatch.Equals, text, transaction.MerchantKey, transaction.CategoryId));
        }
        else
        {
            rule.CategoryId = transaction.CategoryId;
        }
        transaction.IsManuallyCategorized = false;
        return await SaveAsync(userId, cancellationToken);
    }

    /// <summary>
    /// An offer to create a rule from <paramref name="transactionId"/>; <c>null</c> when no other
    /// operation would change.
    /// </summary>
    public async Task<RuleSuggestion?> SuggestAsync(Guid userId, Guid transactionId, CancellationToken cancellationToken = default)
    {
        var transaction = await db.Transactions
            .AsNoTracking()
            .Where(t => t.Id == transactionId && t.UserId == userId)
            .Select(t => new { t.Description, t.MerchantKey, t.CategoryId })
            .FirstOrDefaultAsync(cancellationToken);
        if (transaction is null || transaction.MerchantKey.Length is 0 or > CategoryRule.TextMaxLength)
        {
            return null;
        }

        var similar = await db.Transactions.CountAsync(
            t => t.UserId == userId
                 && t.Id != transactionId
                 && t.MerchantKey == transaction.MerchantKey
                 && !t.IsManuallyCategorized
                 && t.CategoryId != transaction.CategoryId,
            cancellationToken);
        return similar == 0 ? null : new RuleSuggestion(transactionId, transaction.Description, transaction.CategoryId, similar);
    }

    /// <summary>
    /// The operations a rule with this text would take, before it is saved: all the user's
    /// operations but those categorized by hand. <c>Count</c> is <c>null</c> while there is no text
    /// yet or the text cannot make a rule (<c>Problem</c> says why).
    /// </summary>
    public async Task<(int? Count, string? Problem)> PreviewAsync(
        Guid userId, string? text, RuleMatch? match, CancellationToken cancellationToken = default)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 || match is not { } knownMatch || !Enum.IsDefined(knownMatch))
        {
            return (null, null);
        }
        var pattern = MerchantText.Normalize(trimmed);
        if (ValidateText(trimmed, pattern, knownMatch) is { } problem)
        {
            return (null, problem);
        }

        var transactions = db.Transactions.Where(t => t.UserId == userId && !t.IsManuallyCategorized);
        transactions = knownMatch == RuleMatch.Equals
            ? transactions.Where(t => t.MerchantKey == pattern)
            : transactions.Where(t => t.SearchText.Contains(pattern));
        return (await transactions.CountAsync(cancellationToken), null);
    }

    private static string? Validate(string text, string pattern, RuleMatch match, Guid categoryId) =>
        ValidateText(text, pattern, match)
        ?? (BuiltInCategories.Find(categoryId) is null ? "Вибрано недійсну категорію." : null);

    private static string? ValidateText(string text, string pattern, RuleMatch match)
    {
        if (pattern.Length == 0)
        {
            return "Вкажіть опис або його частину: хоча б одну літеру чи цифру.";
        }
        if (match == RuleMatch.Contains && pattern.Length < 2)
        {
            return "Для умови «містить» потрібно щонайменше 2 літери чи цифри.";
        }
        // Normalization may make text longer (e.g. «㎏» becomes «kg»), and the pattern is stored too.
        return text.Length > CategoryRule.TextMaxLength || pattern.Length > CategoryRule.TextMaxLength
            ? $"Текст правила має бути не довшим за {CategoryRule.TextMaxLength} символів."
            : null;
    }

    private async Task<string?> LimitErrorAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.CategoryRules.CountAsync(r => r.UserId == userId, cancellationToken) >= CategoryRule.MaxPerUser
            ? $"Правил може бути щонайбільше {CategoryRule.MaxPerUser}."
            : null;

    private CategoryRule NewRule(Guid userId, RuleMatch match, string text, string pattern, Guid categoryId) => new()
    {
        Id = Guid.CreateVersion7(),
        UserId = userId,
        Match = match,
        Text = text,
        Pattern = pattern,
        CategoryId = categoryId,
        CreatedAt = time.GetUtcNow(),
    };

    /// <summary>Saves the change together with a new rules revision, then applies the rules.</summary>
    private async Task<RuleChange> SaveAsync(Guid userId, CancellationToken cancellationToken)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            // Outdated until the operations follow the new rules: if the request ends before that,
            // the background worker finishes the job.
            await db.Users
                .Where(u => u.Id == userId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(u => u.RulesRevision, u => u.RulesRevision + 1)
                    .SetProperty(u => u.CategorizedVersion, CategorizationService.OutdatedVersion), cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A parallel request created the same rule between the check and the save.
            return new RuleChange(OperationResult.Invalid(DuplicateMessage));
        }

        db.ChangeTracker.Clear();
        var recategorized = await categorization.RecategorizeAsync(userId, cancellationToken);
        return new RuleChange(OperationResult.Ok, recategorized);
    }
}
