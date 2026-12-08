using LedgerFlow.Modules.Identity.Domain;
using LedgerFlow.Shared.Contracts;
using LedgerFlow.Shared.Domain;
using LedgerFlow.Shared.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Modules.Identity.Application;

public interface IIdentityDbContext
{
    DbSet<Company> Companies { get; }
    DbSet<AppUser> Users { get; }
}

public sealed record LoginRequest(string Email, string Password);

public sealed record LoginResponse(
    string AccessToken,
    DateTime ExpiresAtUtc,
    UserProfileDto User);

public sealed record UserProfileDto(
    Guid Id,
    Guid CompanyId,
    string CompanyName,
    string BaseCurrency,
    string Email,
    string FullName,
    IReadOnlyList<string> Roles,
    bool IsActive,
    DateTime? LastLoginAtUtc);

public sealed record RegisterUserRequest(
    string Email,
    string FullName,
    string Password,
    IReadOnlyList<string> Roles);

public sealed record UpdateUserRolesRequest(IReadOnlyList<string> Roles);

public sealed class IdentityService(
    IIdentityDbContext db,
    IUnitOfWork unitOfWork,
    IPasswordHasher passwordHasher,
    IJwtTokenGenerator jwtGenerator,
    ICurrentUser currentUser,
    IAuditWriter auditWriter)
{
    public async Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == normalizedEmail, ct);

        if (user is null || !user.IsActive || !passwordHasher.Verify(request.Password, user.PasswordHash))
            throw new DomainException("Invalid email or password.", "INVALID_CREDENTIALS");

        var company = await db.Companies.FirstOrDefaultAsync(c => c.Id == user.CompanyId, ct)
            ?? throw new NotFoundException(nameof(Company), user.CompanyId);

        user.RecordLogin();
        await unitOfWork.SaveChangesAsync(ct);

        var (token, expiresAt) = jwtGenerator.GenerateToken(user, company);
        await auditWriter.RecordAsync(
            "Identity",
            "UserLoggedIn",
            nameof(AppUser),
            user.Id.ToString(),
            null,
            new { user.Email, Roles = user.GetRoles() },
            ct: ct);

        return new LoginResponse(token, expiresAt, ToDto(user, company));
    }

    public async Task<UserProfileDto> RegisterUserAsync(RegisterUserRequest request, CancellationToken ct = default)
    {
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var exists = await db.Users.AnyAsync(u => u.Email == normalizedEmail, ct);
        if (exists)
            throw new ConflictException($"A user with email '{normalizedEmail}' already exists.", "EMAIL_EXISTS");

        foreach (var role in request.Roles)
        {
            if (!LedgerFlowRoles.All.Contains(role, StringComparer.OrdinalIgnoreCase))
                throw new ValidationException($"Unknown role '{role}'. Allowed: {string.Join(", ", LedgerFlowRoles.All)}");
        }

        var company = await db.Companies.FirstOrDefaultAsync(c => c.Id == currentUser.CompanyId, ct)
            ?? throw new NotFoundException(nameof(Company), currentUser.CompanyId);

        var hash = passwordHasher.Hash(request.Password);
        var user = AppUser.Create(company.Id, normalizedEmail, request.FullName, hash, request.Roles);

        db.Users.Add(user);
        await unitOfWork.SaveChangesAsync(ct);

        await auditWriter.RecordAsync(
            "Identity",
            "UserRegistered",
            nameof(AppUser),
            user.Id.ToString(),
            null,
            new { user.Email, user.FullName, Roles = user.GetRoles() },
            ct: ct);

        return ToDto(user, company);
    }

    public async Task<IReadOnlyList<UserProfileDto>> GetCompanyUsersAsync(CancellationToken ct = default)
    {
        var company = await db.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == currentUser.CompanyId, ct)
            ?? throw new NotFoundException(nameof(Company), currentUser.CompanyId);

        var users = await db.Users.AsNoTracking()
            .Where(u => u.CompanyId == currentUser.CompanyId)
            .OrderBy(u => u.FullName)
            .ToListAsync(ct);

        return users.Select(u => ToDto(u, company)).ToList();
    }

    public async Task<UserProfileDto> UpdateRolesAsync(Guid userId, UpdateUserRolesRequest request, CancellationToken ct = default)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.CompanyId == currentUser.CompanyId, ct)
            ?? throw new NotFoundException(nameof(AppUser), userId);

        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == user.CompanyId, ct);
        var before = new { Roles = user.GetRoles() };
        user.UpdateRoles(request.Roles);
        await unitOfWork.SaveChangesAsync(ct);

        await auditWriter.RecordAsync(
            "Identity",
            "UserRolesUpdated",
            nameof(AppUser),
            user.Id.ToString(),
            before,
            new { Roles = user.GetRoles() },
            ct: ct);

        return ToDto(user, company);
    }

    public async Task<UserProfileDto> GetCurrentProfileAsync(CancellationToken ct = default)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == currentUser.UserId, ct)
            ?? throw new NotFoundException(nameof(AppUser), currentUser.UserId);
        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == user.CompanyId, ct);
        return ToDto(user, company);
    }

    private static UserProfileDto ToDto(AppUser user, Company company) =>
        new(
            user.Id,
            company.Id,
            company.Name,
            company.BaseCurrency,
            user.Email,
            user.FullName,
            user.GetRoles(),
            user.IsActive,
            user.LastLoginAtUtc);
}
