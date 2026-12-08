using LedgerFlow.Shared.Domain;

namespace LedgerFlow.Modules.Identity.Domain;

public sealed class Company : AggregateRoot
{
    public string Name { get; private set; } = string.Empty;
    public string TaxId { get; private set; } = string.Empty;
    public string BaseCurrency { get; private set; } = "TRY";
    public string PrimaryIban { get; private set; } = string.Empty;
    public bool IsActive { get; private set; } = true;

    private Company() { }

    public static Company Create(string name, string taxId, string baseCurrency, string primaryIban)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainException("Company name is required.");
        if (string.IsNullOrWhiteSpace(taxId))
            throw new DomainException("Company tax ID is required.");

        var moneyCheck = Money.Zero(baseCurrency);
        if (!IbanValidator.IsValid(primaryIban, out var ibanErr))
            throw new DomainException($"Company primary IBAN is invalid: {ibanErr}");

        return new Company
        {
            Id = Guid.NewGuid(),
            Name = name.Trim(),
            TaxId = taxId.Trim(),
            BaseCurrency = moneyCheck.Currency,
            PrimaryIban = IbanValidator.Normalize(primaryIban),
            IsActive = true
        };
    }
}

public sealed class AppUser : AggregateRoot
{
    public Guid CompanyId { get; private set; }
    public string Email { get; private set; } = string.Empty;
    public string FullName { get; private set; } = string.Empty;
    public string PasswordHash { get; private set; } = string.Empty;
    public string RolesCsv { get; private set; } = string.Empty;
    public bool IsActive { get; private set; } = true;
    public DateTime? LastLoginAtUtc { get; private set; }

    private AppUser() { }

    public IReadOnlyList<string> GetRoles() =>
        RolesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static AppUser Create(Guid companyId, string email, string fullName, string passwordHash, IEnumerable<string> roles)
    {
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
            throw new DomainException("A valid email address is required.");
        if (string.IsNullOrWhiteSpace(fullName))
            throw new DomainException("Full name is required.");

        var roleList = roles.Select(r => r.Trim()).Where(r => !string.IsNullOrEmpty(r)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (roleList.Count == 0)
            throw new DomainException("At least one role must be assigned to the user.");

        return new AppUser
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            Email = email.Trim().ToLowerInvariant(),
            FullName = fullName.Trim(),
            PasswordHash = passwordHash,
            RolesCsv = string.Join(',', roleList),
            IsActive = true
        };
    }

    public void UpdateRoles(IEnumerable<string> roles)
    {
        var roleList = roles.Select(r => r.Trim()).Where(r => !string.IsNullOrEmpty(r)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (roleList.Count == 0)
            throw new DomainException("At least one role must remain assigned.");

        RolesCsv = string.Join(',', roleList);
        IncrementVersion();
    }

    public void RecordLogin()
    {
        LastLoginAtUtc = DateTime.UtcNow;
        MarkUpdated();
    }

    public void Deactivate()
    {
        IsActive = false;
        IncrementVersion();
    }
}
