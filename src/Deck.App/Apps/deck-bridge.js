// Runs before a panel app's own code and gives it window.deck. See docs/BUILD_AN_APP.md.
(() => {
  // Direct connections would go around the list of allowed hosts.
  for (const name of ["RTCPeerConnection", "webkitRTCPeerConnection", "WebTransport"]) delete window[name];
  delete Navigator.prototype.serviceWorker;
  if (window !== window.top) return;

  const view = window.chrome.webview;
  const waiting = new Map();
  const listeners = { action: [], setting: [], theme: [] };
  const early = [];
  let last = 0;

  const call = (method, ...args) => new Promise((resolve, reject) => {
    const id = ++last;
    waiting.set(id, { resolve, reject });
    view.postMessage(JSON.stringify({ id, method, args: args.map(a => (a === undefined ? null : a)) }));
  });

  const show = theme => {
    const root = document.documentElement;
    if (!root) return;
    root.dataset.theme = theme.mode;
    root.style.colorScheme = theme.mode;
    for (const [name, value] of Object.entries(theme)) {
      if (name !== "mode") root.style.setProperty("--deck-" + name.replace(/[A-Z]/g, c => "-" + c.toLowerCase()), value);
    }
  };

  const tell = (name, data) => {
    for (const listener of listeners[name]) {
      try {
        if (name === "setting") listener(data.key, data.value); else listener(data);
      } catch (error) {
        console.error(error);
      }
    }
  };

  view.addEventListener("message", ({ data }) => {
    if (data.event) {
      if (data.event === "theme") show(data.data);
      if (data.event === "action" && listeners.action.length === 0) early.push(data.data);
      else tell(data.event, data.data);
      return;
    }
    const call = waiting.get(data.id);
    waiting.delete(data.id);
    if (!call) return;
    if (data.error) call.reject(new Error(data.error)); else call.resolve(data.value);
  });

  const listen = name => listener => {
    listeners[name].push(listener);
    if (name === "action") for (const id of early.splice(0)) tell("action", id);
  };

  window.deck = Object.freeze({
    theme: () => call("theme"),
    onThemeChange: listen("theme"),
    settings: Object.freeze({ get: key => call("settings.get", key), all: () => call("settings.all"), onChange: listen("setting") }),
    secrets: Object.freeze({ get: key => call("secrets.get", key) }),
    storage: Object.freeze({
      get: key => call("storage.get", key),
      set: (key, value) => call("storage.set", key, value),
      remove: key => call("storage.remove", key),
      keys: () => call("storage.keys"),
    }),
    notify: (title, text = "") => call("notify", title, text),
    openLink: address => call("openLink", address),
    onAction: listen("action"),
  });

  call("theme").then(show);
  if (!document.documentElement) document.addEventListener("DOMContentLoaded", () => call("theme").then(show), { once: true });
})();
