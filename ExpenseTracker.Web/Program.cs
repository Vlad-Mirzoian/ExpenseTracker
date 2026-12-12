using System.Text.Encodings.Web;
using System.Text.Unicode;
using ExpenseTracker.Data;
using ExpenseTracker.Web.Identity;
using ExpenseTracker.Web.Services.Categories;
using ExpenseTracker.Web.Services.Monobank;
using ExpenseTracker.Web.Services.Transactions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.WebEncoders;

var builder = WebApplication.CreateBuilder(args);

// CreateBuilder already loads appsettings.json, appsettings.{Environment}.json, user-secrets
// (Development) and environment variables in that order. Do not add the JSON files again:
// a source added later wins, so values in appsettings.json would hide the secrets.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "ConnectionStrings:DefaultConnection не задано. Задайте його через dotnet user-secrets або змінну оточення ConnectionStrings__DefaultConnection (див. README).");
}

builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddDataProtection()
    .SetApplicationName("ExpenseTracker")
    .PersistKeysToDbContext<AppDbContext>();
builder.Services.AddAppIdentity();
builder.Services.AddRazorPages(options =>
{
    options.Conventions.AuthorizeFolder("/");
    options.Conventions.AllowAnonymousToFolder("/Auth");
    options.Conventions.AllowAnonymousToPage("/Error");
});

// Emit Ukrainian text as is: the default encoder turns every non-Latin letter into &#x...;.
// HTML-sensitive characters are still encoded.
builder.Services.Configure<WebEncoderOptions>(options => options.TextEncoderSettings =
    new TextEncoderSettings(UnicodeRanges.BasicLatin, UnicodeRanges.Latin1Supplement, UnicodeRanges.Cyrillic, UnicodeRanges.GeneralPunctuation));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHttpClient<MonobankClient>(client =>
{
    client.BaseAddress = new Uri("https://api.monobank.ua/");
    client.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddSingleton<MonobankTokenProtector>();
builder.Services.AddScoped<MonobankStatementSync>();
builder.Services.AddScoped<CategoryService>();
builder.Services.AddScoped<TransactionService>();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/Error", "?statusCode={0}");
app.UseHttpsRedirection();
app.UseRequestLocalization(new RequestLocalizationOptions()
    .SetDefaultCulture("uk-UA")
    .AddSupportedCultures("uk-UA")
    .AddSupportedUICultures("uk-UA"));
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();
app.MapRazorPages().WithStaticAssets();

app.Run();
