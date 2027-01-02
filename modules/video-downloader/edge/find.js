// Decides what a page loaded is a video to offer. Nothing here touches the browser, so it can be tested by itself.

const streams = /^(application|audio|video)\/(vnd\.apple\.mpegurl|x-mpegurl|mpegurl|dash\+xml|vnd\.apple\.mpegurl\.audio)$/;
const pieces = /\.(ts|m4s|cmfv|cmfa|m4f|aac|vtt|key|init)$/i;
// These sites play in pieces that are no use alone. Their pages are sent to Deck instead.
const inPieces = /(^|\.)(googlevideo\.com|youtube\.com)$/;
const smallest = 200 * 1024;

const header = (headers, name) => headers?.find(h => h.name.toLowerCase() === name)?.value ?? "";

/** What was loaded, as { link, kind, size, name }, or null when it is no video to offer. */
export function video({ url, statusCode, type, responseHeaders }) {
  if (statusCode !== 200 && statusCode !== 206) return null;
  let address;
  try { address = new URL(url); } catch { return null; }
  if (!/^https?:$/.test(address.protocol) || inPieces.test(address.hostname)) return null;

  const mime = header(responseHeaders, "content-type").split(";")[0].trim().toLowerCase();
  const path = address.pathname;
  const name = decode(path.split("/").filter(Boolean).pop() ?? address.hostname);
  if (streams.test(mime) || /\.(m3u8|mpd)$/i.test(path))
    return { link: url, kind: /\.mpd$/i.test(path) || mime === "application/dash+xml" ? "dash" : "hls", size: 0, name };
  if (pieces.test(path) || mime === "video/mp2t" || mime === "video/iso.segment") return null;
  const isFile = /^(video|audio)\//.test(mime) || (type === "media" && mime === "application/octet-stream");
  if (!isFile) return null;

  // A player asks for a part of a file, and the whole size follows the slash.
  const whole = header(responseHeaders, "content-range").match(/\/(\d+)$/)?.[1] ?? header(responseHeaders, "content-length");
  const size = Number(whole) || 0;
  if (size > 0 && size < smallest) return null;
  // Scripts fetch streams piece by piece; only the page's own player asks for a file as media.
  if (type !== "media") return null;
  return { link: url, kind: mime.startsWith("audio/") ? "sound" : "file", size, name };
}

/** The streams that a list of streams points to, so that each size is not offered as another video. */
export function children(text, link) {
  if (!text.includes("#EXT-X-STREAM-INF")) return [];
  const found = [...text.matchAll(/^#EXT-X-(?:MEDIA|I-FRAME-STREAM-INF):.*URI="([^"]+)"/gm)].map(m => m[1]);
  const lines = text.split(/\r?\n/);
  lines.forEach((line, i) => {
    if (line.startsWith("#EXT-X-STREAM-INF"))
      found.push(lines.slice(i + 1).find(l => l.trim() && !l.startsWith("#"))?.trim());
  });
  return found.filter(Boolean).map(f => new URL(f, link).href);
}

/** The list with one more in it, without repeats and without the sizes of a stream that is already there. */
export function add(list, hidden, one, most = 20) {
  const same = l => l.split(/[?#]/)[0];
  if (hidden.some(h => same(h) === same(one.link)) || list.some(v => same(v.link) === same(one.link))) return list;
  return [...list, one].slice(-most);
}

export const without = (list, hidden) => list.filter(v => !hidden.some(h => h.split(/[?#]/)[0] === v.link.split(/[?#]/)[0]));

function decode(text) {
  try { return decodeURIComponent(text); } catch { return text; }
}
