using LedgerFlow.Api.Persistence;
using LedgerFlow.Modules.Approvals.Application;
using LedgerFlow.Modules.Audit.Application;
using LedgerFlow.Modules.Identity.Application;
using LedgerFlow.Modules.Invoices.Application;
using LedgerFlow.Modules.Ledger.Application;
using LedgerFlow.Modules.Payments.Application;
using LedgerFlow.Modules.Reconciliation.Application;
using LedgerFlow.Modules.Reporting.Application;
using LedgerFlow.Shared.Contracts;
using LedgerFlow.Workers.Jobs;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Api.Endpoints;

public static class ModuleEndpoints
{
    public static IEndpointRouteBuilder MapLedgerFlowEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/health", () => Results.Ok(new
        {
            Service = "LedgerFlow Financial Automation API",
            Status = "Healthy",
            TimestampUtc = DateTime.UtcNow
        })).AllowAnonymous().WithTags("System");

        MapIdentityEndpoints(app);
        MapInvoiceEndpoints(app);
        MapApprovalEndpoints(app);
        MapPaymentEndpoints(app);
        MapLedgerEndpoints(app);
        MapReconciliationEndpoints(app);
        MapAuditEndpoints(app);
        MapReportingEndpoints(app);
        MapSystemEndpoints(app);

        return app;
    }

    private static void MapIdentityEndpoints(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth").WithTags("Identity");

        group.MapPost("/login", async (LoginRequest req, IdentityService svc, CancellationToken ct) =>
            Results.Ok(await svc.LoginAsync(req, ct)))
            .AllowAnonymous();

        group.MapGet("/me", async (IdentityService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetCurrentProfileAsync(ct)))
            .RequireAuthorization();

        group.MapGet("/users", async (IdentityService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetCompanyUsersAsync(ct)))
            .RequireAuthorization();

        group.MapPost("/users", async (RegisterUserRequest req, IdentityService svc, CancellationToken ct) =>
        {
            var user = await svc.RegisterUserAsync(req, ct);
            return Results.Created($"/api/auth/users/{user.Id}", user);
        }).RequireAuthorization("AdminOnly");

        group.MapPut("/users/{userId:guid}/roles", async (Guid userId, UpdateUserRolesRequest req, IdentityService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpdateRolesAsync(userId, req, ct)))
            .RequireAuthorization("AdminOnly");
    }

    private static void MapInvoiceEndpoints(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/invoices").RequireAuthorization().WithTags("Invoices");

        group.MapGet("/", async (string? status, string? search, InvoiceService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetInvoicesAsync(status, search, ct)));

        group.MapGet("/{id:guid}", async (Guid id, InvoiceService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetInvoiceByIdAsync(id, ct)));

        group.MapPost("/", async (CreateInvoiceRequest req, InvoiceService svc, CancellationToken ct) =>
        {
            var created = await svc.CreateInvoiceAsync(req, ct);
            return Results.Created($"/api/invoices/{created.Id}", created);
        }).RequireAuthorization("FinanceWrite");

        group.MapPost("/{id:guid}/submit", async (Guid id, SubmitInvoiceRequest? req, InvoiceService svc, CancellationToken ct) =>
            Results.Ok(await svc.SubmitForApprovalAsync(id, req, ct)))
            .RequireAuthorization("FinanceWrite");

        group.MapPost("/{id:guid}/reverse", async (Guid id, ReverseInvoiceRequest req, InvoiceService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReverseInvoiceAsync(id, req, ct)))
            .RequireAuthorization("FinanceWrite");
    }

    private static void MapApprovalEndpoints(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/approvals").RequireAuthorization().WithTags("Approvals");

        group.MapGet("/workflows", async (string? status, ApprovalService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetWorkflowsAsync(status, ct)));

        group.MapGet("/rules", async (ApprovalService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetRulesAsync(ct)));

        group.MapPost("/workflows/{id:guid}/approve", async (Guid id, ApprovalDecisionRequest req, ApprovalService svc, CancellationToken ct) =>
            Results.Ok(await svc.ApproveAsync(id, req, ct)))
            .RequireAuthorization("ApproverRole");

        group.MapPost("/workflows/{id:guid}/reject", async (Guid id, ApprovalRejectionRequest req, ApprovalService svc, CancellationToken ct) =>
            Results.Ok(await svc.RejectAsync(id, req, ct)))
            .RequireAuthorization("ApproverRole");
    }

    private static void MapPaymentEndpoints(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/payments").RequireAuthorization().WithTags("Payments");

        group.MapGet("/", async (string? status, PaymentService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetPaymentsAsync(status, ct)));

        group.MapGet("/{id:guid}", async (Guid id, PaymentService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetPaymentByIdAsync(id, ct)));

        group.MapPost("/", async (
            HttpContext http,
            CreatePaymentOrderRequest req,
            PaymentService svc,
            CancellationToken ct) =>
        {
            var key = http.Request.Headers["Idempotency-Key"].FirstOrDefault() ?? string.Empty;
            var execution = await svc.CreatePaymentOrderAsync(req, key, ct);
            http.Response.Headers["X-Idempotency-Replayed"] = execution.IsReplayed ? "true" : "false";
            return execution.IsReplayed
                ? Results.Ok(execution.Value)
                : Results.Created($"/api/payments/{execution.Value.Id}", execution.Value);
        }).RequireAuthorization("FinanceWrite");

        group.MapPost("/{id:guid}/execute", async (Guid id, ExecutePaymentRequest? req, PaymentService svc, CancellationToken ct) =>
            Results.Ok(await svc.ExecutePaymentAsync(id, req, ct)))
            .RequireAuthorization("FinanceWrite");

        group.MapPost("/{id:guid}/reverse", async (Guid id, ReversePaymentRequest req, PaymentService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReversePaymentAsync(id, req, ct)))
            .RequireAuthorization("FinanceWrite");
    }

    private static void MapLedgerEndpoints(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/ledger").RequireAuthorization().WithTags("Ledger");

        group.MapGet("/accounts", async (LedgerService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetAccountsAsync(ct)));

        group.MapGet("/entries", async (int? take, LedgerService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetJournalEntriesAsync(take ?? 100, ct)));

        group.MapGet("/entries/{id:guid}", async (Guid id, LedgerService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetJournalEntryByIdAsync(id, ct)));

        group.MapPost("/entries/adjustment", async (CreateAdjustmentEntryRequest req, LedgerService svc, CancellationToken ct) =>
        {
            var entry = await svc.PostAdjustmentEntryAsync(req, ct);
            return Results.Created($"/api/ledger/entries/{entry.Id}", entry);
        }).RequireAuthorization("FinanceWrite");

        group.MapPost("/entries/{id:guid}/reverse", async (Guid id, ReverseJournalEntryRequest req, LedgerService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReverseJournalEntryAsync(id, req.Reason, ct)))
            .RequireAuthorization("FinanceWrite");

        group.MapGet("/trial-balance", async (LedgerService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetTrialBalanceAsync(ct)));
    }

    private static void MapReconciliationEndpoints(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/reconciliation").RequireAuthorization().WithTags("Reconciliation");

        group.MapGet("/summary", async (ReconciliationService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetSummaryAsync(ct)));

        group.MapPost("/import", async (ImportBankStatementRequest req, ReconciliationService svc, CancellationToken ct) =>
            Results.Ok(await svc.ImportStatementAsync(req, ct)))
            .RequireAuthorization("FinanceWrite");

        group.MapPost("/import-csv", async (ImportCsvStatementRequest req, ReconciliationService svc, CancellationToken ct) =>
            Results.Ok(await svc.ImportCsvStatementAsync(req, ct)))
            .RequireAuthorization("FinanceWrite");

        group.MapPost("/run-matching", async (ReconciliationService svc, CancellationToken ct) =>
            Results.Ok(await svc.RunMatchingEngineAsync(ct)))
            .RequireAuthorization("FinanceWrite");

        group.MapPost("/manual-match", async (ManualReconcileRequest req, ReconciliationService svc, CancellationToken ct) =>
            Results.Ok(await svc.ManualMatchAsync(req, ct)))
            .RequireAuthorization("FinanceWrite");
    }

    private static void MapAuditEndpoints(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/audit").RequireAuthorization().WithTags("Audit");

        group.MapGet("/", async (string? module, string? entityType, string? search, int? take, AuditService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetLogsAsync(module, entityType, search, take ?? 150, ct)));

        group.MapGet("/verify-integrity", async (AuditService svc, CancellationToken ct) =>
            Results.Ok(await svc.VerifyIntegrityAsync(ct)));
    }

    private static void MapReportingEndpoints(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/reports").RequireAuthorization().WithTags("Reporting");

        group.MapGet("/dashboard", async (FinancialReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetExecutiveDashboardAsync(ct)));

        group.MapGet("/trial-balance.pdf", async (
            LedgerService ledger,
            IdentityService identity,
            FinancialPdfGenerator pdf,
            CancellationToken ct) =>
        {
            var tb = await ledger.GetTrialBalanceAsync(ct);
            var profile = await identity.GetCurrentProfileAsync(ct);
            var bytes = pdf.GenerateTrialBalancePdf(tb, profile.CompanyName);
            return Results.File(bytes, "application/pdf", $"LedgerFlow-TrialBalance-{DateTime.UtcNow:yyyyMMdd}.pdf");
        });

        group.MapGet("/reconciliation.pdf", async (
            ReconciliationService rec,
            IdentityService identity,
            FinancialPdfGenerator pdf,
            CancellationToken ct) =>
        {
            var summary = await rec.GetSummaryAsync(ct);
            var profile = await identity.GetCurrentProfileAsync(ct);
            var bytes = pdf.GenerateReconciliationReportPdf(summary, profile.CompanyName);
            return Results.File(bytes, "application/pdf", $"LedgerFlow-Reconciliation-{DateTime.UtcNow:yyyyMMdd}.pdf");
        });

        group.MapGet("/payments/{id:guid}/voucher.pdf", async (
            Guid id,
            PaymentService payments,
            IdentityService identity,
            FinancialPdfGenerator pdf,
            CancellationToken ct) =>
        {
            var payment = await payments.GetPaymentByIdAsync(id, ct);
            var profile = await identity.GetCurrentProfileAsync(ct);
            var bytes = pdf.GeneratePaymentVoucherPdf(payment, profile.CompanyName);
            return Results.File(bytes, "application/pdf", $"LedgerFlow-Voucher-{payment.PaymentReference}.pdf");
        });
    }

    private static void MapSystemEndpoints(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/system").RequireAuthorization().WithTags("System");

        group.MapGet("/outbox", async (LedgerFlowDbContext db, CancellationToken ct) =>
        {
            var messages = await db.OutboxMessages
                .AsNoTracking()
                .OrderByDescending(m => m.OccurredOnUtc)
                .Take(100)
                .ToListAsync(ct);
            return Results.Ok(messages);
        });

        group.MapPost("/outbox/process", async (OutboxProcessorJob processor, CancellationToken ct) =>
        {
            var count = await processor.ProcessBatchAsync(100, ct);
            return Results.Ok(new { ProcessedCount = count, ProcessedAtUtc = DateTime.UtcNow });
        }).RequireAuthorization("FinanceWrite");
    }
}
