namespace CinePosto.Web.Calendar;

/// <summary>
/// A showing as an event of a calendar. <see cref="Start"/> and <see cref="End"/> carry the offset of Rome; without a
/// length of the film <see cref="End"/> is null. <see cref="AlarmMinutes"/> is how long before the start to warn
/// (0: at the start). <see cref="Uid"/> is the same for every reminder of the same showing, so that a calendar updates
/// the event instead of adding a second one.
/// </summary>
public sealed record CalendarEvent(
    string Uid,
    DateTimeOffset Start,
    DateTimeOffset? End,
    string Summary,
    string Location,
    string Description,
    string? Url,
    int AlarmMinutes,
    string AlarmText);
