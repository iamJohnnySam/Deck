const $ = id => document.getElementById(id);

// Times are kept as "ends at", so the count stays right while the panel is closed.
let state = { endsAt: null, left: null };
let minutes = 25;
let sound = true;

const total = () => minutes * 60000;
const remaining = () => (state.endsAt ? Math.max(0, state.endsAt - Date.now()) : state.left ?? total());
const save = () => deck.storage.set("state", state);

function show() {
  const ms = remaining();
  const seconds = Math.ceil(ms / 1000);
  $("left").textContent = `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, "0")}`;
  $("done").style.width = `${100 * Math.min(1, Math.max(0, 1 - ms / total()))}%`;
  $("toggle").textContent = state.endsAt ? "Pause" : "Start";
}

function start() {
  if (state.endsAt) return;
  state = { endsAt: Date.now() + (remaining() || total()), left: null };
  save();
  show();
}

function pause() {
  state = { endsAt: null, left: remaining() };
  save();
  show();
}

function reset() {
  state = { endsAt: null, left: null };
  save();
  show();
}

function beep() {
  const audio = new AudioContext();
  const tone = audio.createOscillator();
  const volume = audio.createGain();
  volume.gain.value = 0.15;
  tone.connect(volume).connect(audio.destination);
  tone.start();
  tone.stop(audio.currentTime + 0.5);
  tone.onended = () => audio.close();
}

function tick() {
  if (state.endsAt && remaining() === 0) {
    reset();
    deck.notify("Time is up", `${minutes} minutes have passed.`).catch(console.error);
    if (sound) beep();
  }
  show();
}

async function begin() {
  minutes = await deck.settings.get("minutes");
  sound = await deck.settings.get("sound");
  state = (await deck.storage.get("state")) ?? state;
  $("toggle").onclick = () => (state.endsAt ? pause() : start());
  $("reset").onclick = reset;
  deck.onAction(id => (id === "start" ? start() : reset()));
  deck.settings.onChange((key, value) => {
    if (key === "minutes") minutes = value;
    if (key === "sound") sound = value;
    show();
  });
  setInterval(tick, 500);
  tick();
}

begin();
