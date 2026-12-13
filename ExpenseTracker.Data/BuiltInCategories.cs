using System.Collections.Frozen;
using ExpenseTracker.Data.Model;

namespace ExpenseTracker.Data;

/// <param name="MccCodes">Single MCC codes of the category.</param>
/// <param name="MccRanges">Inclusive ranges of MCC codes, e.g. all airlines.</param>
public sealed record BuiltInCategory(
    Guid Id, string Name, CategoryKind Kind, IReadOnlyList<int> MccCodes, IReadOnlyList<(int From, int To)> MccRanges);

/// <summary>
/// The categories shared by all users, in display order, and the MCC codes that put an operation
/// into each of them. Ids are fixed: the migrations seed them and code refers to them.
/// After changing MCC codes, raise Categorizer.Version so that saved operations are categorized again.
/// </summary>
public static class BuiltInCategories
{
    public static readonly Guid Supermarkets = new("a25a42f4-88b3-4006-b0c3-2c7a15a358e7");
    public static readonly Guid Cafes = new("c1b15d7e-0b6f-4d19-9d8c-b0c8722277d0");
    public static readonly Guid Transfers = new("2afd336a-03b8-4f17-8cfe-2c0e93cb4c49");
    public static readonly Guid Cash = new("db60d0b9-89e6-4694-9295-56b688254a2f");

    /// <summary>
    /// «Надходження»: money received. Has no MCC codes: an operation gets it when money comes in
    /// with a transfer MCC code or with none (see Categorizer).
    /// </summary>
    public static readonly Guid Income = new("86cdeb09-ae28-4a8f-9006-24ce4c44419f");

    /// <summary>«Інше»: money spent with an MCC code that no other category has.</summary>
    public static readonly Guid Other = new("66666666-6666-6666-6666-666666666666");

    public static IReadOnlyList<BuiltInCategory> All { get; } =
    [
        Spending(Supermarkets, "Супермаркети", [5300, 5310, 5331, 5399, 5411, 5422, 5441, 5451, 5499, 5921]),
        Spending(Cafes, "Кафе й ресторани", [5462, 5811, 5812, 5813, 5814]),
        Spending("46246335-69eb-4145-8e5d-8bf3e90cb57b", "Транспорт", [4111, 4121, 4131, 4784, 4789, 7523]),
        Spending("61e1f6c7-7b85-47d1-bb9a-d78f911e8cd3", "Авто й АЗС",
            [5172, 5511, 5521, 5531, 5532, 5533, 5541, 5542, 5552, 5571, 5592, 5598, 5599, 5983, 7531, 7534, 7535, 7538, 7542, 7549]),
        Spending("b50ee9f0-3480-40d8-bb48-e15bf9e2fc03", "Доставка й пошта", [4214, 4215, 9402]),
        Spending("1a12c08c-f9eb-4f29-8480-ef05137e0cf5", "Здоров’я",
            [4119, 5047, 5122, 5912, 5975, 5976, 8011, 8021, 8031, 8041, 8042, 8043, 8049, 8050, 8062, 8071, 8099]),
        Spending("f90937a8-e0ec-4f5b-860b-7f1f05e24ad7", "Краса й догляд", [5977, 7230, 7297, 7298]),
        Spending("ad42b743-ef9a-43e5-b71f-97a742ae1a85", "Одяг і взуття",
            [5137, 5139, 5611, 5621, 5631, 5641, 5651, 5661, 5681, 5691, 5697, 5698, 5699, 5931, 5944, 5948, 7251]),
        Spending("05464e6e-2106-4b02-a048-44ead1eaeb7d", "Електроніка й техніка",
            [4812, 5044, 5045, 5065, 5722, 5732, 5734, 5946, 7622, 7629]),
        Spending("fe0ae721-0319-4681-b404-ed03f83ce548", "Дім і ремонт",
            [780, 1520, 1711, 1731, 1740, 1750, 1761, 1771, 1799, 5021, 5039, 5072, 5074, 5198, 5200, 5211, 5231, 5251, 5261,
             5712, 5713, 5714, 5718, 5719, 5949, 5950, 7210, 7211, 7216, 7217, 7342, 7349, 7641]),
        Spending("cf668835-71a2-4868-87b8-3938ac9dabf9", "Комунальні послуги", [4900]),
        Spending("86c2508b-2696-4708-a215-47406cb8640d", "Зв’язок та інтернет", [4813, 4814, 4816, 4821]),
        Spending("c2116a58-47a0-44a0-9288-17cf9d84aec9", "Підписки й цифрові сервіси", [4899, 5815, 5816, 5817, 5818, 5968, 7372]),
        Spending("74d258ea-bf82-4934-bb9a-8a343d9da1ea", "Розваги",
            [5733, 5735, 5945, 5970, 5971, 5972, 7829, 7832, 7841, 7911, 7922, 7929, 7932, 7933, 7991, 7993, 7994, 7995, 7996, 7998, 7999]),
        Spending("36d49917-e8d7-4934-b455-b12f6b3ddaae", "Спорт", [5655, 5940, 5941, 7941, 7992, 7997]),
        Spending("8092e270-9267-49f3-b4c4-a9b82dc6c1cf", "Освіта й книги",
            [2741, 5111, 5192, 5942, 5943, 5994, 8211, 8220, 8241, 8244, 8249, 8299, 8351]),
        Spending("28013854-0d44-427e-af56-86f5a41ef320", "Тварини", [742, 5995]),
        Spending("d177f3d7-d5d2-4d97-bd9e-45f54e2e268f", "Подорожі",
            [4112, 4411, 4511, 4582, 4722, 7011, 7012, 7032, 7033, 7512, 7513, 7519],
            // Airlines, car rental companies and hotel chains have codes of their own.
            [(3000, 3299), (3351, 3441), (3501, 3999)]),
        Spending("b645e6f8-ba8c-4569-9c4b-6f4133dc11eb", "Податки й держпослуги", [9211, 9222, 9223, 9311, 9399, 9405]),
        Spending("f04a2993-3145-42b3-af0e-e35171722805", "Благодійність", [8398, 8641, 8651, 8661]),
        new(Transfers, "Перекази", CategoryKind.Transfer,
            [4829, 6012, 6051, 6529, 6530, 6531, 6532, 6533, 6534, 6535, 6536, 6537, 6538, 6540], []),
        new(Cash, "Готівка", CategoryKind.Transfer, [6010, 6011], []),
        new(Income, "Надходження", CategoryKind.Income, [], []),
        new(Other, "Інше", CategoryKind.Other, [], []),
    ];

    private static readonly FrozenDictionary<Guid, BuiltInCategory> ById = All.ToFrozenDictionary(c => c.Id);

    private static readonly FrozenDictionary<int, BuiltInCategory> ByMcc = All
        .SelectMany(c => c.MccCodes.Concat(c.MccRanges.SelectMany(r => Enumerable.Range(r.From, r.To - r.From + 1))),
            (category, mcc) => (category, mcc))
        .ToFrozenDictionary(x => x.mcc, x => x.category);

    public static BuiltInCategory? Find(Guid id) => ById.GetValueOrDefault(id);

    /// <summary>The category of an MCC code: «Інше» when the code is unknown or missing.</summary>
    public static BuiltInCategory ForMcc(int? mcc) =>
        mcc is { } code && ByMcc.TryGetValue(code, out var category) ? category : ById[Other];

    internal static Category[] Seed => All.Select(c => new Category { Id = c.Id, Name = c.Name, Kind = c.Kind }).ToArray();

    private static BuiltInCategory Spending(Guid id, string name, int[] mccCodes, (int, int)[]? ranges = null) =>
        new(id, name, CategoryKind.Spending, mccCodes, ranges ?? []);

    private static BuiltInCategory Spending(string id, string name, int[] mccCodes, (int, int)[]? ranges = null) =>
        Spending(new Guid(id), name, mccCodes, ranges);
}
