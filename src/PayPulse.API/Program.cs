using System.Text.Json.Serialization;
using PayPulse.API.Endpoints;
using PayPulse.API.Middleware;
using PayPulse.Application;
using PayPulse.Application.Common.Interfaces;
using PayPulse.Infrastructure;
using PayPulse.Infrastructure.Persistence;
using PayPulse.Infrastructure.Services;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(opts =>
{
    opts.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddOpenApi();
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddHttpClient<IPaymobService, PaymobService>();

var configuredOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>();
var allowedOrigins = configuredOrigins is { Length: > 0 }
    ? configuredOrigins
    :
    [
        "http://localhost:5173",
        "http://localhost:5174",
        "http://localhost:3000",
        "http://127.0.0.1:5173"
    ];

builder.Services.AddCors(options =>
{
    options.AddPolicy("PayPulseFrontend", policy =>
    {
        policy.WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .WithExposedHeaders("X-Idempotency-Replayed", "X-Idempotency-Key", "X-Tenant-Scope");
    });
});

var app = builder.Build();

// Seed initial fintech merchants, chart of accounts, and balanced ledger transactions
await PayPulseSeeder.SeedAsync(app.Services);

var enableOpenApi = app.Environment.IsDevelopment() ||
                    builder.Configuration.GetValue<bool>("Features:EnableOpenApi");
if (enableOpenApi)
{
    app.MapOpenApi();
    app.MapScalarApiReference(options =>
    {
        options.WithTitle("PayPulse Fintech API")
               .WithTheme(ScalarTheme.BluePlanet);
    });
}

// Serve built React SPA from wwwroot for single-host deployment (e.g., MonsterASP.NET)
app.UseDefaultFiles();
app.UseStaticFiles();

app.UseCors("PayPulseFrontend");
app.UseMiddleware<GlobalExceptionMiddleware>();
app.UseMiddleware<TenantContextMiddleware>();
app.UseMiddleware<IdempotencyMiddleware>();

app.MapPayPulseEndpoints();

// Return JSON 404 for unknown API paths; fall back to SPA index.html for client routes
app.MapFallback("/api/{**slug}", () => Results.NotFound(new { error = "NotFound", message = "API endpoint not found." }));
app.MapFallbackToFile("index.html");

app.Run();
