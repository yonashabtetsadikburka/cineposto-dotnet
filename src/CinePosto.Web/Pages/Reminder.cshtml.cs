using System.Text;
using CinePosto.Web.Calendar;
using CinePosto.Web.Catalog;
using CinePosto.Web.Texts;
using Microsoft.AspNetCore.Mvc;

namespace CinePosto.Web.Pages;

/// <summary>
/// "Promemoria nel calendario" of a film page: <c>/promemoria/ics</c> answers with an iCalendar file of the showing
/// chosen, <c>/promemoria/google</c> sends to Google Calendar with the event filled in. The film, the cinema, the day and
/// the time are checked against the Api: anything that is not a real showing is a 404. Nothing is stored.
/// </summary>
public sealed class ReminderModel(CatalogClient catalog, Translations translations, WebSettings settings, TimeProvider clock)
    : SitePageModel(catalog, translations, settings)
{
    private readonly WebSettings _settings = settings;

    public override string PageName => "reminder";

    public async Task<IActionResult> OnGetAsync(string formato, string? film, string? spettacolo, string? avviso, CancellationToken cancellationToken)
    {
        if (formato is not ("ics" or "google") || string.IsNullOrEmpty(film) || Reminder.AlarmOf(avviso) is not int alarm)
        {
            return NotFound();
        }

        await PrepareAsync(cancellationToken);
        if (CatalogUnavailable)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        try
        {
            FilmInfo? info = await Catalog.GetFilmAsync(film, cancellationToken);
            if (info is null)
            {
                return NotFound();
            }

            ReminderShowing? showing = Reminder.Find(spettacolo, await Catalog.GetFilmShowingsAsync(info.Id, cancellationToken), Cinemas);
            if (showing is null)
            {
                return NotFound();
            }

            FilmInfo shown = info with { Title = DisplayTitle.Of(info.Title, Culture) };
            // The link to the page of the film needs the public address: the Host header is written by whoever asks.
            string? filmPage = _settings.PublicBaseUrl is Uri site ? $"{site.ToString().TrimEnd('/')}/film/{Uri.EscapeDataString(info.Slug)}" : null;
            CalendarEvent calendarEvent = Reminder.Event(shown, showing, alarm, T, filmPage);
            Response.Headers["X-Robots-Tag"] = "noindex";
            if (formato == "google")
            {
                return Redirect(GoogleCalendar.TemplateUrl(calendarEvent));
            }

            byte[] file = Encoding.UTF8.GetBytes(IcsCalendar.Write(calendarEvent, clock.GetUtcNow()));
            return File(file, IcsCalendar.ContentType, Reminder.FileName(info, showing));
        }
        catch (CatalogUnavailableException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }
}
