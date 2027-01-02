// Counts the videos that each page plays, and sends an address to Deck when one is chosen.
import { ask } from "./deck.js";
import { add, children, video, without } from "./find.js";

const title = "Download with Deck";
const nameOf = tabId => `tab${tabId}`;
const nothing = { list: [], hidden: [] };

// One change at a time, as several videos can arrive together.
let turn = Promise.resolve();
const inTurn = work => (turn = turn.then(work).catch(() => {}));

const read = async tabId => (await chrome.storage.session.get(nameOf(tabId)))[nameOf(tabId)] ?? nothing;

async function keep(tabId, found) {
  await chrome.storage.session.set({ [nameOf(tabId)]: found });
  await show(tabId, found.list.length);
}

/** With videos found, a click lists them. With none, a click sends the page. */
async function show(tabId, count) {
  await chrome.action.setPopup({ tabId, popup: count ? "popup.html" : "" });
  await chrome.action.setBadgeBackgroundColor({ tabId, color: "#1f6feb" });
  await chrome.action.setBadgeText({ tabId, text: count ? String(count) : "" });
  await chrome.action.setTitle({ tabId, title: count ? `${title}: ${count} found` : title });
}

chrome.webRequest.onResponseStarted.addListener(details => {
  const one = details.tabId >= 0 && video(details);
  if (!one) return;
  inTurn(async () => {
    const found = await read(details.tabId);
    const list = add(found.list, found.hidden, one);
    if (list !== found.list) await keep(details.tabId, { ...found, list });
    else return;
    if (one.kind === "hls") lookInside(details.tabId, details.frameId, one.link);
  });
}, { urls: ["http://*/*", "https://*/*"] }, ["responseHeaders"]);

const textAt = link => fetch(link).then(r => r.ok ? r.text() : "").catch(() => "");

/** Reads a stream's list as the page itself did, since many sites give it to nobody else. */
async function lookInside(tabId, frameId, link) {
  const asPage = await chrome.scripting.executeScript({ target: { tabId, frameIds: [frameId] }, func: textAt, args: [link] }).catch(() => []);
  const text = asPage[0]?.result || await textAt(link);
  const sizes = children(text, link);
  if (sizes.length)
    inTurn(async () => {
      const found = await read(tabId);
      if (found.list.some(v => v.link === link))
        await keep(tabId, { list: without(found.list, sizes), hidden: [...found.hidden, ...sizes] });
    });
}

// A new page starts a new list. So does a new address inside one page, as sites that never reload use.
chrome.webRequest.onBeforeRequest.addListener(d => { if (d.tabId >= 0) inTurn(() => keep(d.tabId, nothing)); }, { urls: ["http://*/*", "https://*/*"], types: ["main_frame"] });
chrome.tabs.onUpdated.addListener((tabId, change) => {
  // Edge forgets a tab's badge when its page has loaded.
  if (change.status === "complete") inTurn(async () => show(tabId, (await read(tabId)).list.length));
});
chrome.tabs.onRemoved.addListener(tabId => inTurn(() => chrome.storage.session.remove(nameOf(tabId))));

async function send(link, tabId, hidden) {
  const { ok, message } = await ask("/download", { link, private: hidden });
  if (tabId === undefined || tabId < 0) return;
  await chrome.action.setBadgeBackgroundColor({ tabId, color: ok ? "#1a7f37" : "#b3261e" });
  await chrome.action.setBadgeText({ tabId, text: ok ? "✓" : "!" });
  await chrome.action.setTitle({ tabId, title: `${title}: ${message}` });
  setTimeout(() => inTurn(async () => show(tabId, (await read(tabId)).list.length)), ok ? 3000 : 10000);
}

chrome.runtime.onInstalled.addListener(() => {
  chrome.contextMenus.removeAll(() => {
    for (const [end, words] of [["", title], ["-incognito", `${title}, incognito`]]) {
      chrome.contextMenus.create({ id: `link${end}`, title: words, contexts: ["link"] });
      chrome.contextMenus.create({ id: `page${end}`, title: words, contexts: ["page", "video"] });
    }
  });
  ask("/hello");
});

// What comes from an InPrivate window is always incognito.
chrome.action.onClicked.addListener(tab => send(tab.url, tab.id, tab.incognito));
chrome.contextMenus.onClicked.addListener((info, tab) => send(
  info.menuItemId.startsWith("link") ? info.linkUrl : info.pageUrl, tab?.id, info.menuItemId.endsWith("-incognito") || tab?.incognito === true));
