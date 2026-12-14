using System.Security.Cryptography.X509Certificates;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using ExpenseTracker.Data;
using ExpenseTracker.Web;
using ExpenseTracker.Web.Identity;
using ExpenseTracker.Web.Security;
using ExpenseTracker.Web.Services.Categorization;
using ExpenseTracker.Web.Services.Demo;
using ExpenseTracker.Web.Services.Groups;
using ExpenseTracker.Web.Services.Monobank;
using ExpenseTracker.Web.Services.Rules;
using ExpenseTracker.Web.Services.Transactions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.WebEncoders;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

// CreateBuilder already loads appsettings.json, appsettings.{Environment}.json, user-secrets
// (Development) and environment variables in that order. Do not add the JSON files again:
// a source added later wins, so values in appsettings.json would hide the secrets.
builder.Services.AddOptions<DatabaseOptions>()
    .BindConfiguration(DatabaseOptions.SectionName)
    .Configure<IConfiguration>((options, configuration) =>
        options.ConnectionString = configuration.GetConnectionString("DefaultConnection"))
    .Validate(options => !string.IsNullOrWhiteSpace(options.ConnectionString), DatabaseOptions.MissingConnectionStringMessage)
    .ValidateOnStart();
builder.Services.AddDbContext<AppDbContext>((services, options) =>
    options.UseNpgsql(services.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString));

// Keys live in the database so that sign-in cookies and stored Monobank tokens survive restarts
// and new containers. With a certificate configured the keys are also encrypted at rest.
var dataProtection = builder.Services.AddDataProtection()
    .SetApplicationName("ExpenseTracker")
    .PersistKeysToDbContext<AppDbContext>();
var keyCertificatePath = builder.Configuration["DataProtection:CertificatePath"];
if (!string.IsNullOrWhiteSpace(keyCertificatePath))
{
    var keyCertificate = X509CertificateLoader.LoadPkcs12FromFile(
        keyCertificatePath, builder.Configuration["DataProtection:CertificatePassword"]);
    dataProtection
        .ProtectKeysWithCertificate(keyCertificate)
        .UnprotectKeysWithAnyCertificate(keyCertificate);
}
builder.Services.AddAppIdentity();
builder.Services.AddOptions<RegistrationOptions>().BindConfiguration(RegistrationOptions.SectionName);
builder.Services.AddAppRateLimits();
builder.Services.AddAntiforgery(options => options.HeaderName = AntiforgerySetup.HeaderName);
builder.Services.AddRazorPages(options =>
{
    options.Conventions.AuthorizeFolder("/");
    options.Conventions.AllowAnonymousToFolder("/Auth");
    options.Conventions.AllowAnonymousToPage("/Error");
    options.Conventions.AddPageApplicationModelConvention("/Auth/Login",
        model => model.EndpointMetadata.Add(new EnableRateLimitingAttribute(RateLimits.SignIn)));
    options.Conventions.AddPageApplicationModelConvention("/Auth/Register",
        model => model.EndpointMetadata.Add(new EnableRateLimitingAttribute(RateLimits.SignUp)));
    options.Conventions.AddPageApplicationModelConvention("/Account/Settings",
        model => model.EndpointMetadata.Add(new EnableRateLimitingAttribute(RateLimits.Secrets)));
});

// Emit Ukrainian text as is: the default encoder turns every non-Latin letter into &#x...;.
// HTML-sensitive characters are still encoded.
builder.Services.Configure<WebEncoderOptions>(options => options.TextEncoderSettings =
    new TextEncoderSettings(UnicodeRanges.BasicLatin, UnicodeRanges.Latin1Supplement, UnicodeRanges.Cyrillic, UnicodeRanges.GeneralPunctuation));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHealthChecks().AddDbContextCheck<AppDbContext>();
builder.Services.AddOptions<MonobankOptions>()
    .BindConfiguration(MonobankOptions.SectionName)
    .ValidateDataAnnotations()
    .Validate(MonobankOptions.HasValidBaseUrl, "Monobank:BaseUrl має бути абсолютною http(s)-адресою, що закінчується на «/».")
    .Validate(MonobankOptions.HasValidPublicBaseUrl, "Monobank:PublicBaseUrl має бути абсолютною https-адресою, що закінчується на «/».")
    .ValidateOnStart();
builder.Services.AddHttpClient<MonobankClient>((services, client) =>
{
    var options = services.GetRequiredService<IOptions<MonobankOptions>>().Value;
    client.BaseAddress = options.BaseUrl;
    client.Timeout = options.RequestTimeout;
});
// Development only: an offline Monobank with generated operations and a ready user (README, «Демо-режим»).
if (builder.Configuration.GetValue<bool>(DemoMode.EnabledKey))
{
    if (!builder.Environment.IsDevelopment())
    {
        throw new InvalidOperationException(DemoMode.OnlyInDevelopmentMessage);
    }
    builder.Services.AddDemoMode();
}
builder.Services.AddSingleton<MonobankTokenProtector>();
builder.Services.AddScoped<TransactionImporter>();
builder.Services.AddScoped<MonobankSyncService>();
builder.Services.AddScoped<MonobankConnectionService>();
builder.Services.AddHostedService<MonobankSyncWorker>();
builder.Services.AddScoped<CategorizationService>();
builder.Services.AddScoped<GroupService>();
builder.Services.AddScoped<RuleService>();
builder.Services.AddScoped<TransactionService>();

var app = builder.Build();

// For containers and single-instance deployments; off by default, so that a schema change is
// applied on purpose (dotnet ef database update) rather than by whichever instance starts first.
if (app.Services.GetRequiredService<IOptions<DatabaseOptions>>().Value.MigrateOnStartup)
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
}

app.UseSecurityHeaders();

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
app.UseRateLimiter();

app.MapStaticAssets();
app.MapRazorPages().WithStaticAssets();
// For container orchestrators and uptime checks: 200 "Healthy" when the database answers.
app.MapHealthChecks("/health").AllowAnonymous();
if (app.Services.GetRequiredService<IOptions<MonobankOptions>>().Value.WebhooksEnabled)
{
    app.MapMonobankWebhooks();
}

await app.RunAsync();
