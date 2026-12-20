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

builder.Services.AddCors(options =>
{
    options.AddPolicy("PayPulseFrontend", policy =>
    {
        policy.WithOrigins(
                "http://localhost:5173",
                "http://localhost:5174",
                "http://localhost:3000",
                "http://127.0.0.1:5173")
            .AllowAnyHeader()
            .AllowAnyMethod()
            .WithExposedHeaders("X-Idempotency-Replayed", "X-Idempotency-Key", "X-Tenant-Scope");
    });
});

var app = builder.Build();

// Seed initial fintech merchants, chart of accounts, and balanced ledger transactions
await PayPulseSeeder.SeedAsync(app.Services);

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference(options =>
    {
        options.WithTitle("PayPulse Fintech API")
               .WithTheme(ScalarTheme.BluePlanet);
    });
}

app.UseCors("PayPulseFrontend");
app.UseMiddleware<GlobalExceptionMiddleware>();
app.UseMiddleware<TenantContextMiddleware>();
app.UseMiddleware<IdempotencyMiddleware>();

app.MapPayPulseEndpoints();

app.Run();
