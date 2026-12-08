using System.Text;
using Hangfire;
using Hangfire.MemoryStorage;
using Hangfire.PostgreSql;
using LedgerFlow.Api.Endpoints;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Persistence;
using LedgerFlow.Api.Services;
using LedgerFlow.Modules.Approvals.Application;
using LedgerFlow.Modules.Audit.Application;
using LedgerFlow.Modules.Identity.Application;
using LedgerFlow.Modules.Invoices.Application;
using LedgerFlow.Modules.Ledger.Application;
using LedgerFlow.Modules.Payments.Application;
using LedgerFlow.Modules.Reconciliation.Application;
using LedgerFlow.Modules.Reporting.Application;
using LedgerFlow.Shared.Contracts;
using LedgerFlow.Shared.Idempotency;
using LedgerFlow.Shared.Outbox;
using LedgerFlow.Shared.Persistence;
using LedgerFlow.Workers.Jobs;
using LedgerFlow.Workers.Messaging;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// --- Configuration ---
var dbProvider = builder.Configuration.GetValue<string>("Database:Provider") ?? "Sqlite";
var connectionString = string.Equals(dbProvider, "PostgreSql", StringComparison.OrdinalIgnoreCase)
    ? builder.Configuration.GetConnectionString("PostgreSql")
      ?? "Host=localhost;Port=5432;Database=ledgerflow;Username=ledgerflow;Password=ledgerflow_dev"
    : builder.Configuration.GetConnectionString("Sqlite")
      ?? "Data Source=ledgerflow.db";

var jwtSettings = new JwtSettings();
builder.Configuration.GetSection(JwtSettings.SectionName).Bind(jwtSettings);
builder.Services.AddSingleton(jwtSettings);

var rabbitOptions = new RabbitMqOptions();
builder.Configuration.GetSection(RabbitMqOptions.SectionName).Bind(rabbitOptions);
builder.Services.AddSingleton(rabbitOptions);

// --- Persistence (EF Core Write Side + Dapper Read Side) ---
builder.Services.AddDbContext<LedgerFlowDbContext>(options =>
{
    if (string.Equals(dbProvider, "PostgreSql", StringComparison.OrdinalIgnoreCase))
        options.UseNpgsql(connectionString);
    else
        options.UseSqlite(connectionString);
});

builder.Services.AddSingleton<IDbConnectionFactory>(_ => new DbConnectionFactory(dbProvider, connectionString));

// Isolated Module DbContext Interfaces mapped to transactional LedgerFlowDbContext
builder.Services.AddScoped<IIdentityDbContext>(sp => sp.GetRequiredService<LedgerFlowDbContext>());
builder.Services.AddScoped<IInvoicesDbContext>(sp => sp.GetRequiredService<LedgerFlowDbContext>());
builder.Services.AddScoped<IApprovalsDbContext>(sp => sp.GetRequiredService<LedgerFlowDbContext>());
builder.Services.AddScoped<IPaymentsDbContext>(sp => sp.GetRequiredService<LedgerFlowDbContext>());
builder.Services.AddScoped<ILedgerDbContext>(sp => sp.GetRequiredService<LedgerFlowDbContext>());
builder.Services.AddScoped<IReconciliationDbContext>(sp => sp.GetRequiredService<LedgerFlowDbContext>());
builder.Services.AddScoped<IAuditDbContext>(sp => sp.GetRequiredService<LedgerFlowDbContext>());
builder.Services.AddScoped<IOutboxDbContext>(sp => sp.GetRequiredService<LedgerFlowDbContext>());
builder.Services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<LedgerFlowDbContext>());
builder.Services.AddScoped<IOutboxWriter>(sp => sp.GetRequiredService<LedgerFlowDbContext>());

// --- Caching (Redis in production/Docker, DistributedMemoryCache locally) ---
var redisConnection = builder.Configuration.GetConnectionString("Redis");
if (!string.IsNullOrWhiteSpace(redisConnection) &&
    builder.Configuration.GetValue<bool>("Redis:Enabled"))
{
    builder.Services.AddStackExchangeRedisCache(opt =>
    {
        opt.Configuration = redisConnection;
        opt.InstanceName = "LedgerFlow:";
    });
}
else
{
    builder.Services.AddDistributedMemoryCache();
}

// --- Hangfire Background Processing ---
var enableHangfire = builder.Configuration.GetValue<bool>("Hangfire:Enabled", true);
if (enableHangfire)
{
    builder.Services.AddHangfire(config =>
    {
        config.SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
              .UseSimpleAssemblyNameTypeSerializer()
              .UseRecommendedSerializerSettings();

        if (string.Equals(dbProvider, "PostgreSql", StringComparison.OrdinalIgnoreCase))
            config.UsePostgreSqlStorage(opt => opt.UseNpgsqlConnection(connectionString));
        else
            config.UseMemoryStorage();
    });
    builder.Services.AddHangfireServer();
}

// --- Cross-Cutting Services ---
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddScoped<IIdempotencyService, IdempotencyService>();
builder.Services.AddSingleton<IEventBus, RabbitMqEventBus>();

// --- Module Application Services & Gateways ---
builder.Services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
builder.Services.AddSingleton<IJwtTokenGenerator, JwtTokenGenerator>();
builder.Services.AddScoped<IdentityService>();

builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<IAuditWriter>(sp => sp.GetRequiredService<AuditService>());

builder.Services.AddScoped<LedgerService>();
builder.Services.AddScoped<ILedgerService>(sp => sp.GetRequiredService<LedgerService>());

builder.Services.AddScoped<IInvoiceGateway, InvoiceGateway>();
builder.Services.AddScoped<InvoiceService>();

builder.Services.AddScoped<ApprovalService>();
builder.Services.AddScoped<IApprovalOrchestrator>(sp => sp.GetRequiredService<ApprovalService>());

builder.Services.AddScoped<PaymentService>();
builder.Services.AddScoped<IPaymentGateway>(sp => sp.GetRequiredService<PaymentService>());

builder.Services.AddScoped<ReconciliationService>();
builder.Services.AddScoped<FinancialReportingService>();
builder.Services.AddSingleton<FinancialPdfGenerator>();

// --- Database Initialization & Background Workers ---
builder.Services.AddHostedService<DatabaseInitializerHostedService>();
builder.Services.AddScoped<OutboxProcessorJob>();
builder.Services.AddScoped<OverdueInvoiceScannerJob>();
if (builder.Configuration.GetValue<bool>("Workers:OutboxEnabled", true))
{
    builder.Services.AddHostedService<OutboxBackgroundWorker>();
}

// --- Authentication & Role-Based Authorization ---
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtSettings.Issuer,
            ValidAudience = jwtSettings.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSettings.SecretKey))
        };
    });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy("AdminOnly", p => p.RequireRole(LedgerFlowRoles.Admin))
    .AddPolicy("FinanceWrite", p => p.RequireRole(
        LedgerFlowRoles.Admin,
        LedgerFlowRoles.Accountant,
        LedgerFlowRoles.Manager,
        LedgerFlowRoles.FinanceDirector,
        LedgerFlowRoles.CFO))
    .AddPolicy("ApproverRole", p => p.RequireRole(
        LedgerFlowRoles.Admin,
        LedgerFlowRoles.Manager,
        LedgerFlowRoles.FinanceDirector,
        LedgerFlowRoles.CFO));

builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
        policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()
              .WithExposedHeaders("X-Idempotency-Replayed", "Content-Disposition"));
});

builder.Services.AddOpenApi();

var app = builder.Build();

app.UseMiddleware<GlobalExceptionMiddleware>();
app.UseCors("Frontend");
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

if (enableHangfire)
{
    app.UseHangfireDashboard("/hangfire");
    RecurringJob.AddOrUpdate<OutboxProcessorJob>(
        "outbox-dispatcher",
        job => job.ProcessBatchAsync(50, CancellationToken.None),
        "*/1 * * * *");

    RecurringJob.AddOrUpdate<OverdueInvoiceScannerJob>(
        "overdue-invoice-scanner",
        job => job.ScanAsync(CancellationToken.None),
        Cron.Hourly);
}

app.MapLedgerFlowEndpoints();

app.Run();

public partial class Program;
