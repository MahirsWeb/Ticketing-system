using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using TicketSystemTech.Application.Common.Interfaces;
using TicketSystemTech.Domain.Enums;

namespace TicketSystemTech.Infrastructure.Services;

public class CurrentUserService : ICurrentUserService
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public CurrentUserService(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    /// <summary>The claim the status middleware adds to the request (never the token) for each branch beyond the one on the account.</summary>
    public const string ExtraDepartmentClaim = "extraDepartmentId";

    private ClaimsPrincipal? User => _httpContextAccessor.HttpContext?.User;

    public bool IsAuthenticated => User?.Identity?.IsAuthenticated ?? false;

    public Guid? UserId
    {
        get
        {
            var value = User?.FindFirstValue(ClaimTypes.NameIdentifier);
            return Guid.TryParse(value, out var id) ? id : null;
        }
    }

    public UserRole? Role
    {
        get
        {
            var value = User?.FindFirstValue(ClaimTypes.Role);
            return Enum.TryParse<UserRole>(value, out var role) ? role : null;
        }
    }

    public Guid? CompanyId
    {
        get
        {
            var value = User?.FindFirstValue("companyId");
            return Guid.TryParse(value, out var id) ? id : null;
        }
    }

    public Guid? DepartmentId
    {
        get
        {
            var value = User?.FindFirstValue("departmentId");
            return Guid.TryParse(value, out var id) ? id : null;
        }
    }

    public IReadOnlyList<Guid> DepartmentIds
    {
        get
        {
            var ids = new List<Guid>();
            if (DepartmentId is { } home) ids.Add(home);
            foreach (var claim in User?.FindAll(ExtraDepartmentClaim) ?? Enumerable.Empty<Claim>())
                if (Guid.TryParse(claim.Value, out var id) && !ids.Contains(id)) ids.Add(id);
            return ids;
        }
    }
}
