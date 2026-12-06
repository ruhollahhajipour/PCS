namespace PCS.Application.Planning.DTOs;

public sealed class CalendarCpmRequestDto
{
    /// <summary>Project start instant supplied in ISO 8601; calculations normalize it to UTC.</summary>
    public DateTimeOffset ProjectStartUtc { get; set; }
}
