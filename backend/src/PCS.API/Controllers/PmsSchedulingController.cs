using Microsoft.AspNetCore.Mvc;

using PCS.API.Security;

using PCS.Application.Common.Security;
using PCS.Application.Planning.DTOs;
using PCS.Application.Planning.Interfaces;

namespace PCS.API.Controllers;

[ApiController]
[Route("api/pms/scheduling")]
public class PmsSchedulingController : ControllerBase
{
    private readonly ICpmScheduler _scheduler;
    private readonly ICalendarAwareCpmService _calendarAwareCpmService;

    public PmsSchedulingController(
        ICpmScheduler scheduler,
        ICalendarAwareCpmService calendarAwareCpmService)
    {
        _scheduler = scheduler;
        _calendarAwareCpmService = calendarAwareCpmService;
    }


    [HttpPost("{projectId:guid}/run")]
    [Permission(Permissions.ProjectEdit)]
    public async Task<IActionResult> Run(
        Guid projectId)
    {
        var result =
            await _scheduler
                .ScheduleProjectAsync(projectId);


        return Ok(result);
    }

    /// <summary>
    /// Calculates a calendar-aware CPM preview without persisting schedule dates.
    /// The legacy integer-offset scheduler remains unchanged until the new
    /// date/time result contract passes the full rollout and compatibility gates.
    /// </summary>
    [HttpPost("{projectId:guid}/calendar-aware/preview")]
    [Permission(Permissions.ProjectView)]
    public async Task<IActionResult> PreviewCalendarAware(
        Guid projectId,
        [FromBody] CalendarCpmRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await _calendarAwareCpmService.PreviewAsync(
            projectId,
            request.ProjectStartUtc,
            cancellationToken);

        return Ok(result);
    }
}