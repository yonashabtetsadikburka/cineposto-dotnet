// The day and the time of Rome, where the cinemas are (NFR-01), whatever the time zone of the device. Dates are ISO
// strings (yyyy-MM-dd), as the server writes them in data-date.

export const TIME_ZONE = 'Europe/Rome';

const romeClock = new Intl.DateTimeFormat('en-GB', {
  timeZone: TIME_ZONE, year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
});

/** The calendar day in Rome and the minutes since its midnight. */
export function romeNow(now = new Date()) {
  const part = Object.fromEntries(romeClock.formatToParts(now).map(({ type, value }) => [type, value]));
  return { date: `${part.year}-${part.month}-${part.day}`, minutes: Number(part.hour) * 60 + Number(part.minute) };
}
