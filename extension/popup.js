import { parseTripsUrl } from "./lib.js";
import { findChatId, sendMessage } from "./telegram.js";

const $ = (id) => document.getElementById(id);
const say = (text) => ($("message").textContent = text);
const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
const target = parseTripsUrl(tab?.url ?? "");

function readForm() {
  return {
    token: $("token").value.trim(),
    chatId: $("chatId").value.trim(),
    minSeats: Math.max(1, Number.parseInt($("minSeats").value, 10) || 1),
  };
}
const saveForm = () => chrome.storage.local.set({ settings: readForm() });

async function send(message) {
  const reply = await chrome.runtime.sendMessage(message);
  say(reply?.ok ? "" : (reply?.error ?? "Kengaytma javob bermadi."));
}

async function render() {
  const { settings, watches } = await chrome.storage.local.get({ settings: null, watches: {} });
  const ready = Boolean(settings?.token && settings?.chatId);
  $("start").disabled = !ready || !target || target.url in watches;
  $("hint").textContent = !ready
    ? "Avval Telegram sozlamalarini to'ldiring."
    : !target
      ? "avtoticket.uz saytida yo'nalish va sanani tanlab, reyslar ro'yxatini oching."
      : target.url in watches
        ? "Bu sahifa kuzatilmoqda. Varaqni yopmang."
        : "";
  $("watches").replaceChildren(
    ...Object.entries(watches).map(([url, watch]) => {
      const box = document.createElement("div");
      box.className = "watch";
      const title = document.createElement("strong");
      title.textContent = watch.date;
      const status = document.createElement("p");
      status.textContent = watch.status;
      const last = document.createElement("p");
      last.className = "muted";
      last.textContent = watch.lastCheck
        ? `Oxirgi tekshiruv: ${new Date(watch.lastCheck).toLocaleTimeString("uz")}`
        : "Hali tekshirilmagan";
      const stop = document.createElement("button");
      stop.type = "button";
      stop.textContent = "To'xtatish";
      stop.addEventListener("click", () => send({ type: "stop", url }));
      box.append(title, status, last, stop);
      return box;
    }),
  );
  return { settings, ready };
}

$("start").addEventListener("click", () => send({ type: "start", tabId: tab.id, url: tab.url }));

$("form").addEventListener("submit", async (event) => {
  event.preventDefault();
  await saveForm();
  say("Saqlandi.");
});

$("find").addEventListener("click", async () => {
  try {
    const chatId = await findChatId($("token").value.trim());
    if (!chatId) return say("Avval Telegramda botingizga /start yozing, keyin qayta bosing.");
    $("chatId").value = chatId;
    await saveForm();
    say("Chat ID topildi va saqlandi.");
  } catch (e) {
    say(e.message);
  }
});

$("test").addEventListener("click", async () => {
  try {
    await sendMessage(readForm(), "✅ Ticket Radar ulandi. Bo'sh joy chiqsa shu yerga yozaman.");
    await saveForm();
    say("Sinov xabari yuborildi.");
  } catch (e) {
    say(e.message);
  }
});

const { settings, ready } = await render();
$("token").value = settings?.token ?? "";
$("chatId").value = settings?.chatId ?? "";
$("minSeats").value = settings?.minSeats ?? 1;
$("settings").open = !ready;
chrome.storage.onChanged.addListener(render);
