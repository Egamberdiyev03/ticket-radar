import assert from "node:assert/strict";
import { test } from "node:test";
import { diffTrips, formatAlert, nextDelayMinutes, parseTripsUrl, tashkentDate } from "../lib.js";

const trip = (seats, time = "09:00") => ({
  date: "2026-12-24", time, name: "Toshkent - Samarqand", model: "Yutong", price: "100000 so'm", seats,
});

test("accepts only avtoticket.uz trip pages", () => {
  const url = "https://avtoticket.uz/trips/1726/1710220866/2026-12-24";
  assert.deepEqual(parseTripsUrl(`${url}/?a=1#b`), { url, date: "2026-12-24" });
  for (const bad of ["", "https://avtoticket.uz/", "https://evil.uz/trips/1/2/2026-12-24",
    "https://avtoticket.uz/tickets/1/2/2026-12-24/5"]) assert.equal(parseTripsUrl(bad), null);
});

test("uses the Uzbekistan calendar day", () => {
  assert.equal(tashkentDate(Date.parse("2026-12-24T18:59:00Z")), "2026-12-24");
  assert.equal(tashkentDate(Date.parse("2026-12-24T19:00:00Z")), "2026-12-25");
});

test("checks every 3 to 5 minutes and backs off on failures", () => {
  assert.equal(nextDelayMinutes(0, 0), 3);
  assert.equal(nextDelayMinutes(0, 1), 5);
  assert.equal(nextDelayMinutes(3, 0), 12);
  assert.equal(nextDelayMinutes(50, 0), 60);
});

test("announces a trip once, and again after it sold out", () => {
  const first = diffTrips([trip(0), trip(2, "10:00")], [], 1);
  assert.deepEqual(first.fresh.map((t) => t.time), ["10:00"]);
  assert.equal(diffTrips([trip(5, "10:00")], first.openKeys, 1).fresh.length, 0);
  const soldOut = diffTrips([trip(0, "10:00")], first.openKeys, 1);
  assert.equal(soldOut.openKeys.length, 0);
  assert.equal(diffTrips([trip(1, "10:00")], soldOut.openKeys, 1).fresh.length, 1);
});

test("respects the minimum seat count and tells identical trips apart", () => {
  assert.equal(diffTrips([trip(1)], [], 2).fresh.length, 0);
  assert.equal(new Set(diffTrips([trip(3), trip(3)], [], 2).openKeys).size, 2);
});

test("alert lists the trips and the link", () => {
  assert.match(formatAlert([trip(3)], "https://x"), /09:00, Toshkent - Samarqand: 3 ta joy.*\n\nhttps:\/\/x$/s);
});
