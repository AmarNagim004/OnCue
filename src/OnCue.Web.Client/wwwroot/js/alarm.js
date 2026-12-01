// Alarm sound in the browser: only for "Test alarm" and sound previews. Real alarms ring in the mobile app.
// Volume rules mirror RingVolume in Core: a 30 s ramp from 15 % when gradual, and ducking while the mission is used.

let ring = null;      // { audio, startedAt, gradual, duckedUntil, timer }
let preview = null;

const RampMs = 30000, RampStart = 0.15, Ducked = 0.25;

function level(r) {
    const elapsed = Date.now() - r.startedAt;
    let v = !r.gradual || elapsed >= RampMs ? 1 : RampStart + (1 - RampStart) * (elapsed / RampMs);
    if (Date.now() < r.duckedUntil) v = Math.min(v, Ducked);
    return v;
}

export async function start(url, gradual) {
    stop();
    const audio = new Audio(url);
    audio.loop = true;
    ring = { audio, startedAt: Date.now(), gradual, duckedUntil: 0, timer: 0 };
    audio.volume = level(ring);
    ring.timer = setInterval(() => { if (ring) ring.audio.volume = level(ring); }, 250);
    try {
        await audio.play();
        return true;
    } catch {
        return false; // autoplay blocked without a user gesture
    }
}

export function stop() {
    if (!ring) return;
    clearInterval(ring.timer);
    ring.audio.pause();
    ring = null;
}

export function duck(ms) {
    if (!ring) return;
    ring.duckedUntil = Date.now() + ms;
    ring.audio.volume = level(ring);
}

export async function previewSound(url) {
    if (preview) { preview.pause(); preview = null; }
    if (!url) return;
    preview = new Audio(url);
    try { await preview.play(); } catch { /* ignored */ }
}
