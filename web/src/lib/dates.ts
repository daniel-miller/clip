function pad(n: number): string {
  return String(n).padStart(2, "0");
}

/**
 * Today as yyyy-mm-dd, in the reader's own timezone.
 *
 * For seeding a date input, which only accepts that spelling. Local rather than UTC on purpose: an
 * operator in Edmonton preparing a dispatch at six in the evening means today, and toISOString
 * would hand them tomorrow.
 */
export function today(): string {
  const d = new Date();

  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
}

/**
 * Zones that stopped changing their clocks and took a name of their own.
 *
 * British Columbia kept daylight time from 2026-03-08 and calls it Pacific time, PCT. Alberta did
 * the same from 2026-11-01 and calls it Alberta Time, ABT. A browser still names those hours "PDT"
 * and "MDT", which says daylight saving in December to someone who no longer has it. `since` is
 * the moment the clocks last changed, or would have; a time before it keeps the seasonal name it
 * had. `offsetMinutes` is what getTimezoneOffset gives for the permanent time.
 */
const PERMANENT_ZONES = [
  {
    ids: ["America/Edmonton", "Canada/Mountain"],
    since: Date.UTC(2026, 10, 1, 8),
    offsetMinutes: 360,
    label: "ABT",
  },
  {
    ids: ["America/Vancouver", "Canada/Pacific"],
    since: Date.UTC(2026, 2, 8, 10),
    offsetMinutes: 420,
    label: "PCT",
  },
];

/**
 * The short name of the zone a time is shown in: the permanent zone's own abbreviation where there
 * is one, and the browser's name otherwise.
 *
 * The offset is checked as well as the zone, because a machine whose time zone data predates the
 * change still shows such a time an hour early, and a new name on the old hour would hide that.
 */
export function zoneLabel(
  at: Date,
  zone: string | undefined,
  offsetMinutes: number,
  browserName: string | undefined,
): string | undefined {
  const permanent = PERMANENT_ZONES.find((z) => zone !== undefined && z.ids.includes(zone));
  if (permanent && at.getTime() >= permanent.since && offsetMinutes === permanent.offsetMinutes)
    return permanent.label;

  return browserName;
}

function zoneOf(d: Date): string | undefined {
  const format = new Intl.DateTimeFormat("en-US", { timeZoneName: "short" });
  const browserName = format.formatToParts(d).find((p) => p.type === "timeZoneName")?.value;

  return zoneLabel(d, format.resolvedOptions().timeZone, d.getTimezoneOffset(), browserName);
}

/**
 * ISO 8601 in local time with an explicit timezone name:
 * "2026-12-14 14:32 ABT". Explicit padding rather than a locale trick -
 * toLocaleDateString varies per browser and M/D/Y is ambiguous.
 */
export function formatAbsolute(s: string): string {
  const d = new Date(s);
  const stamp = `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())} ${pad(d.getHours())}:${pad(d.getMinutes())}`;
  const tz = zoneOf(d);
  return tz ? `${stamp} ${tz}` : stamp;
}

/**
 * The date alone, ISO 8601: "2026-07-16". For values where the time of day carries no meaning -
 * an issue date, an expiry - so a column of them stays scannable instead of repeating a
 * midnight timestamp on every row.
 */
export function formatDate(s: string): string {
  const d = new Date(s);
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
}

/**
 * The time alone with its zone: "10:35 ABT". For a value whose date is shown separately, so the
 * date can lead and the audit detail survives underneath it rather than being dropped.
 */
export function formatTime(s: string): string {
  const d = new Date(s);
  const stamp = `${pad(d.getHours())}:${pad(d.getMinutes())}`;
  const tz = zoneOf(d);
  return tz ? `${stamp} ${tz}` : stamp;
}

/**
 * A length of time in its two largest units: "40 seconds", "12 min", "2 h 14 min", "3 d 4 h".
 * For how long something has been so, where "2 hours ago" would round the minutes away.
 */
export function formatDuration(ms: number): string {
  const seconds = Math.max(0, Math.floor(ms / 1000));
  if (seconds < 60) return `${seconds} ${seconds === 1 ? "second" : "seconds"}`;

  const minutes = Math.floor(seconds / 60);
  if (minutes < 60) return `${minutes} min`;

  const hours = Math.floor(minutes / 60);
  if (hours < 24) return minutes % 60 === 0 ? `${hours} h` : `${hours} h ${minutes % 60} min`;

  const days = Math.floor(hours / 24);
  return hours % 24 === 0 ? `${days} d` : `${days} d ${hours % 24} h`;
}

export function formatRelative(s: string): string {
  const now = Date.now();
  const then = new Date(s).getTime();
  const diffSec = Math.round((now - then) / 1000);
  const abs = Math.abs(diffSec);
  const rtf = new Intl.RelativeTimeFormat("en", { numeric: "auto" });

  const units: Array<[Intl.RelativeTimeFormatUnit, number]> = [
    ["year", 60 * 60 * 24 * 365],
    ["month", 60 * 60 * 24 * 30],
    ["week", 60 * 60 * 24 * 7],
    ["day", 60 * 60 * 24],
    ["hour", 60 * 60],
    ["minute", 60],
    ["second", 1],
  ];

  for (const [unit, seconds] of units) {
    if (abs >= seconds || unit === "second") {
      const value = Math.round(diffSec / seconds);
      return rtf.format(-value, unit);
    }
  }
  return "";
}
