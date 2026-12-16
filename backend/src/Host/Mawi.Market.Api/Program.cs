using Mawi.Market.Api;
using Mawi.Market.Modules.Search.Contracts;
using Mawi.Market.Web;
using Scalar.AspNetCore;
using Serilog;

var modules = ModuleCatalog.All;
var migrateOnly = args.Contains("migrate", StringComparer.OrdinalIgnoreCase);
var seedDemo = args.Contains("seed-demo", StringComparer.OrdinalIgnoreCase);
var reindexSearch = args.Contains("reindex-search", StringComparer.OrdinalIgnoreCase);

var builder = WebApplication.CreateBuilder(args);

if (migrateOnly)
{
    builder.Configuration["Database:ConnectionString"] = builder.Configuration["Database:MigrationsConnectionString"];
    builder.Configuration["Outbox:Enabled"] = "false";
}

builder.Host.UseSerilog((context, configuration) => configuration
    .ReadFrom.Configuration(context.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console());

builder.Services.AddMarketWeb(builder.Configuration, modules);
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [])
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials()));

var app = builder.Build();

if (migrateOnly)
{
    await DatabaseMigrator.RunAsync(app.Services, modules, app.Logger);
    return;
}

if (seedDemo)
{
    if (!app.Environment.IsDevelopment())
    {
        throw new InvalidOperationException("seed-demo só roda em Development.");
    }

    await DemoData.SeedAsync(app.Services, app.Logger);
    return;
}

if (reindexSearch)
{
    await using var scope = app.Services.CreateAsyncScope();
    var summary = await scope.ServiceProvider.GetRequiredService<ISearchReindexer>().ReindexAllAsync(CancellationToken.None);
    app.Logger.LogInformation("Busca reindexada: {Products} produtos e {Stores} lojas em {Ms} ms", summary.ProductsIndexed, summary.StoresIndexed, summary.DurationMs);
    return;
}

app.UseSerilogRequestLogging();
app.UseCors();
app.UseMarketWeb(modules);

if (app.Environment.IsDevelopment())
{
    app.MapScalarApiReference();
    app.MapDevTokens();
}

await app.RunAsync();

/// <summary>Exposto para os testes de integração (WebApplicationFactory).</summary>
public partial class Program;
