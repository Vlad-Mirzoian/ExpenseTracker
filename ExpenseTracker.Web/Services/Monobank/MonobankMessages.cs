namespace ExpenseTracker.Web.Services.Monobank;

/// <summary>Texts shown to the user about Monobank.</summary>
internal static class MonobankMessages
{
    public const string TokenRejected = "Monobank не приймає токен. Вкажіть новий токен у налаштуваннях.";

    public const string TokenUnreadable =
        "Збережений токен не вдалося розшифрувати: ключі шифрування змінилися. Вкажіть токен ще раз у налаштуваннях.";

    public const string Unavailable = "Monobank не відповідає. Спробуємо ще раз за кілька хвилин.";

    public const string SyncFailed = "Не вдалося обробити дані з Monobank. Спробуємо ще раз за кілька хвилин.";

    public const string TokenNotAccepted = "Monobank не прийняв цей токен. Перевірте, що його скопійовано повністю.";

    public const string AlreadyConnected = "Цей рахунок Monobank уже підключено до іншого облікового запису.";

    public const string AlreadyConnectedElsewhere =
        "Цей рахунок Monobank уже підключено до іншого облікового запису. Вкажіть у налаштуваннях токен свого рахунку.";

    public const string AlreadyConnectedHere = "Monobank уже підключено. Щоб підключити інший, спершу відключіть цей.";

    public const string TooManyRequests = "Monobank дозволяє один запит на хвилину з цим токеном. Спробуйте ще раз за хвилину.";

    public const string CannotReach = "Не вдалося зв'язатися з Monobank. Спробуйте пізніше.";

    public static string ApiError(int statusCode) =>
        $"Monobank повернув помилку ({statusCode}). Спробуємо ще раз за кілька хвилин.";
}
