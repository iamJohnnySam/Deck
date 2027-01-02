import { ask } from "./deck.js";

const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
const name = `tab${tab.id}`;
const { list = [] } = (await chrome.storage.session.get(name))[name] ?? {};
const hidden = document.getElementById("private");
// What comes from an InPrivate window is always incognito.
if (tab.incognito) hidden.checked = hidden.disabled = true;
const kinds = { hls: "Stream", dash: "Stream", file: "Video file", sound: "Sound" };
const size = bytes => bytes ? `, ${(bytes / 1e6).toFixed(bytes < 1e7 ? 1 : 0)} MB` : "";

function offer(text, about, body) {
  const button = document.createElement("button");
  for (const [words, style] of [[text, ""], [about, "about"]]) {
    const line = document.createElement("span");
    line.textContent = words;
    line.className = style;
    button.append(line);
  }
  button.title = body.link;
  button.onclick = async () => {
    button.disabled = true;
    const { ok, message } = await ask("/download", { ...body, private: hidden.checked });
    document.getElementById("said").textContent = message;
    button.disabled = ok;
  };
  const item = document.createElement("li");
  item.append(button);
  document.getElementById("videos").append(item);
}

// The newest first, as it is most likely the one being watched.
for (const v of [...list].reverse())
  offer(v.name, kinds[v.kind] + size(v.size) + ` from ${new URL(v.link).hostname}`, { link: v.link, page: tab.url, title: tab.title, sound: v.kind === "sound" });
offer("Let Deck look at the page", "Best for YouTube and other big video sites", { link: tab.url });
