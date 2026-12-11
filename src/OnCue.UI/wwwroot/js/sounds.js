// Imported alarm sounds (M27, DECISIONS §36), the same on every head (Android and iOS web views, browsers).
// A picked file never goes through .NET whole: an MP3 is kept as it is, anything else (the sound of an MP4 or MOV
// video, an M4A, a WAV) is decoded with Web Audio and encoded to MP3 here with lamejs (vendor/lame.min.js, loaded
// only then). .NET then reads the result once through a stream reference (takePrepared).

let prepared = null;   // Blob: the MP3 waiting for .NET
let cancelled = false;
let lamePromise = null;

const BLOCK = 1152 * 20;      // samples per encodeBuffer call (a multiple of the MP3 frame)
const SLICE_MS = 40;          // encode this long, then let the page breathe
const TARGET_PEAK = 0.89;     // -1 dBFS: quiet phone videos get louder, loud ones stay as they are

/**
 * Reads the file picked in <input type=file>. Returns { ok, error?, name, duration, origin } where error is a
 * SoundImportError name (or "Cancelled", or "" when nothing was picked) and origin "Video" (the sound of a video,
 * converted here) or "File" (an MP3 kept as it was, or another audio file converted here). The limits are SoundLimits
 * in Core.
 */
export async function prepare(input, dotnet, maxInputBytes, maxBytes, maxSeconds, maxConvertSeconds) {
  const limits = { maxInputBytes, maxBytes, maxSeconds, maxConvertSeconds };
  prepared = null;
  cancelled = false;
  const file = input?.files?.[0];
  if (!file) return { ok: false, error: "" };
  const name = baseName(file.name);
  try {
    if (file.size > limits.maxInputBytes) return fail("TooLarge");
    if (await isMp3(file)) {
      if (file.size > limits.maxBytes) return fail("TooLarge");
      const duration = await mediaDuration(file, "audio");
      if (duration === null) return fail("NotAudio");
      if (duration > limits.maxSeconds + 1) return fail("TooLong");
      prepared = file;
      return { ok: true, name, duration, origin: "File" };
    }

    // A video or another audio format: check its length first (cheap), then decode and encode.
    const known = await mediaDuration(file, file.type.startsWith("audio/") ? "audio" : "video");
    if (known !== null && known > limits.maxConvertSeconds + 1) return fail("TooLong");
    progress(dotnet, 0);
    const audio = await decode(file);
    if (!audio) return fail("NotAudio");
    if (audio.duration > limits.maxConvertSeconds + 1) return fail("TooLong");
    const mp3 = await encode(audio, dotnet);
    if (!mp3) return fail("Cancelled");
    if (mp3.size > limits.maxBytes) return fail("TooLarge");
    prepared = mp3;
    return { ok: true, name, duration: audio.duration, origin: isVideo(file) ? "Video" : "File" };
  } catch (e) {
    console.warn("OnCue sound import:", e?.name, e?.message);
    return fail(e?.name === "QuotaExceededError" || e instanceof RangeError ? "TooLarge" : "ConvertFailed");
  } finally {
    try { input.value = ""; } catch { /* the same file can be picked again */ }
  }
}

/**
 * The prepared MP3 for .NET (once). Returned as the Blob itself: Blazor turns a Blob returned for an
 * IJSStreamReference into the stream reference (wrapping it here first makes it fail with "not a typed array or blob").
 */
export function takePrepared() {
  const blob = prepared;
  prepared = null;
  if (!blob) throw new Error("No sound prepared");
  return blob;
}

export function cancel() {
  cancelled = true;
  prepared = null;
}

// ---------------------------------------------------------------- helpers

function fail(error) {
  prepared = null;
  return { ok: false, error };
}

function baseName(fileName) {
  const dot = fileName.lastIndexOf(".");
  return (dot > 0 ? fileName.slice(0, dot) : fileName).replace(/[_]+/g, " ").trim();
}

function progress(dotnet, fraction) {
  try { dotnet?.invokeMethodAsync("OnImportProgress", fraction); } catch { /* the sheet is gone */ }
}

/**
 * MP3: two MPEG audio frames in a row (the first one's length lands on the second), after an ID3 tag if there is one.
 * One header alone isn't enough: in PCM or video data the same bits turn up by chance. Mirrors Mp3 in OnCue.Core.
 */
async function isMp3(file) {
  const tag = new Uint8Array(await file.slice(0, 10).arrayBuffer());
  let start = 0;
  if (tag.length === 10 && tag[0] === 0x49 && tag[1] === 0x44 && tag[2] === 0x33) {
    start = 10 + (((tag[6] & 0x7f) << 21) | ((tag[7] & 0x7f) << 14) | ((tag[8] & 0x7f) << 7) | (tag[9] & 0x7f))
      + (tag[5] & 0x10 ? 10 : 0);
  }
  const d = new Uint8Array(await file.slice(start, start + 16384).arrayBuffer());
  for (let i = 0; i + 4 <= d.length && i <= 8192; i++) {
    const length = frameLength(d, i);
    if (length && i + length + 4 <= d.length && frameLength(d, i + length)
      && d[i + 1] >> 1 === d[i + length + 1] >> 1 && (d[i + 2] & 0x0c) === (d[i + length + 2] & 0x0c)) {
      return true;
    }
  }
  return false;
}

// kbps by [MPEG-1 ? 0 : 1][layer - 1][index]
const Bitrates = [
  [
    [0, 32, 64, 96, 128, 160, 192, 224, 256, 288, 320, 352, 384, 416, 448],
    [0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384],
    [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320],
  ],
  [
    [0, 32, 48, 56, 64, 80, 96, 112, 128, 144, 160, 176, 192, 224, 256],
    [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160],
    [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160],
  ],
];

/** The length of the MPEG audio frame whose header starts at i; 0 when it isn't one. */
function frameLength(d, i) {
  if (i + 4 > d.length || d[i] !== 0xff || (d[i + 1] & 0xe0) !== 0xe0) return 0;
  const version = (d[i + 1] >> 3) & 3, layer = (d[i + 1] >> 1) & 3;
  const bitrateIndex = d[i + 2] >> 4, rateIndex = (d[i + 2] >> 2) & 3;
  if (version === 1 || layer === 0 || bitrateIndex === 0 || bitrateIndex === 15 || rateIndex === 3) return 0;
  const layerNumber = 4 - layer;
  const bitrate = Bitrates[version === 3 ? 0 : 1][layerNumber - 1][bitrateIndex] * 1000;
  const sampleRate = [44100, 48000, 32000][rateIndex] >> (version === 3 ? 0 : version === 2 ? 1 : 2);
  const padding = (d[i + 2] >> 1) & 1;
  if (layerNumber === 1) return (Math.floor(12 * bitrate / sampleRate) + padding) * 4;
  return Math.floor((layerNumber === 3 && version !== 3 ? 72 : 144) * bitrate / sampleRate) + padding;
}

/** A video by its type, or by its extension when the picker gives no type. */
function isVideo(file) {
  if (file.type) return file.type.startsWith("video/");
  return /\.(mp4|m4v|mov|3gp|webm|mkv|avi)$/i.test(file.name);
}

/** Seconds from the media element's metadata, or null when it can't read the file (8 s at most). */
function mediaDuration(file, kind) {
  return new Promise((resolve) => {
    const el = document.createElement(kind);
    const url = URL.createObjectURL(file);
    let settled = false;
    const done = (value) => {
      if (settled) return;
      settled = true;
      clearTimeout(timer);
      el.removeAttribute("src");
      try { el.load(); } catch { /* released */ }
      URL.revokeObjectURL(url);
      resolve(value);
    };
    const timer = setTimeout(() => done(null), 8000);
    el.preload = "metadata";
    el.muted = true;
    el.onloadedmetadata = () => done(Number.isFinite(el.duration) ? el.duration : null);
    el.onerror = () => done(null);
    el.src = url;
  });
}

async function decode(file) {
  const Ctx = window.OfflineAudioContext || window.webkitOfflineAudioContext;
  const context = new Ctx(1, 1, 44100);
  const data = await file.arrayBuffer();
  try {
    return await new Promise((resolve, reject) => {
      // The callback form as well: older WebKit has no promise.
      const result = context.decodeAudioData(data, resolve, reject);
      result?.then?.(resolve, reject);
    });
  } catch (e) {
    if (e?.name === "EncodingError" || e?.name === "NotSupportedError" || e === null) return null;
    throw e;
  }
}

/** Mono, 128 kbps, at the decoded rate, peak-normalised; null when cancelled. */
async function encode(audio, dotnet) {
  const lame = await loadLame();
  const rate = audio.sampleRate;
  const length = audio.length;
  const channels = [];
  for (let c = 0; c < audio.numberOfChannels; c++) channels.push(audio.getChannelData(c));

  let peak = 0;
  for (let i = 0; i < length; i++) {
    let v = 0;
    for (const ch of channels) v += ch[i];
    v = Math.abs(v / channels.length);
    if (v > peak) peak = v;
  }
  const gain = peak > 0.001 && peak < TARGET_PEAK ? TARGET_PEAK / peak : 1;

  const encoder = new lame.Mp3Encoder(1, rate, 128);
  const parts = [];
  const block = new Int16Array(BLOCK);
  let sliceStart = performance.now();
  let reported = 0;
  for (let start = 0; start < length; start += BLOCK) {
    if (cancelled) return null;
    const n = Math.min(BLOCK, length - start);
    for (let i = 0; i < n; i++) {
      let v = 0;
      for (const ch of channels) v += ch[start + i];
      v = (v / channels.length) * gain;
      block[i] = v >= 1 ? 32767 : v <= -1 ? -32768 : Math.round(v * 32767);
    }
    const out = encoder.encodeBuffer(n === BLOCK ? block : block.subarray(0, n));
    if (out.length) parts.push(new Uint8Array(out));
    if (performance.now() - sliceStart > SLICE_MS) {
      const fraction = start / length;
      if (fraction - reported >= 0.02) {
        reported = fraction;
        progress(dotnet, fraction);
      }
      await new Promise((r) => setTimeout(r, 0));
      sliceStart = performance.now();
    }
  }
  const end = encoder.flush();
  if (end.length) parts.push(new Uint8Array(end));
  progress(dotnet, 1);
  return new Blob(parts, { type: "audio/mpeg" });
}

function loadLame() {
  if (window.lamejs?.Mp3Encoder) return Promise.resolve(window.lamejs);
  lamePromise ??= new Promise((resolve, reject) => {
    const script = document.createElement("script");
    script.src = new URL("./vendor/lame.min.js", import.meta.url).href;
    script.async = true;
    script.onload = () => (window.lamejs?.Mp3Encoder ? resolve(window.lamejs) : reject(new Error("lamejs missing")));
    script.onerror = () => {
      lamePromise = null;
      reject(new Error("lamejs failed to load"));
    };
    document.head.appendChild(script);
  });
  return lamePromise;
}
