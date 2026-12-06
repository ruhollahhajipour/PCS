using Microsoft.AspNetCore.Mvc;
using PCS.API.Security;
using PCS.Application.Common.Security;
using PCS.Application.Planning.DTOs;
using PCS.Application.Planning.Interfaces;

namespace PCS.API.Controllers;

[ApiController]
[Route("api/pms/{projectId:guid}/calendars")]
public sealed class ProjectCalendarsController : ControllerBase
{
    private readonly IProjectCalendarService _calendarService;

    public ProjectCalendarsController(IProjectCalendarService calendarService)
    {
        _calendarService = calendarService;
    }

    [HttpGet]
    [Permission(Permissions.ProjectView)]
    public async Task<IActionResult> GetAll(
        Guid projectId,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _calendarService.GetAllAsync(projectId, cancellationToken));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { Message = ex.Message });
        }
    }

    [HttpPost]
    [Permission(Permissions.ProjectEdit)]
    public async Task<IActionResult> Create(
        Guid projectId,
        [FromBody] SaveProjectCalendarDto request,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await _calendarService.CreateAsync(
                projectId,
                request,
                cancellationToken);

            return CreatedAtAction(
                nameof(GetAll),
                new { projectId },
                result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { Message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { Message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { Message = ex.Message });
        }
    }

    [HttpPut("{calendarId:guid}")]
    [Permission(Permissions.ProjectEdit)]
    public async Task<IActionResult> Update(
        Guid projectId,
        Guid calendarId,
        [FromBody] SaveProjectCalendarDto request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _calendarService.UpdateAsync(
                projectId,
                calendarId,
                request,
                cancellationToken));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { Message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { Message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { Message = ex.Message });
        }
    }

    [HttpDelete("{calendarId:guid}")]
    [Permission(Permissions.ProjectEdit)]
    public async Task<IActionResult> Delete(
        Guid projectId,
        Guid calendarId,
        CancellationToken cancellationToken)
    {
        try
        {
            await _calendarService.DeleteAsync(projectId, calendarId, cancellationToken);
            return NoContent();
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { Message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { Message = ex.Message });
        }
    }

    [HttpPut("~/api/pms/{projectId:guid}/activities/{activityId:guid}/calendar")]
    [Permission(Permissions.ProjectEdit)]
    public async Task<IActionResult> SetActivityCalendar(
        Guid projectId,
        Guid activityId,
        [FromBody] SetActivityCalendarDto request,
        CancellationToken cancellationToken)
    {
        try
        {
            await _calendarService.SetActivityCalendarAsync(
                projectId,
                activityId,
                request.CalendarId,
                cancellationToken);

            return NoContent();
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { Message = ex.Message });
        }
    }
}
