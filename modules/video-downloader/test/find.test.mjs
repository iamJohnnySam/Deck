// Run with: node --test modules/video-downloader/test/
import assert from "node:assert/strict";
import { test } from "node:test";
import { add, children, video, without } from "../edge/find.js";

const loaded = (url, mime, more = {}) => ({ url, statusCode: 200, type: "media", ...more,
  responseHeaders: [{ name: "Content-Type", value: mime }, ...(more.responseHeaders ?? [])] });

test("a video file the page plays is offered with its whole size", () => {
  const found = video(loaded("https://a.example/clips/My%20film.mp4?x=1", "video/mp4", { statusCode: 206, responseHeaders: [{ name: "content-range", value: "bytes 0-99/5000000" }] }));
  assert.deepEqual(found, { link: "https://a.example/clips/My%20film.mp4?x=1", kind: "file", size: 5000000, name: "My film.mp4" });
});

test("streams are found by kind or by name, however they are fetched", () => {
  assert.equal(video(loaded("https://a.example/play", "application/vnd.apple.mpegurl; charset=utf-8", { type: "xmlhttprequest" })).kind, "hls");
  assert.equal(video(loaded("https://a.example/master.m3u8?t=1", "text/plain", { type: "xmlhttprequest" })).kind, "hls");
  assert.equal(video(loaded("https://a.example/manifest.mpd", "application/octet-stream", { type: "xmlhttprequest" })).kind, "dash");
});

test("sound is told apart", () => assert.equal(video(loaded("https://a.example/talk.mp3", "audio/mpeg")).kind, "sound"));

test("what is no video by itself is left out", () => {
  for (const one of [
    loaded("https://a.example/seg1.ts", "video/mp2t", { type: "xmlhttprequest" }),
    loaded("https://a.example/seg1.m4s", "video/mp4"),
    loaded("https://a.example/part", "video/mp4", { type: "xmlhttprequest" }),
    loaded("https://a.example/blip.mp3", "audio/mpeg", { responseHeaders: [{ name: "Content-Length", value: "900" }] }),
    loaded("https://r1.googlevideo.com/videoplayback", "video/mp4"),
    loaded("https://a.example/gone.mp4", "video/mp4", { statusCode: 404 }),
    loaded("https://a.example/page", "text/html", { type: "main_frame" }),
    loaded("blob:https://a.example/1", "video/mp4"),
  ]) assert.equal(video(one), null, one.url);
});

test("the sizes of a stream are known from its list", () => {
  const list = `#EXTM3U\n#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="a",URI="sound/a.m3u8"\n#EXT-X-STREAM-INF:BANDWIDTH=1\nlow/v.m3u8\n#EXT-X-STREAM-INF:BANDWIDTH=2\r\nhttps://b.example/high.m3u8\n`;
  assert.deepEqual(children(list, "https://a.example/x/master.m3u8"),
    ["https://a.example/x/sound/a.m3u8", "https://a.example/x/low/v.m3u8", "https://b.example/high.m3u8"]);
  assert.deepEqual(children("#EXTM3U\n#EXTINF:4,\nseg1.ts\n", "https://a.example/v.m3u8"), []);
});

test("a stream is offered once, without its sizes", () => {
  const [master, low] = ["https://a.example/master.m3u8", "https://a.example/low.m3u8?a=1"].map(link => ({ link }));
  const list = add(add([], [], master), [], low);
  assert.equal(list.length, 2);
  assert.deepEqual(without(list, ["https://a.example/low.m3u8?a=2"]), [master]);
  assert.deepEqual(add([master], ["https://a.example/low.m3u8"], low), [master]);
  assert.deepEqual(add([master], [], { link: master.link + "?again" }), [master]);
});
