using PCS.Application.Planning.DTOs;

namespace PCS.Application.Planning.Interfaces;

public interface ICalendarAwareCpmService
{
    Task<CalendarCpmResultDto> PreviewAsync(
        Guid projectId,
        DateTimeOffset projectStartUtc,
        CancellationToken cancellationToken = default);
}
