using Microsoft.EntityFrameworkCore;
using TicketPro.Api.Authorization;
using TicketPro.Api.Components;
using TicketPro.Api.Data;
using TicketPro.Api.Models;
using TicketPro.Api.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddDbContextFactory<AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddSingleton<LocalFileStorageService>();
builder.Services.AddScoped<PortalSessionService>();
builder.Services.AddSingleton<EmbeddedFileService>();
builder.Services.AddSingleton<CityEventsService>();
builder.Services.AddSingleton<RbacPolicyService>();
builder.Services.Configure<NeuralOptions>(builder.Configuration.GetSection("Neural"));
builder.Services.AddHttpClient<NeuralInsightsService>();

var app = builder.Build();
var logger = app.Logger;

using (var scope = app.Services.CreateScope())
{
    try
    {
        var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var dbContext = await dbFactory.CreateDbContextAsync();
        await dbContext.Database.MigrateAsync();
        await dbContext.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "PlatformStates" (
                "Id" integer NOT NULL PRIMARY KEY,
                "PayloadJson" text NOT NULL,
                "UpdatedAtUtc" timestamp with time zone NOT NULL
            );
            """);
    }
    catch (Exception exception)
    {
        logger.LogWarning(exception, "Database initialization failed. The application will continue with in-memory state.");
    }
}

try
{
    _ = app.Services.GetRequiredService<CityEventsService>();
}
catch (Exception exception)
{
    logger.LogWarning(exception, "CityEventsService initialization failed during startup.");
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

var summaries = new[]
{
    "Freezing", "Bracing", "Chilly", "Cool", "Mild", "Warm", "Balmy", "Hot", "Sweltering", "Scorching"
};

app.MapGet("/weatherforecast", () =>
{
    var forecast = Enumerable.Range(1, 5).Select(index =>
            new WeatherForecast
            (
                DateOnly.FromDateTime(DateTime.Now.AddDays(index)),
                Random.Shared.Next(-20, 55),
                summaries[Random.Shared.Next(summaries.Length)]
            ))
        .ToArray();
    return forecast;
})
.WithName("GetWeatherForecast");

app.Run();

record WeatherForecast(DateOnly Date, int TemperatureC, string? Summary)
{
    public int TemperatureF => 32 + (int)(TemperatureC / 0.5556);
}
