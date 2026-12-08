using LedgerFlow.Modules.Approvals.Domain;
using LedgerFlow.Shared.Contracts;
using LedgerFlow.Shared.Domain;
using LedgerFlow.Shared.Outbox;
using LedgerFlow.Shared.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Modules.Approvals.Application;

public interface IApprovalsDbContext
{
    DbSet<ApprovalRule> ApprovalRules { get; }
    DbSet<ApprovalWorkflow> ApprovalWorkflows { get; }
    DbSet<ApprovalStep> ApprovalSteps { get; }
}

public sealed record ApprovalDecisionRequest(string? Comment, long? ExpectedVersion = null);
public sealed record ApprovalRejectionRequest(string Reason, long? ExpectedVersion = null);

public sealed record ApprovalStepDto(
    Guid Id,
    int StepOrder,
    string RequiredRole,
    string Status,
    Guid? ApproverUserId,
    string? ApproverEmail,
    string? Comment,
    DateTime? DecidedAtUtc);

public sealed record ApprovalWorkflowDto(
    Guid Id,
    Guid InvoiceId,
    string InvoiceNumber,
    string VendorName,
    decimal Amount,
    string Currency,
    Guid RequestedByUserId,
    string MatchedRuleName,
    string Status,
    int CurrentStepOrder,
    string? CurrentRequiredRole,
    DateTime CreatedAtUtc,
    DateTime? CompletedAtUtc,
    long Version,
    IReadOnlyList<ApprovalStepDto> Steps);

public sealed record ApprovalRuleDto(
    Guid Id,
    string Name,
    decimal MinAmount,
    decimal? MaxAmount,
    IReadOnlyList<string> RequiredRoles,
    int Priority,
    bool IsActive);

public sealed class ApprovalService(
    IApprovalsDbContext db,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IInvoiceGateway invoiceGateway,
    IOutboxWriter outbox,
    IAuditWriter auditWriter) : IApprovalOrchestrator
{
    public async Task<Guid> StartApprovalWorkflowAsync(
        Guid invoiceId,
        string invoiceNumber,
        string vendorName,
        decimal totalAmount,
        string currency,
        Guid requestedByUserId,
        CancellationToken ct = default)
    {
        var rules = await db.ApprovalRules
            .AsNoTracking()
            .Where(r => r.CompanyId == currentUser.CompanyId && r.IsActive)
            .OrderBy(r => r.Priority)
            .ToListAsync(ct);

        var matchedRule = rules.FirstOrDefault(r => r.Matches(totalAmount));
        var ruleName = matchedRule?.Name ?? "Default Single-Stage Policy";
        var requiredRoles = matchedRule?.GetRequiredRoles() ?? [LedgerFlowRoles.Manager];

        var workflow = ApprovalWorkflow.Start(
            currentUser.CompanyId,
            invoiceId,
            invoiceNumber,
            vendorName,
            totalAmount,
            currency,
            requestedByUserId,
            ruleName,
            requiredRoles);

        db.ApprovalWorkflows.Add(workflow);

        outbox.Enqueue("approval.workflow_started", new
        {
            workflow.Id,
            workflow.InvoiceId,
            workflow.InvoiceNumber,
            workflow.MatchedRuleName,
            RequiredRoles = requiredRoles
        }, currentUser.CorrelationId);

        await unitOfWork.SaveChangesAsync(ct);

        await auditWriter.RecordAsync(
            "Approvals",
            "ApprovalWorkflowStarted",
            nameof(ApprovalWorkflow),
            workflow.Id.ToString(),
            null,
            new { workflow.InvoiceNumber, workflow.Amount, workflow.MatchedRuleName, RequiredRoles = requiredRoles },
            ct: ct);

        return workflow.Id;
    }

    public async Task<ApprovalWorkflowDto> ApproveAsync(Guid workflowId, ApprovalDecisionRequest request, CancellationToken ct = default)
    {
        var workflow = await db.ApprovalWorkflows
            .Include(w => w.Steps)
            .FirstOrDefaultAsync(w => w.Id == workflowId && w.CompanyId == currentUser.CompanyId, ct)
            ?? throw new NotFoundException(nameof(ApprovalWorkflow), workflowId);

        if (request.ExpectedVersion.HasValue && workflow.Version != request.ExpectedVersion.Value)
            throw new ConflictException(
                $"Optimistic concurrency conflict on ApprovalWorkflow '{workflowId}'.",
                "CONCURRENCY_CONFLICT");

        var before = new { Status = workflow.Status.ToString(), workflow.CurrentStepOrder, workflow.Version };
        var fullyApproved = false;

        await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            fullyApproved = workflow.ApproveCurrentStep(
                currentUser.UserId,
                currentUser.Email,
                currentUser.Roles,
                request.Comment);

            await unitOfWork.SaveChangesAsync(token);

            if (fullyApproved)
            {
                await invoiceGateway.MarkApprovedAsync(workflow.InvoiceId, token);
                outbox.Enqueue("approval.workflow_approved", new
                {
                    workflow.Id,
                    workflow.InvoiceId,
                    workflow.InvoiceNumber,
                    ApprovedBy = currentUser.Email
                }, currentUser.CorrelationId);
            }
            else
            {
                outbox.Enqueue("approval.step_approved", new
                {
                    workflow.Id,
                    workflow.InvoiceId,
                    workflow.CurrentStepOrder,
                    ApprovedBy = currentUser.Email
                }, currentUser.CorrelationId);
            }

            await unitOfWork.SaveChangesAsync(token);
        }, ct: ct);

        await auditWriter.RecordAsync(
            "Approvals",
            fullyApproved ? "ApprovalWorkflowFullyApproved" : "ApprovalStepApproved",
            nameof(ApprovalWorkflow),
            workflow.Id.ToString(),
            before,
            new { Status = workflow.Status.ToString(), workflow.CurrentStepOrder, request.Comment, workflow.Version },
            ct: ct);

        return ToDto(workflow);
    }

    public async Task<ApprovalWorkflowDto> RejectAsync(Guid workflowId, ApprovalRejectionRequest request, CancellationToken ct = default)
    {
        var workflow = await db.ApprovalWorkflows
            .Include(w => w.Steps)
            .FirstOrDefaultAsync(w => w.Id == workflowId && w.CompanyId == currentUser.CompanyId, ct)
            ?? throw new NotFoundException(nameof(ApprovalWorkflow), workflowId);

        if (request.ExpectedVersion.HasValue && workflow.Version != request.ExpectedVersion.Value)
            throw new ConflictException(
                $"Optimistic concurrency conflict on ApprovalWorkflow '{workflowId}'.",
                "CONCURRENCY_CONFLICT");

        var before = new { Status = workflow.Status.ToString(), workflow.CurrentStepOrder, workflow.Version };

        await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            workflow.RejectCurrentStep(currentUser.UserId, currentUser.Email, currentUser.Roles, request.Reason);
            await invoiceGateway.MarkRejectedAsync(workflow.InvoiceId, request.Reason, token);

            outbox.Enqueue("approval.workflow_rejected", new
            {
                workflow.Id,
                workflow.InvoiceId,
                workflow.InvoiceNumber,
                RejectedBy = currentUser.Email,
                request.Reason
            }, currentUser.CorrelationId);

            await unitOfWork.SaveChangesAsync(token);
        }, ct: ct);

        await auditWriter.RecordAsync(
            "Approvals",
            "ApprovalWorkflowRejected",
            nameof(ApprovalWorkflow),
            workflow.Id.ToString(),
            before,
            new { Status = workflow.Status.ToString(), request.Reason, workflow.Version },
            ct: ct);

        return ToDto(workflow);
    }

    public async Task<IReadOnlyList<ApprovalWorkflowDto>> GetWorkflowsAsync(string? status = null, CancellationToken ct = default)
    {
        var query = db.ApprovalWorkflows
            .AsNoTracking()
            .Include(w => w.Steps)
            .Where(w => w.CompanyId == currentUser.CompanyId);

        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<ApprovalWorkflowStatus>(status, true, out var parsed))
            query = query.Where(w => w.Status == parsed);

        var items = await query.OrderByDescending(w => w.CreatedAtUtc).ToListAsync(ct);
        return items.Select(ToDto).ToList();
    }

    public async Task<IReadOnlyList<ApprovalRuleDto>> GetRulesAsync(CancellationToken ct = default)
    {
        var rules = await db.ApprovalRules
            .AsNoTracking()
            .Where(r => r.CompanyId == currentUser.CompanyId)
            .OrderBy(r => r.Priority)
            .ToListAsync(ct);

        return rules.Select(r => new ApprovalRuleDto(
            r.Id,
            r.Name,
            r.MinAmount,
            r.MaxAmount,
            r.GetRequiredRoles(),
            r.Priority,
            r.IsActive)).ToList();
    }

    private static ApprovalWorkflowDto ToDto(ApprovalWorkflow w)
    {
        var orderedSteps = w.Steps.OrderBy(s => s.StepOrder).ToList();
        var pendingStep = orderedSteps.FirstOrDefault(s => s.Status == ApprovalStepStatus.Pending);

        return new ApprovalWorkflowDto(
            w.Id,
            w.InvoiceId,
            w.InvoiceNumber,
            w.VendorName,
            w.Amount,
            w.Currency,
            w.RequestedByUserId,
            w.MatchedRuleName,
            w.Status.ToString(),
            w.CurrentStepOrder,
            pendingStep?.RequiredRole,
            w.CreatedAtUtc,
            w.CompletedAtUtc,
            w.Version,
            orderedSteps.Select(s => new ApprovalStepDto(
                s.Id,
                s.StepOrder,
                s.RequiredRole,
                s.Status.ToString(),
                s.ApproverUserId,
                s.ApproverEmail,
                s.Comment,
                s.DecidedAtUtc)).ToList());
    }
}
