// Reads the trip list once per page load and reports it to the background worker.
// It only reads what the site shows; it never calls the site's API or clicks anything.
(() => {
  const TIMEOUT_MS = 60_000;
  const url = location.href;
  const urlDate = location.pathname.match(/\d{4}-\d{2}-\d{2}/)?.[0];
  const text = (el) => (el?.textContent ?? "").replace(/\s+/g, " ").trim();
  const visible = (el) => !!el && el.getClientRects().length > 0;

  function hasChallenge() {
    // A page that is not the avtoticket app at all, e.g. an interstitial check.
    if (!document.querySelector("#app")) return true;
    return [
      ...document.querySelectorAll(
        'iframe[src*="captcha"], iframe[src*="challenges.cloudflare.com"], .at-auth__captcha',
      ),
    ].some(visible);
  }

  function readTrips() {
    const rows = [...document.querySelectorAll(".at-trips .at-trip:not(.at-trip--head)")];
    if (rows.length === 0) return null;
    const trips = rows.map((row) => {
      const departure = row.querySelector(".at-trip__time--departure");
      const seats = text(row.querySelector(".at-trip__seats")).match(/(-?\d+)\s*$/);
      return {
        date: text(departure).match(/\d{4}-\d{2}-\d{2}/)?.[0],
        time: text(departure?.querySelector("b")),
        name: text(row.querySelector(".at-trip__name")),
        model: text(row.querySelector(".at-trip__model")),
        price: text(row.querySelector(".at-trip__price")),
        seats: seats ? Number(seats[1]) : null,
      };
    });
    // Fail loudly if the layout changed, rather than quietly reporting "no seats".
    if (trips.some((t) => !t.date || t.seats === null)) {
      return { status: "error", message: "Sahifa tuzilishi o'zgargan, joylar sonini o'qib bo'lmadi." };
    }
    return { status: "ok", trips: trips.filter((t) => t.date === urlDate) };
  }

  function read() {
    if (hasChallenge()) return { status: "challenge" };
    const trips = readTrips();
    if (trips) return trips;
    if (document.querySelector(".at-trips .at-empty")) return { status: "ok", trips: [] };
    const popup = document.querySelector(".swal2-popup.swal2-icon-error, .swal2-popup .swal2-title");
    if (popup) {
      return { status: "error", message: text(popup.querySelector(".swal2-title") ?? popup) };
    }
    return null;
  }

  let done = false;
  function report(result) {
    if (done) return;
    done = true;
    observer.disconnect();
    clearTimeout(timer);
    chrome.runtime.sendMessage({ type: "result", url, ...result }).catch(() => {});
  }
  function check() {
    const result = read();
    if (result) report(result);
  }

  const observer = new MutationObserver(check);
  const timer = setTimeout(
    () => report(read() ?? { status: "error", message: "Reyslar ro'yxati yuklanmadi." }),
    TIMEOUT_MS,
  );
  observer.observe(document.documentElement, { childList: true, subtree: true });
  check();
})();
