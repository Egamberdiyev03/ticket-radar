// Pure logic, kept free of chrome.* so it can run under `node --test`.

export const MIN_INTERVAL_MIN = 3;
export const MAX_INTERVAL_MIN = 5;
const MAX_BACKOFF_MIN = 60;

/** Returns { url, date } for an avtoticket.uz trip list page, otherwise null. */
export function parseTripsUrl(raw) {
  let u;
  try {
    u = new URL(raw);
  } catch {
    return null;
  }
  if (u.origin !== "https://avtoticket.uz") return null;
  const m = u.pathname.match(/^\/trips\/\d+\/\d+\/(\d{4}-\d{2}-\d{2})\/?$/);
  return m ? { url: u.origin + u.pathname.replace(/\/$/, ""), date: m[1] } : null;
}

/** Today's date in Uzbekistan (UTC+5, no daylight saving). */
export function tashkentDate(nowMs) {
  return new Date(nowMs + 5 * 3600_000).toISOString().slice(0, 10);
}

/** Minutes until the next check. Repeated failures back off, up to an hour. */
export function nextDelayMinutes(failures, random = Math.random()) {
  const base = MIN_INTERVAL_MIN + random * (MAX_INTERVAL_MIN - MIN_INTERVAL_MIN);
  return Math.min(base * 2 ** Math.max(0, failures - 1), MAX_BACKOFF_MIN);
}

function withKeys(trips) {
  const seen = new Map();
  return trips.map((t) => {
    const base = [t.date, t.time, t.name, t.model].join("|");
    const n = (seen.get(base) ?? 0) + 1;
    seen.set(base, n);
    return { ...t, key: `${base}|${n}` };
  });
}

/**
 * Compares the trips on the page with the ones already announced.
 * A trip is announced once, and again only after its seats ran out in between.
 */
export function diffTrips(trips, notifiedKeys, minSeats) {
  const open = withKeys(trips).filter((t) => t.seats >= minSeats);
  const already = new Set(notifiedKeys);
  return {
    fresh: open.filter((t) => !already.has(t.key)),
    openKeys: open.map((t) => t.key),
  };
}

export function formatAlert(trips, url) {
  const lines = trips
    .slice(0, 20)
    .map((t) => `• ${t.date} ${t.time}, ${t.name || t.model}: ${t.seats} ta joy, ${t.price}`);
  if (trips.length > 20) lines.push(`… va yana ${trips.length - 20} ta reys`);
  return `🎫 Bo'sh joy bor!\n\n${lines.join("\n")}\n\n${url}`;
}
