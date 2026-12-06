using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using PCS.Domain.Entities;
using PCS.Domain.Entities.Security;
using PCS.Application.Identity.Interfaces;
using PCS.Infrastructure.Persistence;
using PCS.Infrastructure.Services.Identity;
using PCS.API.Middleware;
using PCS.API.Security;

namespace PCS.Application.Tests.Security;

public sealed class TenantContextMiddlewareTests
{
    [Fact]
    public void Current_tenant_does_not_trust_jwt_claims_without_middleware_context()
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
            new Claim("company_id", Guid.NewGuid().ToString()),
            new Claim("platform_admin", "true")
        };
        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"))
        };
        var accessor = new HttpContextAccessor { HttpContext = httpContext };
        var currentTenant = new CurrentTenant(accessor);

        Assert.Null(currentTenant.UserId);
        Assert.Null(currentTenant.CompanyId);
        Assert.False(currentTenant.IsPlatformAdmin);
        Assert.False(currentTenant.IsGlobalScope);
    }

    [Fact]
    public async Task Soft_deleted_user_is_rejected_even_with_active_membership()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<PCSDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var dbContext = new PCSDbContext(options);
        await dbContext.Database.EnsureCreatedAsync();

        var (user, company) = await SeedAsync(
            dbContext,
            userIsDeleted: true,
            membershipIsDeleted: false);

        bool nextCalled = false;
        var middleware = new TenantContextMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        var context = CreateHttpContext(user.Id, company.Id);
        await middleware.InvokeAsync(context, dbContext, CreateJwtService());

        Assert.Equal(StatusCodes.Status401Unauthorized, context.Response.StatusCode);
        Assert.False(nextCalled);
    }

    [Fact]
    public async Task Soft_deleted_membership_is_rejected_even_when_still_active()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<PCSDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var dbContext = new PCSDbContext(options);
        await dbContext.Database.EnsureCreatedAsync();

        var (user, company) = await SeedAsync(
            dbContext,
            userIsDeleted: false,
            membershipIsDeleted: true);

        bool nextCalled = false;
        var middleware = new TenantContextMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        var context = CreateHttpContext(user.Id, company.Id);
        await middleware.InvokeAsync(context, dbContext, CreateJwtService());

        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
        Assert.False(nextCalled);
    }

    [Fact]
    public async Task Active_user_with_active_membership_reaches_next_middleware()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<PCSDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var dbContext = new PCSDbContext(options);
        await dbContext.Database.EnsureCreatedAsync();

        var (user, company) = await SeedAsync(
            dbContext,
            userIsDeleted: false,
            membershipIsDeleted: false);

        bool nextCalled = false;
        var middleware = new TenantContextMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        var context = CreateHttpContext(user.Id, company.Id);
        await middleware.InvokeAsync(context, dbContext, CreateJwtService());

        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.True(nextCalled);
        Assert.Equal(user.Id, context.Items["PCS.UserId"]);
        Assert.Equal(company.Id, context.Items["PCS.CompanyId"]);
    }

    [Fact]
    public async Task Platform_admin_can_access_inactive_company_but_not_deleted_company()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<PCSDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var dbContext = new PCSDbContext(options);
        await dbContext.Database.EnsureCreatedAsync();

        var user = new User
        {
            Id = Guid.NewGuid(),
            UserName = "platform-admin",
            PasswordHash = "not-used",
            IsActive = true,
            IsSystemUser = true
        };
        var inactiveCompany = new Company
        {
            Id = Guid.NewGuid(),
            Code = "PLATFORM-INACTIVE",
            Name = "Inactive Company",
            IsActive = false
        };
        var deletedCompany = new Company
        {
            Id = Guid.NewGuid(),
            Code = "PLATFORM-DELETED",
            Name = "Deleted Company",
            IsActive = false,
            IsDeleted = true
        };

        var platformRole = new Role
        {
            Id = Guid.NewGuid(),
            Code = "SUPER_ADMIN",
            Name = "Platform Administrator",
            Scope = "Platform",
            IsActive = true,
            IsSystemRole = true
        };
        var platformAssignment = new UserRole
        {
            UserId = user.Id,
            RoleId = platformRole.Id,
            CompanyId = null,
            IsActive = true
        };

        dbContext.AddRange(
            user,
            platformRole,
            platformAssignment,
            inactiveCompany,
            deletedCompany);
        await dbContext.SaveChangesAsync();

        bool inactiveNextCalled = false;
        var inactiveMiddleware = new TenantContextMiddleware(_ =>
        {
            inactiveNextCalled = true;
            return Task.CompletedTask;
        });
        var inactiveContext = CreateHttpContext(
            user.Id,
            inactiveCompany.Id,
            isPlatformAdmin: true,
            roles: ["SUPER_ADMIN"]);

        await inactiveMiddleware.InvokeAsync(inactiveContext, dbContext, CreateJwtService());

        Assert.Equal(StatusCodes.Status200OK, inactiveContext.Response.StatusCode);
        Assert.True(inactiveNextCalled);

        bool deletedNextCalled = false;
        var deletedMiddleware = new TenantContextMiddleware(_ =>
        {
            deletedNextCalled = true;
            return Task.CompletedTask;
        });
        var deletedContext = CreateHttpContext(
            user.Id,
            deletedCompany.Id,
            isPlatformAdmin: true,
            roles: ["SUPER_ADMIN"]);

        await deletedMiddleware.InvokeAsync(deletedContext, dbContext, CreateJwtService());

        Assert.Equal(StatusCodes.Status404NotFound, deletedContext.Response.StatusCode);
        Assert.False(deletedNextCalled);
    }

    [Fact]
    public async Task Revoked_platform_admin_assignment_is_not_overridden_by_jwt_claim()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<PCSDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var dbContext = new PCSDbContext(options);
        await dbContext.Database.EnsureCreatedAsync();

        var user = new User
        {
            Id = Guid.NewGuid(),
            UserName = "revoked-platform-admin",
            PasswordHash = "not-used",
            IsActive = true,
            IsSystemUser = true
        };
        var inactiveCompany = new Company
        {
            Id = Guid.NewGuid(),
            Code = "REVOKED-PLATFORM",
            Name = "Inactive Company",
            IsActive = false
        };

        dbContext.AddRange(user, inactiveCompany);
        await dbContext.SaveChangesAsync();

        bool nextCalled = false;
        var middleware = new TenantContextMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        var context = CreateHttpContext(
            user.Id,
            inactiveCompany.Id,
            isPlatformAdmin: true);

        await middleware.InvokeAsync(context, dbContext, CreateJwtService());

        Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
        Assert.False(nextCalled);
    }

    private static async Task<(User User, Company Company)> SeedAsync(
        PCSDbContext dbContext,
        bool userIsDeleted,
        bool membershipIsDeleted)
    {
        var company = new Company
        {
            Id = Guid.NewGuid(),
            Code = $"TENANT-{Guid.NewGuid():N}",
            Name = "Tenant Middleware Test Company",
            IsActive = true
        };

        var user = new User
        {
            Id = Guid.NewGuid(),
            UserName = $"tenant-{Guid.NewGuid():N}",
            PasswordHash = "not-used",
            IsActive = true,
            IsDeleted = userIsDeleted
        };

        var membership = new CompanyUser
        {
            Id = Guid.NewGuid(),
            CompanyId = company.Id,
            UserId = user.Id,
            IsActive = true,
            IsDeleted = membershipIsDeleted
        };

        dbContext.AddRange(company, user, membership);
        await dbContext.SaveChangesAsync();

        return (user, company);
    }

    [Fact]
    public async Task Role_assignment_revocation_invalidates_an_existing_access_token()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<PCSDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var dbContext = new PCSDbContext(options);
        await dbContext.Database.EnsureCreatedAsync();

        var (user, company) = await SeedAsync(
            dbContext,
            userIsDeleted: false,
            membershipIsDeleted: false);

        var role = new Role
        {
            Id = Guid.NewGuid(),
            Code = "PROJECT_EDITOR",
            Name = "Project Editor",
            Scope = "Company",
            IsActive = true
        };
        var permission = new Permission
        {
            Id = Guid.NewGuid(),
            Code = "PMS_PROJECT_EDIT",
            Name = "Edit project",
            Module = "PMS",
            IsActive = true
        };
        var assignment = new UserRole
        {
            UserId = user.Id,
            RoleId = role.Id,
            CompanyId = company.Id,
            IsActive = true
        };
        dbContext.AddRange(
            role,
            permission,
            assignment,
            new RolePermission { RoleId = role.Id, PermissionId = permission.Id });
        await dbContext.SaveChangesAsync();

        var jwtService = CreateJwtService();
        string originalStamp = jwtService.CreateSecurityStamp(
            user.Id,
            user.PasswordHash,
            company.Id,
            ["PROJECT_EDITOR"],
            ["PMS_PROJECT_EDIT"]);

        bool firstNextCalled = false;
        var middleware = new TenantContextMiddleware(_ =>
        {
            firstNextCalled = true;
            return Task.CompletedTask;
        });

        var firstContext = CreateHttpContext(
            user.Id,
            company.Id,
            securityStamp: originalStamp,
            roles: ["PROJECT_EDITOR"],
            permissions: ["PMS_PROJECT_EDIT"]);
        await middleware.InvokeAsync(firstContext, dbContext, jwtService);

        Assert.Equal(StatusCodes.Status200OK, firstContext.Response.StatusCode);
        Assert.True(firstNextCalled);

        assignment.IsActive = false;
        await dbContext.SaveChangesAsync();

        bool secondNextCalled = false;
        var secondMiddleware = new TenantContextMiddleware(_ =>
        {
            secondNextCalled = true;
            return Task.CompletedTask;
        });
        var secondContext = CreateHttpContext(
            user.Id,
            company.Id,
            securityStamp: originalStamp,
            roles: ["PROJECT_EDITOR"],
            permissions: ["PMS_PROJECT_EDIT"]);
        await secondMiddleware.InvokeAsync(secondContext, dbContext, jwtService);

        Assert.Equal(StatusCodes.Status401Unauthorized, secondContext.Response.StatusCode);
        Assert.False(secondNextCalled);

        // A newly issued token reflects the restored role assignment.
        assignment.IsActive = true;
        await dbContext.SaveChangesAsync();

        string permissionStamp = jwtService.CreateSecurityStamp(
            user.Id,
            user.PasswordHash,
            company.Id,
            ["PROJECT_EDITOR"],
            ["PMS_PROJECT_EDIT"]);

        bool permissionRequestReachedNext = false;
        var permissionMiddleware = new TenantContextMiddleware(_ =>
        {
            permissionRequestReachedNext = true;
            return Task.CompletedTask;
        });
        var permissionContext = CreateHttpContext(
            user.Id,
            company.Id,
            securityStamp: permissionStamp,
            roles: ["PROJECT_EDITOR"],
            permissions: ["PMS_PROJECT_EDIT"]);
        await permissionMiddleware.InvokeAsync(permissionContext, dbContext, jwtService);

        Assert.Equal(StatusCodes.Status200OK, permissionContext.Response.StatusCode);
        Assert.True(permissionRequestReachedNext);

        permission.IsActive = false;
        await dbContext.SaveChangesAsync();

        bool stalePermissionReachedNext = false;
        var stalePermissionMiddleware = new TenantContextMiddleware(_ =>
        {
            stalePermissionReachedNext = true;
            return Task.CompletedTask;
        });
        var stalePermissionContext = CreateHttpContext(
            user.Id,
            company.Id,
            securityStamp: permissionStamp,
            roles: ["PROJECT_EDITOR"],
            permissions: ["PMS_PROJECT_EDIT"]);
        await stalePermissionMiddleware.InvokeAsync(stalePermissionContext, dbContext, jwtService);

        Assert.Equal(StatusCodes.Status401Unauthorized, stalePermissionContext.Response.StatusCode);
        Assert.False(stalePermissionReachedNext);
    }

    [Fact]
    public async Task Missing_security_stamp_is_rejected()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<PCSDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var dbContext = new PCSDbContext(options);
        await dbContext.Database.EnsureCreatedAsync();

        var (user, company) = await SeedAsync(
            dbContext,
            userIsDeleted: false,
            membershipIsDeleted: false);

        bool nextCalled = false;
        var middleware = new TenantContextMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        var context = CreateHttpContext(user.Id, company.Id, includeSecurityStamp: false);
        await middleware.InvokeAsync(context, dbContext, CreateJwtService());

        Assert.Equal(StatusCodes.Status401Unauthorized, context.Response.StatusCode);
        Assert.False(nextCalled);
    }

    [Fact]
    public async Task Password_hash_change_invalidates_existing_access_token()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<PCSDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var dbContext = new PCSDbContext(options);
        await dbContext.Database.EnsureCreatedAsync();

        var (user, company) = await SeedAsync(
            dbContext,
            userIsDeleted: false,
            membershipIsDeleted: false);

        var jwtService = CreateJwtService();
        var context = CreateHttpContext(user.Id, company.Id);
        user.PasswordHash = "changed-password-hash";
        await dbContext.SaveChangesAsync();

        bool nextCalled = false;
        var middleware = new TenantContextMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context, dbContext, jwtService);

        Assert.Equal(StatusCodes.Status401Unauthorized, context.Response.StatusCode);
        Assert.False(nextCalled);
    }

    private static IJwtService CreateJwtService()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Secret"] = "pcs-unit-test-secret-at-least-32-characters",
                ["Jwt:Issuer"] = "PCS.Tests",
                ["Jwt:Audience"] = "PCS.Tests",
                ["Jwt:ExpirationMinutes"] = "60"
            })
            .Build();

        return new JwtService(configuration);
    }

    private static DefaultHttpContext CreateHttpContext(
        Guid userId,
        Guid companyId,
        bool isPlatformAdmin = false,
        bool includeSecurityStamp = true,
        string? securityStamp = null,
        IEnumerable<string>? roles = null,
        IEnumerable<string>? permissions = null)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new("company_id", companyId.ToString())
        };

        string[] roleValues = roles?.ToArray() ?? [];
        string[] permissionValues = permissions?.ToArray() ?? [];

        foreach (string role in roleValues)
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        foreach (string permission in permissionValues)
        {
            claims.Add(new Claim("permission", permission));
        }

        if (includeSecurityStamp)
        {
            claims.Add(new Claim(
                "security_stamp",
                securityStamp ?? CreateJwtService().CreateSecurityStamp(
                    userId,
                    "not-used",
                    companyId,
                    roleValues,
                    permissionValues)));
        }

        if (isPlatformAdmin)
        {
            claims.Add(new Claim("platform_admin", "true"));
        }

        var identity = new ClaimsIdentity(
            claims,
            authenticationType: "PCS-Test");

        return new DefaultHttpContext
        {
            User = new ClaimsPrincipal(identity)
        };
    }
}
