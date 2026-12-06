using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PCS.Application.Common.Interfaces;
using PCS.Domain.Entities;
using PCS.Domain.Entities.Planning;
using PCS.Domain.Entities.Security;
using PCS.Infrastructure.Persistence;
using PCS.Infrastructure.Repositories;

namespace PCS.Application.Tests.Security;

public sealed class TenantIsolationTests
{
    [Fact]
    public async Task Global_role_assignments_are_visible_only_to_their_owner_outside_global_scope()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<PCSDbContext>()
            .UseSqlite(connection)
            .Options;

        Guid aliceId = Guid.NewGuid();
        Guid bobId = Guid.NewGuid();
        Guid roleId = Guid.NewGuid();
        var alice = new User
        {
            Id = aliceId,
            UserName = "global-role-alice",
            PasswordHash = "test-hash",
            IsActive = true
        };
        var bob = new User
        {
            Id = bobId,
            UserName = "global-role-bob",
            PasswordHash = "test-hash",
            IsActive = true
        };
        var role = new Role
        {
            Id = roleId,
            Code = "PLATFORM_AUDITOR",
            Name = "Platform Auditor",
            Scope = "Platform",
            IsActive = true
        };

        await using (var seed = new PCSDbContext(
            options,
            new TestTenant(null, true, aliceId)))
        {
            await seed.Database.EnsureCreatedAsync();
            seed.AddRange(
                alice,
                bob,
                role,
                new UserRole { UserId = aliceId, RoleId = roleId, CompanyId = null, IsActive = true },
                new UserRole { UserId = bobId, RoleId = roleId, CompanyId = null, IsActive = true });
            await seed.SaveChangesAsync();
        }

        Guid companyId = Guid.NewGuid();
        await using (var aliceTenant = new PCSDbContext(
            options,
            new TestTenant(companyId, false, aliceId)))
        {
            var visible = await aliceTenant.UserRoles.ToListAsync();
            Assert.Single(visible);
            Assert.Equal(aliceId, visible[0].UserId);
        }

        await using (var bobTenant = new PCSDbContext(
            options,
            new TestTenant(companyId, false, bobId)))
        {
            var visible = await bobTenant.UserRoles.ToListAsync();
            Assert.Single(visible);
            Assert.Equal(bobId, visible[0].UserId);
        }

        await using (var global = new PCSDbContext(
            options,
            new TestTenant(null, true, aliceId)))
        {
            Assert.Equal(2, await global.UserRoles.CountAsync());
        }
    }

    [Fact]
    public async Task Tenant_scope_filters_projects_plants_wbs_and_activities_including_key_lookups()
    {
        Guid companyAId = Guid.NewGuid();
        Guid companyBId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();

        await using var connection =
            new SqliteConnection("Data Source=:memory:");

        await connection.OpenAsync();

        var options =
            new DbContextOptionsBuilder<PCSDbContext>()
                .UseSqlite(connection)
                .Options;

        var companyA = new Company
        {
            Id = companyAId,
            Code = "A",
            Name = "Company A",
            IsActive = true
        };

        var companyB = new Company
        {
            Id = companyBId,
            Code = "B",
            Name = "Company B",
            IsActive = true
        };

        var userA = new User
        {
            Id = userId,
            UserName = "tenant-user-a",
            PasswordHash = "test-hash",
            FirstName = "Tenant",
            LastName = "User A",
            Email = "tenant-a@pcs.local",
            IsActive = true
        };

        var userB = new User
        {
            Id = Guid.NewGuid(),
            UserName = "tenant-user-b",
            PasswordHash = "test-hash",
            FirstName = "Tenant",
            LastName = "User B",
            Email = "tenant-b@pcs.local",
            IsActive = true
        };

        var membershipA = new CompanyUser
        {
            Id = Guid.NewGuid(),
            CompanyId = companyAId,
            Company = companyA,
            UserId = userA.Id,
            User = userA,
            IsActive = true
        };

        var membershipB = new CompanyUser
        {
            Id = Guid.NewGuid(),
            CompanyId = companyBId,
            Company = companyB,
            UserId = userA.Id,
            User = userA,
            IsActive = true
        };

        var membershipOtherUser = new CompanyUser
        {
            Id = Guid.NewGuid(),
            CompanyId = companyBId,
            Company = companyB,
            UserId = userB.Id,
            User = userB,
            IsActive = true
        };

        var plantA = new Plant
        {
            Id = Guid.NewGuid(),
            Code = "PA",
            Name = "Plant A",
            CompanyId = companyAId,
            Company = companyA,
            IsActive = true
        };

        var plantB = new Plant
        {
            Id = Guid.NewGuid(),
            Code = "PB",
            Name = "Plant B",
            CompanyId = companyBId,
            Company = companyB,
            IsActive = true
        };

        var projectA = new Project
        {
            Id = Guid.NewGuid(),
            Code = "P-A",
            Name = "Project A",
            CompanyId = companyAId,
            Company = companyA,
            PlantId = plantA.Id,
            Plant = plantA,
            StartDate = new DateOnly(2026, 1, 1),
            IsActive = true
        };

        var projectB = new Project
        {
            Id = Guid.NewGuid(),
            Code = "P-B",
            Name = "Project B",
            CompanyId = companyBId,
            Company = companyB,
            PlantId = plantB.Id,
            Plant = plantB,
            StartDate = new DateOnly(2026, 1, 1),
            IsActive = true
        };

        var wbsA = new WbsNode
        {
            Id = Guid.NewGuid(),
            ProjectId = projectA.Id,
            Project = projectA,
            Code = "A.1",
            Name = "WBS A"
        };

        var wbsB = new WbsNode
        {
            Id = Guid.NewGuid(),
            ProjectId = projectB.Id,
            Project = projectB,
            Code = "B.1",
            Name = "WBS B"
        };

        var activityA = new Activity
        {
            Id = Guid.NewGuid(),
            ProjectId = projectA.Id,
            Project = projectA,
            WbsNodeId = wbsA.Id,
            WbsNode = wbsA,
            Code = "A-001",
            Name = "Activity A"
        };

        var activityB = new Activity
        {
            Id = Guid.NewGuid(),
            ProjectId = projectB.Id,
            Project = projectB,
            WbsNodeId = wbsB.Id,
            WbsNode = wbsB,
            Code = "B-001",
            Name = "Activity B"
        };

        await using (var seedContext =
            new PCSDbContext(options, new TestTenant(null, true, userId)))
        {
            await seedContext.Database.EnsureCreatedAsync();

            seedContext.AddRange(
                companyA,
                companyB,
                userA,
                userB,
                membershipA,
                membershipB,
                membershipOtherUser,
                plantA,
                plantB,
                projectA,
                projectB,
                wbsA,
                wbsB,
                activityA,
                activityB);

            await seedContext.SaveChangesAsync();
        }

        await using (var tenantContext =
            new PCSDbContext(
                options,
                new TestTenant(companyAId, false, userId)))
        {
            Assert.Single(await tenantContext.Plants.ToListAsync());
            Assert.Single(await tenantContext.Projects.ToListAsync());
            Assert.Single(await tenantContext.WbsNodes.ToListAsync());
            Assert.Single(await tenantContext.Activities.ToListAsync());

            var companyMemberships = await tenantContext.CompanyUsers.ToListAsync();
            Assert.Single(companyMemberships);
            Assert.Equal(companyAId, companyMemberships[0].CompanyId);
            Assert.Equal(userId, companyMemberships[0].UserId);

            Assert.Null(await tenantContext.Projects
                .SingleOrDefaultAsync(x => x.Id == projectB.Id));

            var projectRepository =
                new GenericRepository<Project>(tenantContext);

            Assert.Null(await projectRepository.GetByIdAsync(projectB.Id));
            Assert.NotNull(await projectRepository.GetByIdAsync(projectA.Id));

            // A foreign-tenant entity detached from its original DbContext
            // cannot be mutated through the generic repository.
            Assert.Throws<InvalidOperationException>(
                () => projectRepository.Update(projectB));
            Assert.Throws<InvalidOperationException>(
                () => projectRepository.Delete(projectB));

            var dedicatedProjectRepository = new ProjectRepository(tenantContext);
            Assert.Throws<InvalidOperationException>(
                () => dedicatedProjectRepository.Update(projectB));
            Assert.Throws<InvalidOperationException>(
                () => dedicatedProjectRepository.Delete(projectB));

            var activityRepository = new ActivityRepository(tenantContext);
            Assert.Throws<InvalidOperationException>(
                () => activityRepository.Update(activityB));

            var relationshipRepository =
                new ActivityRelationshipRepository(tenantContext);

            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                () => relationshipRepository.AddRangeAsync(
                [
                    new ActivityRelationship
                    {
                        Id = Guid.NewGuid(),
                        PredecessorId = activityA.Id,
                        SuccessorId = activityB.Id,
                        Type = "FS"
                    }
                ]));

            Assert.Throws<InvalidOperationException>(
                () => relationshipRepository.DeleteRange(
                [
                    new ActivityRelationship
                    {
                        Id = Guid.NewGuid(),
                        PredecessorId = activityA.Id,
                        SuccessorId = activityA.Id
                    }
                ]));
        }

        await using (var platformContext =
            new PCSDbContext(
                options,
                new TestTenant(null, true, userId)))
        {
            Assert.Equal(2, await platformContext.Projects.CountAsync());
            Assert.Equal(2, await platformContext.Activities.CountAsync());
            Assert.Equal(3, await platformContext.CompanyUsers.CountAsync());
        }

        await using (var userMembershipContext =
            new PCSDbContext(options, new TestTenant(null, false, userId)))
        {
            var ownMemberships = await userMembershipContext.CompanyUsers.ToListAsync();
            Assert.Equal(2, ownMemberships.Count);
            Assert.All(ownMemberships, membership => Assert.Equal(userId, membership.UserId));
        }

        await using (var otherUserContext =
            new PCSDbContext(options, new TestTenant(null, false, userB.Id)))
        {
            var ownMemberships = await otherUserContext.CompanyUsers.ToListAsync();
            Assert.Single(ownMemberships);
            Assert.Equal(userB.Id, ownMemberships[0].UserId);
        }
    }

    private sealed record TestTenant(
        Guid? CompanyId,
        bool IsPlatformAdmin,
        Guid? UserId) : ICurrentTenant
    {
        public bool IsGlobalScope =>
            IsPlatformAdmin && !CompanyId.HasValue;
    }
}
