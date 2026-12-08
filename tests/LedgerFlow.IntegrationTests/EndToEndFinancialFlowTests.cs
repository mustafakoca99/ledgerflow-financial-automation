using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LedgerFlow.Modules.Approvals.Application;
using LedgerFlow.Modules.Audit.Application;
using LedgerFlow.Modules.Identity.Application;
using LedgerFlow.Modules.Invoices.Application;
using LedgerFlow.Modules.Ledger.Application;
using LedgerFlow.Modules.Payments.Application;
using LedgerFlow.Modules.Reconciliation.Application;
using LedgerFlow.Modules.Reporting.Application;
using LedgerFlow.Shared.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace LedgerFlow.IntegrationTests;

public sealed class LedgerFlowApiFactory : WebApplicationFactory<Program>
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"ledgerflow_test_{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("ConnectionStrings:Sqlite", $"Data Source={_dbPath}");
        builder.UseSetting("Hangfire:Enabled", "false");
        builder.UseSetting("Workers:OutboxEnabled", "false");
        builder.UseSetting("Redis:Enabled", "false");
        builder.UseSetting("RabbitMq:Enabled", "false");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try
        {
            if (File.Exists(_dbPath))
                File.Delete(_dbPath);
        }
        catch
        {
            // ignore file lock cleanup on Windows
        }
    }
}

public sealed class EndToEndFinancialFlowTests
{
    private static async Task<string> LoginAsync(HttpClient client, string email)
    {
        var resp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, "LedgerFlow123!"));
        resp.EnsureSuccessStatusCode();
        var body = await resp.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(body);
        return body!.AccessToken;
    }

    [Fact]
    public async Task FullFinancialLifecycle_InvoiceToApprovalToIdempotentPaymentToReconciliationAndPdf()
    {
        await using var factory = new LedgerFlowApiFactory();
        using var client = factory.CreateClient();

        // 1. Accountant creates & submits a Tier-1 invoice (12,000 TRY)
        var accountantToken = await LoginAsync(client, "accountant@ledgerflow.io");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accountantToken);

        var vendorIban = IbanValidator.GenerateValidIban("TR", "0006200077776666555544");
        var createResp = await client.PostAsJsonAsync("/api/invoices", new CreateInvoiceRequest(
            "INV-E2E-001",
            "Integration Vendor Ltd.",
            "7788990011",
            vendorIban,
            "TRY",
            DateTime.UtcNow,
            DateTime.UtcNow.AddDays(15),
            "End-to-end integration test invoice",
            [new CreateInvoiceLineRequest("API Gateway License", 1m, 10_000m, 20m, "6100")]));

        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var invoice = await createResp.Content.ReadFromJsonAsync<InvoiceDto>();
        Assert.NotNull(invoice);
        Assert.Equal(12_000m, invoice!.TotalAmount);

        // Stale optimistic concurrency version must return 409 Conflict
        var staleSubmit = await client.PostAsJsonAsync($"/api/invoices/{invoice.Id}/submit", new SubmitInvoiceRequest(ExpectedVersion: 999));
        Assert.Equal(HttpStatusCode.Conflict, staleSubmit.StatusCode);

        // Valid submit starts approval workflow
        var submitResp = await client.PostAsJsonAsync($"/api/invoices/{invoice.Id}/submit", new SubmitInvoiceRequest(invoice.Version));
        submitResp.EnsureSuccessStatusCode();
        var submitted = await submitResp.Content.ReadFromJsonAsync<InvoiceDto>();
        Assert.Equal("PendingApproval", submitted!.Status);
        Assert.NotNull(submitted.ApprovalWorkflowId);

        // 2. Segregation of Duties: Accountant cannot approve own invoice (403 Forbidden)
        var selfApprove = await client.PostAsJsonAsync(
            $"/api/approvals/workflows/{submitted.ApprovalWorkflowId}/approve",
            new ApprovalDecisionRequest("Self approve attempt"));
        Assert.Equal(HttpStatusCode.Forbidden, selfApprove.StatusCode);

        // 3. Manager logs in and approves Tier-1 workflow -> automatically posts AP Accrual Double-Entry
        var managerToken = await LoginAsync(client, "manager@ledgerflow.io");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", managerToken);

        var approveResp = await client.PostAsJsonAsync(
            $"/api/approvals/workflows/{submitted.ApprovalWorkflowId}/approve",
            new ApprovalDecisionRequest("Manager approved"));
        approveResp.EnsureSuccessStatusCode();
        var wf = await approveResp.Content.ReadFromJsonAsync<ApprovalWorkflowDto>();
        Assert.Equal("Approved", wf!.Status);

        // 4. Accountant issues Idempotent Payment Order and tests replay + payload mismatch
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accountantToken);
        var idempKey = $"e2e-key-{Guid.NewGuid():N}";
        var payReq = new CreatePaymentOrderRequest(invoice.Id, "Eft", DateTime.UtcNow, ExecuteImmediately: true);

        using var firstPayMsg = new HttpRequestMessage(HttpMethod.Post, "/api/payments")
        {
            Content = JsonContent.Create(payReq)
        };
        firstPayMsg.Headers.Add("Idempotency-Key", idempKey);
        var firstPayResp = await client.SendAsync(firstPayMsg);
        Assert.Equal(HttpStatusCode.Created, firstPayResp.StatusCode);
        Assert.Equal("false", firstPayResp.Headers.GetValues("X-Idempotency-Replayed").First());
        var payment = await firstPayResp.Content.ReadFromJsonAsync<PaymentOrderDto>();
        Assert.NotNull(payment);
        Assert.Equal("Executed", payment!.Status);

        // Exact retry with same Idempotency-Key -> Replayed without double execution!
        using var replayMsg = new HttpRequestMessage(HttpMethod.Post, "/api/payments")
        {
            Content = JsonContent.Create(payReq)
        };
        replayMsg.Headers.Add("Idempotency-Key", idempKey);
        var replayResp = await client.SendAsync(replayMsg);
        Assert.Equal(HttpStatusCode.OK, replayResp.StatusCode);
        Assert.Equal("true", replayResp.Headers.GetValues("X-Idempotency-Replayed").First());
        var replayedPayment = await replayResp.Content.ReadFromJsonAsync<PaymentOrderDto>();
        Assert.Equal(payment.Id, replayedPayment!.Id);

        // Reuse same Idempotency-Key with DIFFERENT payload -> 409 Conflict!
        using var mismatchMsg = new HttpRequestMessage(HttpMethod.Post, "/api/payments")
        {
            Content = JsonContent.Create(new CreatePaymentOrderRequest(invoice.Id, "Swift", DateTime.UtcNow, ExecuteImmediately: false))
        };
        mismatchMsg.Headers.Add("Idempotency-Key", idempKey);
        var mismatchResp = await client.SendAsync(mismatchMsg);
        Assert.Equal(HttpStatusCode.Conflict, mismatchResp.StatusCode);

        // 5. Import Bank Statement CSV -> Auto-Matches Executed Payment
        var csv = $"""
            ExternalId,Date,Amount,Currency,Direction,CounterpartyName,CounterpartyIban,Reference
            BNK-E2E-101,{DateTime.UtcNow:yyyy-MM-dd},12000.00,TRY,Debit,Integration Vendor Ltd.,{vendorIban},EFT {payment.PaymentReference}
            """;
        var importResp = await client.PostAsJsonAsync("/api/reconciliation/import-csv", new ImportCsvStatementRequest(
            "e2e_bank.csv", "Test Bank", vendorIban, csv, RunMatchingImmediately: true));
        importResp.EnsureSuccessStatusCode();
        var importResult = await importResp.Content.ReadFromJsonAsync<ImportResultDto>();
        Assert.Equal(1, importResult!.ImportedCount);
        Assert.Equal(1, importResult.AutoMatchedCount);

        // 6. Verify Double-Entry Trial Balance is 100% balanced (GrandTotalDebit == GrandTotalCredit)
        var tb = await client.GetFromJsonAsync<TrialBalanceDto>("/api/ledger/trial-balance");
        Assert.NotNull(tb);
        Assert.True(tb!.IsBalanced);
        Assert.Equal(tb.GrandTotalDebit, tb.GrandTotalCredit);

        // 7. Verify Dapper Executive Dashboard, QuestPDF Exports & Cryptographic Audit Integrity
        var dashboard = await client.GetFromJsonAsync<ExecutiveDashboardDto>("/api/reports/dashboard");
        Assert.NotNull(dashboard);
        Assert.True(dashboard!.TotalInvoices >= 6);

        var pdfBytes = await client.GetByteArrayAsync("/api/reports/trial-balance.pdf");
        Assert.True(pdfBytes.Length > 1000);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdfBytes[..4]));

        var recPdfBytes = await client.GetByteArrayAsync("/api/reports/reconciliation.pdf");
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(recPdfBytes[..4]));

        var integrity = await client.GetFromJsonAsync<AuditIntegrityResultDto>("/api/audit/verify-integrity");
        Assert.NotNull(integrity);
        Assert.True(integrity!.IsIntact);
        Assert.True(integrity.TotalChecked >= 8);
    }

    [Fact]
    public async Task ReversingExecutedPayment_CreatesCompensatingJournalAndPreservesTrialBalance()
    {
        await using var factory = new LedgerFlowApiFactory();
        using var client = factory.CreateClient();

        var adminToken = await LoginAsync(client, "admin@ledgerflow.io");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var payments = await client.GetFromJsonAsync<List<PaymentOrderDto>>("/api/payments");
        var executed = payments!.First(p => p.Status == "Executed");

        var reverseResp = await client.PostAsJsonAsync(
            $"/api/payments/{executed.Id}/reverse",
            new ReversePaymentRequest("Bank recall requested by vendor", executed.Version));
        reverseResp.EnsureSuccessStatusCode();

        var reversed = await reverseResp.Content.ReadFromJsonAsync<PaymentOrderDto>();
        Assert.Equal("Reversed", reversed!.Status);
        Assert.NotNull(reversed.ReversalJournalEntryId);

        // Trial balance must remain 100% balanced after reversal
        var tb = await client.GetFromJsonAsync<TrialBalanceDto>("/api/ledger/trial-balance");
        Assert.True(tb!.IsBalanced);
        Assert.Equal(tb.GrandTotalDebit, tb.GrandTotalCredit);
    }
}
