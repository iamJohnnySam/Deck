// Talks to Deck on this PC.
import { deck, key } from "./config.js";

export async function ask(path, body = {}) {
  let answer;
  try {
    answer = await fetch(deck + path, {
      method: "POST",
      headers: { "Content-Type": "application/json", "X-Deck-Key": key },
      body: JSON.stringify(body),
    });
  } catch {
    return { ok: false, message: "Deck is not running, or its Video downloader is turned off." };
  }
  const { message } = await answer.json().catch(() => ({}));
  return { ok: answer.ok, message: message || "Deck could not do that." };
}
