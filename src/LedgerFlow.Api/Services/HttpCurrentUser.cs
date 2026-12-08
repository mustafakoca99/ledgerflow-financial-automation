using System.Security.Claims;
using LedgerFlow.Shared.Contracts;

namespace LedgerFlow.Api.Services;

public sealed class HttpCurrentUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    public static readonly Guid SystemCompanyId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid SystemUserId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private ClaimsPrincipal? Principal => httpContextAccessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public Guid UserId
    {
        get
        {
            var raw = Principal?.FindFirstValue(ClaimTypes.NameIdentifier) ?? Principal?.FindFirstValue("sub");
            return Guid.TryParse(raw, out var id) ? id : SystemUserId;
        }
    }

    public Guid CompanyId
    {
        get
        {
            var raw = Principal?.FindFirstValue("company_id");
            return Guid.TryParse(raw, out var id) ? id : SystemCompanyId;
        }
    }

    public string Email => Principal?.FindFirstValue(ClaimTypes.Email) ?? Principal?.FindFirstValue("email") ?? "system@ledgerflow.io";

    public string FullName => Principal?.FindFirstValue(ClaimTypes.Name) ?? "System";

    public IReadOnlyCollection<string> Roles =>
        Principal?.FindAll(ClaimTypes.Role).Select(c => c.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
        ?? (IReadOnlyCollection<string>)[];

    public string CorrelationId =>
        httpContextAccessor.HttpContext?.TraceIdentifier ?? Guid.NewGuid().ToString("N");

    public string IpAddress =>
        httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";

    public bool IsInRole(string role) =>
        Roles.Contains(role, StringComparer.OrdinalIgnoreCase);
}
