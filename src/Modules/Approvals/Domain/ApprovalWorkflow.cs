using LedgerFlow.Shared.Contracts;
using LedgerFlow.Shared.Domain;

namespace LedgerFlow.Modules.Approvals.Domain;

public enum ApprovalWorkflowStatus
{
    InProgress = 0,
    Approved = 1,
    Rejected = 2,
    Cancelled = 3
}

public enum ApprovalStepStatus
{
    Waiting = 0,
    Pending = 1,
    Approved = 2,
    Rejected = 3
}

public sealed class ApprovalRule : Entity
{
    public Guid CompanyId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public decimal MinAmount { get; private set; }
    public decimal? MaxAmount { get; private set; }
    public string RequiredRolesCsv { get; private set; } = string.Empty;
    public int Priority { get; private set; }
    public bool IsActive { get; private set; } = true;

    private ApprovalRule() { }

    public IReadOnlyList<string> GetRequiredRoles() =>
        RequiredRolesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static ApprovalRule Create(
        Guid companyId,
        string name,
        decimal minAmount,
        decimal? maxAmount,
        IEnumerable<string> requiredRoles,
        int priority)
    {
        if (minAmount < 0m)
            throw new DomainException("Minimum threshold amount cannot be negative.");
        if (maxAmount.HasValue && maxAmount.Value <= minAmount)
            throw new DomainException("Maximum threshold amount must exceed minimum amount.");

        var roles = requiredRoles.Select(r => r.Trim()).Where(r => !string.IsNullOrEmpty(r)).ToList();
        if (roles.Count == 0)
            throw new DomainException("An approval rule must require at least one approver role.");

        return new ApprovalRule
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            Name = name.Trim(),
            MinAmount = decimal.Round(minAmount, 4, MidpointRounding.ToEven),
            MaxAmount = maxAmount.HasValue ? decimal.Round(maxAmount.Value, 4, MidpointRounding.ToEven) : null,
            RequiredRolesCsv = string.Join(',', roles),
            Priority = priority,
            IsActive = true
        };
    }

    public bool Matches(decimal amount) =>
        IsActive && amount >= MinAmount && (!MaxAmount.HasValue || amount <= MaxAmount.Value);
}

public sealed class ApprovalStep : Entity
{
    public Guid WorkflowId { get; private set; }
    public int StepOrder { get; private set; }
    public string RequiredRole { get; private set; } = string.Empty;
    public ApprovalStepStatus Status { get; private set; } = ApprovalStepStatus.Waiting;
    public Guid? ApproverUserId { get; private set; }
    public string? ApproverEmail { get; private set; }
    public string? Comment { get; private set; }
    public DateTime? DecidedAtUtc { get; private set; }

    private ApprovalStep() { }

    public static ApprovalStep Create(Guid workflowId, int stepOrder, string requiredRole, bool isActiveFirst) =>
        new()
        {
            Id = Guid.NewGuid(),
            WorkflowId = workflowId,
            StepOrder = stepOrder,
            RequiredRole = requiredRole,
            Status = isActiveFirst ? ApprovalStepStatus.Pending : ApprovalStepStatus.Waiting
        };

    public void Activate()
    {
        if (Status != ApprovalStepStatus.Waiting)
            throw new DomainException($"Cannot activate step {StepOrder} from status {Status}.");
        Status = ApprovalStepStatus.Pending;
        MarkUpdated();
    }

    public void Approve(Guid approverUserId, string approverEmail, string? comment)
    {
        if (Status != ApprovalStepStatus.Pending)
            throw new DomainException($"Approval step {StepOrder} is not pending.");

        Status = ApprovalStepStatus.Approved;
        ApproverUserId = approverUserId;
        ApproverEmail = approverEmail;
        Comment = comment?.Trim();
        DecidedAtUtc = DateTime.UtcNow;
        MarkUpdated();
    }

    public void Reject(Guid approverUserId, string approverEmail, string reason)
    {
        if (Status != ApprovalStepStatus.Pending)
            throw new DomainException($"Approval step {StepOrder} is not pending.");
        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainException("A rejection reason is mandatory.");

        Status = ApprovalStepStatus.Rejected;
        ApproverUserId = approverUserId;
        ApproverEmail = approverEmail;
        Comment = reason.Trim();
        DecidedAtUtc = DateTime.UtcNow;
        MarkUpdated();
    }
}

public sealed class ApprovalWorkflow : AggregateRoot
{
    private readonly List<ApprovalStep> _steps = [];

    public Guid CompanyId { get; private set; }
    public Guid InvoiceId { get; private set; }
    public string InvoiceNumber { get; private set; } = string.Empty;
    public string VendorName { get; private set; } = string.Empty;
    public decimal Amount { get; private set; }
    public string Currency { get; private set; } = "TRY";
    public Guid RequestedByUserId { get; private set; }
    public string MatchedRuleName { get; private set; } = string.Empty;
    public ApprovalWorkflowStatus Status { get; private set; } = ApprovalWorkflowStatus.InProgress;
    public int CurrentStepOrder { get; private set; } = 1;
    public DateTime? CompletedAtUtc { get; private set; }

    public IReadOnlyCollection<ApprovalStep> Steps => _steps.AsReadOnly();

    private ApprovalWorkflow() { }

    public static ApprovalWorkflow Start(
        Guid companyId,
        Guid invoiceId,
        string invoiceNumber,
        string vendorName,
        decimal amount,
        string currency,
        Guid requestedByUserId,
        string matchedRuleName,
        IReadOnlyList<string> requiredRoles)
    {
        if (requiredRoles.Count == 0)
            throw new DomainException("Approval workflow requires at least one approval step.");

        var workflow = new ApprovalWorkflow
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            InvoiceId = invoiceId,
            InvoiceNumber = invoiceNumber,
            VendorName = vendorName,
            Amount = decimal.Round(amount, 4, MidpointRounding.ToEven),
            Currency = Money.Zero(currency).Currency,
            RequestedByUserId = requestedByUserId,
            MatchedRuleName = matchedRuleName,
            Status = ApprovalWorkflowStatus.InProgress,
            CurrentStepOrder = 1
        };

        for (var i = 0; i < requiredRoles.Count; i++)
        {
            workflow._steps.Add(ApprovalStep.Create(workflow.Id, i + 1, requiredRoles[i], isActiveFirst: i == 0));
        }

        return workflow;
    }

    /// <summary>
    /// Approves the currently active step while enforcing Segregation of Duties (SoD) and role authority.
    /// Returns true if the entire workflow is now fully approved.
    /// </summary>
    public bool ApproveCurrentStep(
        Guid approverUserId,
        string approverEmail,
        IReadOnlyCollection<string> approverRoles,
        string? comment)
    {
        if (Status != ApprovalWorkflowStatus.InProgress)
            throw new DomainException($"Workflow is already {Status} and cannot be approved.");

        if (approverUserId == RequestedByUserId)
            throw new ForbiddenException("Segregation of Duties violation: the invoice creator cannot approve their own invoice.");

        var currentStep = _steps.OrderBy(s => s.StepOrder).FirstOrDefault(s => s.Status == ApprovalStepStatus.Pending)
            ?? throw new DomainException("No pending approval step found.");

        var isAuthorized = approverRoles.Contains(currentStep.RequiredRole, StringComparer.OrdinalIgnoreCase)
                           || approverRoles.Contains(LedgerFlowRoles.Admin, StringComparer.OrdinalIgnoreCase);

        if (!isAuthorized)
            throw new ForbiddenException($"Step {currentStep.StepOrder} requires role '{currentStep.RequiredRole}'.");

        currentStep.Approve(approverUserId, approverEmail, comment);

        var nextStep = _steps.OrderBy(s => s.StepOrder).FirstOrDefault(s => s.StepOrder > currentStep.StepOrder);
        if (nextStep is not null)
        {
            nextStep.Activate();
            CurrentStepOrder = nextStep.StepOrder;
            IncrementVersion();
            return false;
        }

        Status = ApprovalWorkflowStatus.Approved;
        CompletedAtUtc = DateTime.UtcNow;
        IncrementVersion();
        return true;
    }

    public void RejectCurrentStep(
        Guid approverUserId,
        string approverEmail,
        IReadOnlyCollection<string> approverRoles,
        string reason)
    {
        if (Status != ApprovalWorkflowStatus.InProgress)
            throw new DomainException($"Workflow is already {Status} and cannot be rejected.");

        if (approverUserId == RequestedByUserId)
            throw new ForbiddenException("Segregation of Duties violation: the invoice creator cannot decide on their own invoice.");

        var currentStep = _steps.OrderBy(s => s.StepOrder).FirstOrDefault(s => s.Status == ApprovalStepStatus.Pending)
            ?? throw new DomainException("No pending approval step found.");

        var isAuthorized = approverRoles.Contains(currentStep.RequiredRole, StringComparer.OrdinalIgnoreCase)
                           || approverRoles.Contains(LedgerFlowRoles.Admin, StringComparer.OrdinalIgnoreCase);

        if (!isAuthorized)
            throw new ForbiddenException($"Step {currentStep.StepOrder} requires role '{currentStep.RequiredRole}'.");

        currentStep.Reject(approverUserId, approverEmail, reason);
        Status = ApprovalWorkflowStatus.Rejected;
        CompletedAtUtc = DateTime.UtcNow;
        IncrementVersion();
    }
}
