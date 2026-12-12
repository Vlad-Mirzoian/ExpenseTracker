using ExpenseTracker.Data.Model;

namespace ExpenseTracker.Data;

/// <summary>
/// Categories shared by all users. Their ids are fixed: they are seeded by the migration and
/// referenced from code.
/// </summary>
public static class BuiltInCategories
{
    /// <summary>
    /// «Інше»: transactions whose MCC code matches no other built-in category.
    /// </summary>
    public static readonly Guid Other = new("66666666-6666-6666-6666-666666666666");

    internal static Category[] Seed =>
    [
        Create("1a12c08c-f9eb-4f29-8480-ef05137e0cf5", "Аптеки", 5912),
        Create("2afd336a-03b8-4f17-8cfe-2c0e93cb4c49", "Зняття/Відправка", 4829),
        Create("61e1f6c7-7b85-47d1-bb9a-d78f911e8cd3", "АЗС", 5541),
        new Category { Id = Other, Name = "Інше", IsBuiltIn = true },
        Create("74d258ea-bf82-4934-bb9a-8a343d9da1ea", "Кінотеатри", 7832),
        Create("86cdeb09-ae28-4a8f-9006-24ce4c44419f", "Надходження", 6012),
        Create("a25a42f4-88b3-4006-b0c3-2c7a15a358e7", "Супермаркети", 5411, 5499),
        Create("ad42b743-ef9a-43e5-b71f-97a742ae1a85", "Магазини одягу", 5651),
        Create("b50ee9f0-3480-40d8-bb48-e15bf9e2fc03", "Доставка", 5811, 8999),
        Create("c1b15d7e-0b6f-4d19-9d8c-b0c8722277d0", "Кафе/ресторани", 5814, 5812, 5462),
        Create("cf668835-71a2-4868-87b8-3938ac9dabf9", "Комуналка", 4900),
        Create("d177f3d7-d5d2-4d97-bd9e-45f54e2e268f", "Готелі", 7011),
        Create("db60d0b9-89e6-4694-9295-56b688254a2f", "Банки", 6011),
    ];

    private static Category Create(string id, string name, params int[] mccCodes) =>
        new() { Id = new Guid(id), Name = name, MccCodes = mccCodes, IsBuiltIn = true };
}
