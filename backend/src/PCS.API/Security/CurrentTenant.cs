using Microsoft.AspNetCore.Http;
using PCS.Application.Common.Interfaces;

namespace PCS.API.Security;

public sealed class CurrentTenant : ICurrentTenant
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public CurrentTenant(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    private HttpContext? Context => _httpContextAccessor.HttpContext;

    // Tenant identity is populated only by TenantContextMiddleware after
    // authentication, security-stamp validation and membership checks.
    // JWT claims are inputs to that middleware, not a trusted fallback here.
    public Guid? UserId =>
        Context?.Items["PCS.UserId"] is Guid userId
            ? userId
            : null;

    public Guid? CompanyId =>
        Context?.Items["PCS.CompanyId"] is Guid companyId
            ? companyId
            : null;

    public bool IsPlatformAdmin =>
        Context?.Items["PCS.IsPlatformAdmin"] is bool value && value;

    public bool IsGlobalScope =>
        IsPlatformAdmin && !CompanyId.HasValue;
}
