namespace LedgerFlow.Shared.Domain;

public class DomainException : Exception
{
    public string Code { get; }

    public DomainException(string message, string code = "DOMAIN_RULE_VIOLATION")
        : base(message)
    {
        Code = code;
    }
}

public sealed class NotFoundException : DomainException
{
    public NotFoundException(string entityName, object key)
        : base($"{entityName} with identifier '{key}' was not found.", "NOT_FOUND")
    {
    }
}

public sealed class ConflictException : DomainException
{
    public ConflictException(string message, string code = "CONFLICT")
        : base(message, code)
    {
    }
}

public sealed class ForbiddenException : DomainException
{
    public ForbiddenException(string message)
        : base(message, "FORBIDDEN")
    {
    }
}

public sealed class ValidationException : DomainException
{
    public IReadOnlyDictionary<string, string[]> Errors { get; }

    public ValidationException(string message, IDictionary<string, string[]>? errors = null)
        : base(message, "VALIDATION_ERROR")
    {
        Errors = errors is null
            ? new Dictionary<string, string[]>()
            : new Dictionary<string, string[]>(errors);
    }
}
