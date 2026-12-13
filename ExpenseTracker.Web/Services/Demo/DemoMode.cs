using ExpenseTracker.Web.Services.Monobank;

namespace ExpenseTracker.Web.Services.Demo;

/// <summary>
/// Development only: Monobank is replaced by <see cref="DemoBank"/>, and a ready user with a year
/// of operations is created, so the app can be tried and its pages checked without a real token.
/// </summary>
public static class DemoMode
{
    public const string EnabledKey = "Demo:Enabled";

    public const string OnlyInDevelopmentMessage =
        "Demo:Enabled дозволено лише в середовищі Development: демо-режим підміняє Monobank і створює користувача з відомим паролем.";

    public static IServiceCollection AddDemoMode(this IServiceCollection services)
    {
        services.AddSingleton<DemoBank>();
        services.AddTransient<DemoMonobankHandler>();
        services.AddHttpClient<MonobankClient>().ConfigurePrimaryHttpMessageHandler<DemoMonobankHandler>();
        services.AddHostedService<DemoSeeder>();
        return services;
    }
}
