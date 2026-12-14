using ExpenseTracker.Web.Services.Monobank;

namespace ExpenseTracker.Web.Services.Demo;

/// <summary>
/// The Monobank client of the demo mode: a black and a white hryvnia card, a dollar card and a
/// jar, with operations generated for every day. A day always gets the same operations, so
/// repeated statement requests agree; operations of the last 36 hours are holds that settle later.
/// </summary>
public sealed class DemoBank(TimeProvider time)
{
    public const string Token = "demo-token-0000";
    public const string ClientId = "demo-client";
    public const string ClientName = "Демо Користувач";

    /// <summary>How long a card operation stays a hold.</summary>
    public static readonly TimeSpan HoldPeriod = TimeSpan.FromHours(36);

    internal static readonly DemoAccount Black = new("demo-black", 1, "black", 980, "UA213220010000026201234561111", "537541******1111");
    internal static readonly DemoAccount White = new("demo-white", 2, "white", 980, "UA213220010000026201234562222", "537541******2222");
    internal static readonly DemoAccount Dollars = new("demo-usd", 3, "black", 840, "UA213220010000026201234563333", "537541******3333");
    internal static readonly DemoAccount Jar = new("demo-jar", 4, Type: null, 980, Iban: null, MaskedPan: null);

    private static readonly DemoAccount[] Accounts = [Black, White, Dollars, Jar];

    public MonobankClientInfo ClientInfo() => new()
    {
        ClientId = ClientId,
        Name = ClientName,
        WebHookUrl = string.Empty,
        Accounts = Accounts
            .Where(a => a.Type is not null)
            .Select(a => new MonobankAccountInfo
            {
                Id = a.Id,
                Type = a.Type,
                CurrencyCode = a.CurrencyCode,
                MaskedPan = [a.MaskedPan!],
                Iban = a.Iban,
            })
            .ToList(),
        Jars = [new MonobankJarInfo { Id = Jar.Id, Title = "На відпустку", CurrencyCode = Jar.CurrencyCode }],
    };

    /// <summary>
    /// The operations of an account from <paramref name="from"/> to <paramref name="to"/> that have
    /// happened by now, newest first; <c>null</c> for an unknown account.
    /// </summary>
    public IReadOnlyList<MonobankStatementItem>? Statement(string accountId, DateTimeOffset from, DateTimeOffset to)
    {
        var account = Array.Find(Accounts, a => a.Id == accountId);
        if (account is null)
        {
            return null;
        }

        var now = time.GetUtcNow();
        var end = to < now ? to : now;
        var items = new List<MonobankStatementItem>();
        for (var day = LocalDay(from); day <= LocalDay(end); day = day.AddDays(1))
        {
            items.AddRange(Day(account, day, now).Where(i => i.Time >= from.ToUnixTimeSeconds() && i.Time <= end.ToUnixTimeSeconds()));
        }
        return items.OrderByDescending(i => i.Time).ThenByDescending(i => i.Id, StringComparer.Ordinal).ToList();
    }

    private static DateOnly LocalDay(DateTimeOffset value) => DateOnly.FromDateTime(Kyiv.ToLocal(value).DateTime);

    private static IEnumerable<MonobankStatementItem> Day(DemoAccount account, DateOnly day, DateTimeOffset now)
    {
        var random = new Random(day.DayNumber * 16 + account.Index);
        var operations = account switch
        {
            _ when account == Black => BlackCard(random, day),
            _ when account == White => WhiteCard(random, day),
            _ when account == Dollars => DollarCard(random),
            _ => JarOperations(day),
        };

        var number = 0;
        foreach (var operation in operations)
        {
            var local = day.ToDateTime(new TimeOnly(operation.Hour, operation.Minute));
            var at = new DateTimeOffset(local, Kyiv.TimeZone.GetUtcOffset(local));
            var amount = operation.Amount;
            yield return new MonobankStatementItem
            {
                Id = $"demo-{account.Index}-{day.DayNumber}-{number++}",
                Time = at.ToUnixTimeSeconds(),
                Description = operation.Description,
                Mcc = operation.Mcc,
                OriginalMcc = operation.Mcc,
                Hold = operation.CanHold && now - at < HoldPeriod,
                Amount = amount,
                OperationAmount = amount,
                CurrencyCode = account.CurrencyCode,
                CashbackAmount = account == Black && amount < 0 && operation.CanHold ? -amount / 100 : 0,
                Balance = 15_000_00,
                Comment = operation.Comment,
                CounterIban = operation.CounterIban,
                CounterName = operation.CounterName,
            };
        }
    }

    private static List<Operation> BlackCard(Random random, DateOnly day)
    {
        var weekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
        var winter = day.Month is >= 11 or <= 3;
        var list = new List<Operation>();

        void Maybe(double chance, int hourFrom, int hourTo, int mcc, int min, int max, params string[] names)
        {
            if (random.NextDouble() < chance)
            {
                list.Add(Spend(random, hourFrom, hourTo, mcc, min, max, names));
            }
        }

        Maybe(0.6, 9, 21, 5411, 90, 950, "Сільпо", "АТБ", "Novus", "Фора");
        Maybe(weekend ? 0.3 : 0.55, 8, 11, 5814, 55, 140, "Aroma Kava", "Lavazza", "Львівські круасани");
        Maybe(0.25, 7, 23, 4121, 90, 380, "Uklon", "Bolt");
        Maybe(0.1, 8, 20, 5542, 900, 1900, "WOG", "OKKO");
        Maybe(0.08, 10, 20, 5912, 80, 750, "Аптека АНЦ", "Аптека Доброго Дня");
        Maybe(weekend ? 0.4 : 0.05, 13, 21, 5812, 250, 1400, "Пузата Хата", "Чорноморка", "Сушия");
        Maybe(0.12, 18, 22, 5814, 250, 700, "Glovo");
        Maybe(0.1, 10, 19, 4215, 60, 260, "Нова пошта");
        Maybe(0.03, 11, 21, 5732, 400, 6500, "Rozetka", "Comfy");
        Maybe(0.03, 12, 20, 5651, 800, 3500, "Zara", "Intertop");
        Maybe(weekend ? 0.08 : 0.01, 17, 21, 7832, 150, 420, "Multiplex", "Планета Кіно");
        if (random.NextDouble() < 0.01)
        {
            // A returned order: the shop sends the money back with the purchase's MCC.
            list.Add(new Operation(random.Next(10, 18), random.Next(60), Kopiyky(random, 200, 1500), 5732, "Rozetka", CanHold: false));
        }

        switch (day.Day)
        {
            case 1:
                list.Add(new Operation(9, 0, -250_00, 4814, "Київстар"));
                list.Add(new Operation(9, 5, -329_00, 4899, "Netflix"));
                break;
            case 5:
                list.Add(new Operation(10, 15, 52_000_00, 4829, "Зарплата", CanHold: false, CounterName: "ТОВ «Приклад»"));
                break;
            case 6:
                list.Add(new Operation(12, 0, -8_000_00, 4829, "На білу картку", CanHold: false, CounterIban: White.Iban));
                break;
            case 7:
                list.Add(new Operation(12, 30, -3_000_00, 4829, "На банку «На відпустку»", CanHold: false));
                break;
            case 10:
                list.Add(new Operation(19, 0, -Kopiyky(random, winter ? 2600 : 1200, winter ? 4300 : 2200), 4900, "Комунальні послуги"));
                break;
            case 15:
                list.Add(new Operation(14, 0, -1_000_00, 6011, "Банкомат ПриватБанк", CanHold: false));
                break;
            case 20:
                list.Add(new Operation(13, 40, -Kopiyky(random, 300, 1500), 4829, "Олена К.", CanHold: false, Comment: "За обід"));
                break;
        }
        return list;
    }

    private static List<Operation> WhiteCard(Random random, DateOnly day)
    {
        var list = new List<Operation>();
        if (random.NextDouble() < 0.3)
        {
            list.Add(Spend(random, 8, 12, 5814, 55, 120, "Lavazza", "Aroma Kava"));
        }
        if (random.NextDouble() < 0.15)
        {
            list.Add(Spend(random, 10, 21, 5411, 60, 400, "АТБ", "Сільпо"));
        }
        if (day.Day == 6)
        {
            list.Add(new Operation(12, 0, 8_000_00, 4829, "З чорної картки", CanHold: false, CounterIban: Black.Iban));
        }
        return list;
    }

    /// <summary>Amounts in cents.</summary>
    private static List<Operation> DollarCard(Random random) =>
        random.NextDouble() < 0.08 ? [Spend(random, 18, 23, 5816, 5, 40, "Steam", "App Store")] : [];

    private static List<Operation> JarOperations(DateOnly day) =>
        day.Day == 7 ? [new Operation(12, 30, 3_000_00, 4829, "Поповнення «На відпустку»", CanHold: false)] : [];

    private static Operation Spend(Random random, int hourFrom, int hourTo, int mcc, int min, int max, params string[] names) =>
        new(random.Next(hourFrom, hourTo), random.Next(60), -Kopiyky(random, min, max), mcc, names[random.Next(names.Length)]);

    private static long Kopiyky(Random random, int min, int max) => random.Next(min * 100, max * 100 + 1);

    internal sealed record DemoAccount(string Id, int Index, string? Type, int CurrencyCode, string? Iban, string? MaskedPan);

    private sealed record Operation(
        int Hour, int Minute, long Amount, int Mcc, string Description, bool CanHold = true,
        string? Comment = null, string? CounterIban = null, string? CounterName = null);
}
