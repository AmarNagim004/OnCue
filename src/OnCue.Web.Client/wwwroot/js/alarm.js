// Alarm sound in the browser: only for "Test alarm" and sound previews. Real alarms ring in the mobile app.
// Volume rules mirror RingVolume in Core: a 30 s ramp from 15 % when gradual, and ducking while the mission is used.
// Vibration (M27) where the browser has navigator.vibrate: the pattern's on/off list from Core, its loop repeated.

let ring = null;      // { audio, startedAt, gradual, duckedUntil, timer, buzz }
let preview = null;

const RampMs = 30000, RampStart = 0.15, Ducked = 0.25;

function level(r) {
    const elapsed = Date.now() - r.startedAt;
    let v = !r.gradual || elapsed >= RampMs ? 1 : RampStart + (1 - RampStart) * (elapsed / RampMs);
    if (Date.now() < r.duckedUntil) v = Math.min(v, Ducked);
    return v;
}

export async function start(url, gradual, vibration, repeatFrom) {
    stop();
    const audio = new Audio(url);
    audio.loop = true;
    ring = { audio, startedAt: Date.now(), gradual, duckedUntil: 0, timer: 0, buzz: null };
    audio.volume = level(ring);
    ring.timer = setInterval(() => { if (ring) ring.audio.volume = level(ring); }, 250);
    ring.buzz = vibrate(vibration, repeatFrom ?? 0);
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
    if (ring.buzz) clearTimeout(ring.buzz.id); // clears the interval too: timeouts and intervals share their ids
    try { navigator.vibrate?.(0); } catch { /* not allowed yet */ }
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

export function previewVibration(sequence) {
    if (ring) return;
    if (!sequence) {
        try { navigator.vibrate?.(0); } catch { /* not allowed yet */ }
        return;
    }
    vibrate(sequence, -1);
}

const sum = list => list.reduce((total, ms) => total + ms, 0);

/**
 * Plays an on/off list (ms), then the part from repeatFrom on, again and again (repeatFrom < 0: once).
 * Returns { id } of the timer that repeats it (the first timeout, then the interval), or null.
 */
function vibrate(sequence, repeatFrom) {
    if (!sequence?.length || !navigator.vibrate) return null;
    const list = sequence.slice(0, 128); // browsers cap the list
    try { navigator.vibrate(list); } catch { return null; }
    const loop = repeatFrom >= 0 ? list.slice(repeatFrom) : [];
    const loopMs = sum(loop);
    if (!loopMs) return null;
    const timer = { id: 0 };
    const again = () => { try { navigator.vibrate(loop); } catch { /* ignored */ } };
    timer.id = setTimeout(() => { again(); timer.id = setInterval(again, loopMs); }, sum(list));
    return timer;
}
