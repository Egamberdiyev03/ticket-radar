import { diffTrips, formatAlert, nextDelayMinutes, parseTripsUrl, tashkentDate } from "./lib.js";
import { sendMessage } from "./telegram.js";

// storage.local:   settings { token, chatId, minSeats }
//                  watches  { [url]: { date, notified, failures, pending, lastCheck, status } }
// storage.session: tabs     { [url]: tabId }  (tab ids do not survive a browser restart)

const FAILURES_BEFORE_NOTICE = 3;

// Events overlap, so every read-modify-write of the storage goes through one queue.
let queue = Promise.resolve();
function enqueue(task) {
  const run = queue.then(task);
  queue = run.catch((e) => console.error(e));
  return run;
}

const getWatches = async () => (await chrome.storage.local.get({ watches: {} })).watches;
const getTabs = async () => (await chrome.storage.session.get({ tabs: {} })).tabs;
const getSettings = async () =>
  (await chrome.storage.local.get({ settings: { token: "", chatId: "", minSeats: 1 } })).settings;

async function saveWatch(url, watch) {
  const watches = await getWatches();
  if (watch) watches[url] = watch;
  else delete watches[url];
  await chrome.storage.local.set({ watches });
  const count = Object.keys(watches).length;
  await chrome.action.setBadgeText({ text: count ? String(count) : "" });
}

async function saveTab(url, tabId) {
  const tabs = await getTabs();
  if (tabId === null) delete tabs[url];
  else tabs[url] = tabId;
  await chrome.storage.session.set({ tabs });
}

/** Best effort: a failed notice must not break the watch itself. */
async function notice(text) {
  try {
    await sendMessage(await getSettings(), text);
  } catch (e) {
    console.error(e);
  }
}

const schedule = (url, failures) =>
  chrome.alarms.create(url, { delayInMinutes: nextDelayMinutes(failures) });

async function stop(url) {
  await chrome.alarms.clear(url);
  await saveWatch(url, null);
  await saveTab(url, null);
}

async function start(tabId, rawUrl) {
  const target = parseTripsUrl(rawUrl);
  if (!target) throw new Error("Bu avtoticket.uz reyslar sahifasi emas.");
  if (target.date < tashkentDate(Date.now())) throw new Error("Bu sana o'tib ketgan.");
  await saveTab(target.url, tabId);
  await saveWatch(target.url, {
    date: target.date,
    notified: [],
    failures: 0,
    pending: false,
    lastCheck: null,
    status: "Birinchi tekshiruv ketmoqda…",
  });
  await check(target.url);
}

async function fail(url, watch, message) {
  watch.pending = false;
  watch.failures += 1;
  watch.status = `Xato: ${message}`;
  await saveWatch(url, watch);
  if (watch.failures === FAILURES_BEFORE_NOTICE) {
    await notice(
      `⚠️ Sahifani ketma-ket ${watch.failures} marta o'qib bo'lmadi: ${message}\n` +
        `Kuzatuv davom etadi, lekin kamroq tekshiradi.\n\n${url}`,
    );
  }
}

/** The tab being watched. After a browser restart, adopts the restored tab if there is one. */
async function findTab(url) {
  const tabId = (await getTabs())[url];
  if (tabId !== undefined) return chrome.tabs.get(tabId).catch(() => null);
  const open = await chrome.tabs.query({ url: "https://avtoticket.uz/trips/*" });
  const tab = open.find((t) => parseTripsUrl(t.url)?.url === url) ?? null;
  if (tab) await saveTab(url, tab.id);
  return tab;
}

/** Reloads the watched tab. The content script reports back with a "result" message. */
async function check(url) {
  const watch = (await getWatches())[url];
  if (!watch) return;
  if (watch.date < tashkentDate(Date.now())) {
    await stop(url);
    await notice(`Sana o'tdi, kuzatuv tugadi.\n\n${url}`);
    return;
  }
  // The previous load never reported, e.g. the browser showed a network error page.
  if (watch.pending) await fail(url, watch, "sahifa javob bermadi");

  await schedule(url, watch.failures);

  const tab = await findTab(url);
  const maintenance = tab?.url?.startsWith("https://avtoticket.uz/maintenance.html");
  // tab.url is hidden from the extension on other sites, which also means "not our page".
  if (tab && !maintenance && parseTripsUrl(tab.url ?? "")?.url !== url) {
    // The person is using this tab, perhaps to buy the ticket. Leave it alone.
    watch.status = "To'xtab turibdi: varaqda boshqa sahifa ochiq. Reyslar sahifasiga qaytsangiz davom etadi.";
    await saveWatch(url, watch);
    return;
  }
  watch.pending = true;
  await saveWatch(url, watch);
  if (tab) {
    await chrome.tabs.update(tab.id, { autoDiscardable: false });
    if (maintenance) await chrome.tabs.update(tab.id, { url });
    else await chrome.tabs.reload(tab.id);
  } else {
    const created = await chrome.tabs.create({ url, active: false });
    await saveTab(url, created.id);
    await chrome.tabs.update(created.id, { autoDiscardable: false });
  }
}

async function handleResult(message, tabId) {
  const url = parseTripsUrl(message.url)?.url;
  const watch = url && (await getWatches())[url];
  if (!watch || (await getTabs())[url] !== tabId) return;

  if (message.status === "challenge") {
    await stop(url);
    await notice(
      `🛑 Sayt tekshiruv so'radi, kuzatuv to'xtadi. Tekshiruvni o'zingiz bajaring va kuzatuvni qayta yoqing.\n\n${url}`,
    );
    return;
  }
  if (message.status !== "ok") {
    await fail(url, watch, message.message);
    await schedule(url, watch.failures);
    return;
  }

  const settings = await getSettings();
  const { fresh, openKeys } = diffTrips(message.trips, watch.notified, settings.minSeats);
  watch.pending = false;
  watch.failures = 0;
  watch.lastCheck = Date.now();
  watch.status = openKeys.length
    ? `${openKeys.length} ta reysda bo'sh joy bor.`
    : "Hozircha bo'sh joy yo'q.";
  if (fresh.length) {
    try {
      await sendMessage(settings, formatAlert(fresh, url));
      watch.notified = openKeys;
    } catch (e) {
      // Not marked as announced, so the next check sends it again.
      watch.status += ` Xabar yuborilmadi: ${e.message}`;
    }
  } else {
    watch.notified = openKeys;
  }
  await saveWatch(url, watch);
}

chrome.alarms.onAlarm.addListener((alarm) => enqueue(() => check(alarm.name)));

chrome.tabs.onRemoved.addListener((tabId, { isWindowClosing }) => {
  // Closing the tab stops its watch. Closing the browser does not: it resumes on the next start.
  if (isWindowClosing) return;
  enqueue(async () => {
    for (const [url, id] of Object.entries(await getTabs())) if (id === tabId) await stop(url);
  });
});

// Alarms may be lost on a browser restart or an extension update, so set them again.
async function resume() {
  const urls = Object.keys(await getWatches());
  await chrome.action.setBadgeText({ text: urls.length ? String(urls.length) : "" });
  for (const url of urls) await chrome.alarms.create(url, { delayInMinutes: 0.5 });
}
chrome.runtime.onStartup.addListener(() => enqueue(resume));
chrome.runtime.onInstalled.addListener(() => enqueue(resume));

chrome.runtime.onMessage.addListener((message, sender, sendResponse) => {
  if (message.type === "result") {
    if (sender.tab) enqueue(() => handleResult(message, sender.tab.id));
    return false;
  }
  // Only the extension's own pages may start or stop a watch.
  if (!sender.url?.startsWith(chrome.runtime.getURL(""))) return false;
  const task =
    message.type === "start" ? () => start(message.tabId, message.url)
    : message.type === "stop" ? () => stop(message.url)
    : null;
  if (!task) return false;
  enqueue(task).then(
    () => sendResponse({ ok: true }),
    (e) => sendResponse({ ok: false, error: e.message }),
  );
  return true;
});
