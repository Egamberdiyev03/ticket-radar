async function call(token, method, body) {
  const res = await fetch(`https://api.telegram.org/bot${token}/${method}`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body),
  });
  const data = await res.json().catch(() => ({}));
  if (!data.ok) throw new Error(`Telegram: ${data.description ?? `HTTP ${res.status}`}`);
  return data.result;
}

export function sendMessage({ token, chatId }, text) {
  return call(token, "sendMessage", {
    chat_id: chatId,
    text,
    link_preview_options: { is_disabled: true },
  });
}

/** Chat id of the latest private message sent to the bot, or null. */
export async function findChatId(token) {
  const updates = await call(token, "getUpdates", { allowed_updates: ["message"] });
  const chat = updates.map((u) => u.message?.chat).filter((c) => c?.type === "private").at(-1);
  return chat ? String(chat.id) : null;
}
