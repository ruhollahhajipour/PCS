using System.Net;
using System.Net.Http.Json;
using PCS.Application.Identity.DTOs;
using PCS.Application.Plants.DTOs;
using PCS.Application.Projects.DTOs;
using PCS.Application.Planning.DTOs;
using PCS.Application.Common.Interfaces;
using PCS.Infrastructure.Services;
using PCS.Domain.Entities.Planning;
using PCS.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;

namespace PCS.Application.Tests.Api;

/// <summary>
/// Cross-company access attempts through the real HTTP pipeline. A passing
/// test means the request was refused or invisible, not merely hidden by the UI.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class TenantIsolationHttpTests
{
    private readonly PcsApiFactory _factory;

    public TenantIsolationHttpTests(PcsApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Anonymous_requests_are_rejected()
    {
        await _factory.SeedAsync();

        HttpClient anonymous = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/projects")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/plants")).StatusCode);
    }

    [Fact]
    public async Task A_company_cannot_read_change_or_delete_another_companys_project()
    {
        var (alice, _) = await ApiTestClient.LoginAsync(_factory, "alice");
        var (bob, _) = await ApiTestClient.LoginAsync(_factory, "bob");

        Guid projectId = await CreateProjectAsync(alice, _factory.CompanyA, "ISO-READ");

        // Alice sees it; Bob does not, in the list or by id.
        Assert.Contains(await ListProjectsAsync(alice), x => x.Id == projectId);
        Assert.DoesNotContain(await ListProjectsAsync(bob), x => x.Id == projectId);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/projects/{projectId}")).StatusCode);

        // Bob cannot update it, whichever company he claims in the body.
        foreach (Guid claimed in new[] { _factory.CompanyA, _factory.CompanyB })
        {
            HttpResponseMessage put = await bob.PutAsJsonAsync(
                $"/api/projects/{projectId}",
                NewProject(claimed, "ISO-READ", "Hijacked"));

            Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
        }

        // Nor delete it.
        Assert.Equal(HttpStatusCode.NotFound, (await bob.DeleteAsync($"/api/projects/{projectId}")).StatusCode);

        // The owner still sees it, unchanged.
        var stillThere = (await ListProjectsAsync(alice)).Single(x => x.Id == projectId);
        Assert.Equal("Project ISO-READ", stillThere.Name);
    }

    [Fact]
    public async Task A_company_cannot_create_a_project_inside_another_company()
    {
        var (alice, _) = await ApiTestClient.LoginAsync(_factory, "alice");
        var (bob, _) = await ApiTestClient.LoginAsync(_factory, "bob");

        HttpResponseMessage response = await bob.PostAsJsonAsync(
            "/api/projects",
            NewProject(_factory.CompanyA, "ISO-INJECT", "Injected by Bob"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        Assert.DoesNotContain(await ListProjectsAsync(alice), x => x.Code == "ISO-INJECT");
        Assert.DoesNotContain(await ListProjectsAsync(bob), x => x.Code == "ISO-INJECT");
    }

    [Fact]
    public async Task A_forged_company_header_does_not_switch_tenant()
    {
        var (bob, _) = await ApiTestClient.LoginAsync(_factory, "bob");

        var forged = new HttpRequestMessage(HttpMethod.Get, "/api/projects");
        forged.Headers.Add("X-PCS-CompanyId", _factory.CompanyA.ToString());

        Assert.Equal(HttpStatusCode.Forbidden, (await bob.SendAsync(forged)).StatusCode);

        var honest = new HttpRequestMessage(HttpMethod.Get, "/api/projects");
        honest.Headers.Add("X-PCS-CompanyId", _factory.CompanyB.ToString());

        Assert.Equal(HttpStatusCode.OK, (await bob.SendAsync(honest)).StatusCode);

        var malformed = new HttpRequestMessage(HttpMethod.Get, "/api/projects");
        malformed.Headers.Add("X-PCS-CompanyId", "not-a-guid");

        Assert.Equal(HttpStatusCode.BadRequest, (await bob.SendAsync(malformed)).StatusCode);
    }

    [Fact]
    public async Task A_viewer_can_read_but_not_write()
    {
        var (alice, _) = await ApiTestClient.LoginAsync(_factory, "alice");
        var (carol, _) = await ApiTestClient.LoginAsync(_factory, "carol");

        Guid projectId = await CreateProjectAsync(alice, _factory.CompanyA, "ISO-VIEW");

        Assert.Contains(await ListProjectsAsync(carol), x => x.Id == projectId);

        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await carol.PostAsJsonAsync(
                "/api/projects",
                NewProject(_factory.CompanyA, "ISO-VIEWER-WRITE", "Nope"))).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await carol.DeleteAsync($"/api/projects/{projectId}")).StatusCode);
    }

    [Fact]
    public async Task Plants_are_isolated_between_companies()
    {
        var (alice, _) = await ApiTestClient.LoginAsync(_factory, "alice");
        var (bob, _) = await ApiTestClient.LoginAsync(_factory, "bob");

        HttpResponseMessage created = await alice.PostAsJsonAsync(
            "/api/plants",
            new CreatePlantDto { Code = "PL-ISO", Name = "Alice plant", CompanyId = _factory.CompanyA });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Guid plantId = await created.Content.ReadFromJsonAsync<Guid>();

        Assert.Equal(HttpStatusCode.OK, (await alice.GetAsync($"/api/plants/{plantId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/plants/{plantId}")).StatusCode);

        // Whatever Bob's list calls answer, the plant id must not be in them.
        foreach (string url in new[] { "/api/plants", $"/api/plants/company/{_factory.CompanyA}" })
        {
            HttpResponseMessage response = await bob.GetAsync(url);
            string body = await response.Content.ReadAsStringAsync();

            Assert.DoesNotContain(plantId.ToString(), body);
        }

        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await bob.PostAsJsonAsync(
                "/api/plants",
                new CreatePlantDto { Code = "PL-INJECT", Name = "Injected", CompanyId = _factory.CompanyA })).StatusCode);
    }

    [Fact]
    public async Task Project_calendars_are_persisted_tenant_scoped_and_safe_to_assign()
    {
        var (alice, _) = await ApiTestClient.LoginAsync(_factory, "alice");
        var (bob, _) = await ApiTestClient.LoginAsync(_factory, "bob");

        Guid projectId = await CreateProjectAsync(alice, _factory.CompanyA, "CAL-API");
        Guid wbsId = Guid.NewGuid();
        Guid activityId = Guid.NewGuid();

        using (IServiceScope scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PCSDbContext>();
            db.WbsNodes.Add(new WbsNode
            {
                Id = wbsId,
                ProjectId = projectId,
                Code = "CAL-WBS",
                Name = "Calendar test package",
                Level = 1,
                SortOrder = 1,
                Path = "CAL-WBS",
                IsActive = true
            });
            db.Activities.Add(new Activity
            {
                Id = activityId,
                ProjectId = projectId,
                WbsNodeId = wbsId,
                Code = "CAL-ACT",
                Name = "Calendar test activity",
                Duration = 5,
                RemainingDuration = 5,
                Status = "NotStarted"
            });
            await db.SaveChangesAsync();
        }

        var days = Enumerable.Range(0, 7)
            .Select(day => new ProjectCalendarDayDto
            {
                DayOfWeek = day,
                IsWorkingDay = day is >= 1 and <= 5,
                Intervals = day is >= 1 and <= 5
                    ?
                    [
                        new CalendarWorkingIntervalDto
                        {
                            StartHour = 8,
                            EndHour = 12
                        },
                        new CalendarWorkingIntervalDto
                        {
                            StartHour = 13,
                            EndHour = 17
                        }
                    ]
                    : []
            })
            .ToList();

        days.Add(new ProjectCalendarDayDto
        {
            ExceptionDate = new DateOnly(2026, 12, 25),
            IsWorkingDay = false,
            Name = "Christmas",
            Intervals = []
        });

        var request = new SaveProjectCalendarDto
        {
            Name = "Standard EPC",
            Description = "Five-day split-shift calendar",
            TimeZoneId = "Europe/Berlin",
            IsDefault = true,
            Days = days
        };

        HttpResponseMessage create = await alice.PostAsJsonAsync(
            $"/api/pms/{projectId}/calendars",
            request);

        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var calendar = await create.Content.ReadFromJsonAsync<ProjectCalendarDto>();
        Assert.NotNull(calendar);
        Assert.True(calendar.IsDefault);
        Assert.Equal(5, calendar.WorkingDaysPerWeek);
        Assert.Equal(8m, calendar.WorkingHoursPerDay);
        Assert.Equal(8, calendar.Days.Single(x => x.DayOfWeek == 1).Intervals[0].StartHour);
        Assert.Contains(calendar.Days, x => x.ExceptionDate == new DateOnly(2026, 12, 25));

        HttpResponseMessage bobRead = await bob.GetAsync($"/api/pms/{projectId}/calendars");
        Assert.Equal(HttpStatusCode.NotFound, bobRead.StatusCode);

        var updateRequest = new SaveProjectCalendarDto
        {
            Name = "Standard EPC Revised",
            Description = request.Description,
            TimeZoneId = request.TimeZoneId,
            IsDefault = true,
            Days = days
        };
        string connectionString = Environment.GetEnvironmentVariable(
            "ConnectionStrings__DefaultConnection")!;
        var directOptions = new DbContextOptionsBuilder<PCSDbContext>()
            .UseSqlite(connectionString)
            .Options;
        Guid aliceUserId;
        await using (var lookupDb = new PCSDbContext(
            directOptions,
            new CalendarTestTenant(_factory.CompanyA)))
        {
            aliceUserId = await lookupDb.Users
                .IgnoreQueryFilters()
                .Where(x => x.UserName == "alice")
                .Select(x => x.Id)
                .SingleAsync();
        }

        await using (var directDb = new PCSDbContext(
            directOptions,
            new CalendarTestTenant(_factory.CompanyA, aliceUserId),
            new CalendarTestAuditContext()))
        {
            var directService = new ProjectCalendarService(directDb);
            try
            {
                await directService.UpdateAsync(projectId, calendar.Id, updateRequest);
            }
            catch (DbUpdateConcurrencyException exception)
            {
                string entries = string.Join(
                    ", ",
                    exception.Entries.Select(entry =>
                        $"{entry.Metadata.ClrType.Name}:{entry.State}"));
                Assert.Fail(
                    $"Direct calendar update concurrency failure. Entries: {entries}. Exception: {exception}");
            }
            catch (Exception exception)
            {
                Assert.Fail($"Direct calendar update with HTTP audit context failed: {exception}");
            }
        }

        HttpResponseMessage update = await alice.PutAsJsonAsync(
            $"/api/pms/{projectId}/calendars/{calendar.Id}",
            updateRequest);
        string updateBody = await update.Content.ReadAsStringAsync();
        Assert.True(
            update.StatusCode == HttpStatusCode.OK,
            $"Calendar update failed with {(int)update.StatusCode}: {updateBody}");

        var secondRequest = new SaveProjectCalendarDto
        {
            Name = "Shutdown 24x7",
            TimeZoneId = "Europe/Berlin",
            IsDefault = false,
            Days = Enumerable.Range(0, 7)
                .Select(day => new ProjectCalendarDayDto
                {
                    DayOfWeek = day,
                    IsWorkingDay = true,
                    Intervals =
                    [
                        new CalendarWorkingIntervalDto
                        {
                            StartHour = 0,
                            EndHour = 0,
                            EndDayOffset = 1
                        }
                    ]
                })
                .ToList()
        };

        HttpResponseMessage createSecond = await alice.PostAsJsonAsync(
            $"/api/pms/{projectId}/calendars",
            secondRequest);
        Assert.Equal(HttpStatusCode.Created, createSecond.StatusCode);
        var secondCalendar = await createSecond.Content.ReadFromJsonAsync<ProjectCalendarDto>();
        Assert.NotNull(secondCalendar);
        Assert.False(secondCalendar.IsDefault);

        HttpResponseMessage assign = await alice.PutAsJsonAsync(
            $"/api/pms/{projectId}/activities/{activityId}/calendar",
            new SetActivityCalendarDto { CalendarId = secondCalendar.Id });
        Assert.Equal(HttpStatusCode.NoContent, assign.StatusCode);

        HttpResponseMessage assignedDelete = await alice.DeleteAsync(
            $"/api/pms/{projectId}/calendars/{secondCalendar.Id}");
        Assert.Equal(HttpStatusCode.Conflict, assignedDelete.StatusCode);

        HttpResponseMessage inheritDefault = await alice.PutAsJsonAsync(
            $"/api/pms/{projectId}/activities/{activityId}/calendar",
            new SetActivityCalendarDto { CalendarId = null });
        Assert.Equal(HttpStatusCode.NoContent, inheritDefault.StatusCode);

        HttpResponseMessage deleteSecond = await alice.DeleteAsync(
            $"/api/pms/{projectId}/calendars/{secondCalendar.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteSecond.StatusCode);

        HttpResponseMessage deleteDefault = await alice.DeleteAsync(
            $"/api/pms/{projectId}/calendars/{calendar.Id}");
        Assert.Equal(HttpStatusCode.Conflict, deleteDefault.StatusCode);
    }

    private sealed class CalendarTestTenant(
        Guid companyId,
        Guid? userId = null) : ICurrentTenant
    {
        public Guid? UserId => userId;
        public Guid? CompanyId => companyId;
        public bool IsPlatformAdmin => false;
        public bool IsGlobalScope => false;
    }

    private sealed class CalendarTestAuditContext : IAuditContext
    {
        public string? Username => "alice";
        public string? IpAddress => "127.0.0.1";
        public string? UserAgent => "PCS integration test";
        public string? CorrelationId => Guid.NewGuid().ToString("N");
    }

    [Fact]
    public async Task Invalid_input_is_a_client_error_not_a_server_error()
    {
        var (alice, _) = await ApiTestClient.LoginAsync(_factory, "alice");

        HttpResponseMessage response = await alice.PostAsJsonAsync(
            "/api/projects",
            NewProject(_factory.CompanyA, "", "No code"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static CreateProjectDto NewProject(Guid companyId, string code, string name) =>
        new()
        {
            Code = code,
            Name = name,
            CompanyId = companyId,
            StartDate = new DateOnly(2026, 1, 1),
            Currency = "USD",
            Status = "Active",
            IsActive = true
        };

    private static async Task<Guid> CreateProjectAsync(HttpClient client, Guid companyId, string code)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/projects",
            NewProject(companyId, code, $"Project {code}"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        return await response.Content.ReadFromJsonAsync<Guid>();
    }

    private static async Task<List<ProjectDto>> ListProjectsAsync(HttpClient client)
    {
        HttpResponseMessage response = await client.GetAsync("/api/projects");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await response.Content.ReadFromJsonAsync<List<ProjectDto>>())!;
    }
}
