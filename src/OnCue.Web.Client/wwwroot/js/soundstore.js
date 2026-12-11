// Imported alarm sounds in the browser (M27, DECISIONS §36): the MP3s as blobs in their own IndexedDB database.
// Not in "oncue" (storage.js): a new object store there needs a version upgrade, which waits for every other open
// OnCue tab to close. Names and lengths live with the other documents (the device-local "sounds" collection).

const DB_NAME = "oncue-sounds";
const STORE = "files";
let dbPromise;
const urls = new Map(); // id → object URL, made once per page

function open() {
  dbPromise ??= new Promise((resolve, reject) => {
    const request = indexedDB.open(DB_NAME, 1);
    request.onupgradeneeded = () => {
      if (!request.result.objectStoreNames.contains(STORE)) request.result.createObjectStore(STORE);
    };
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => {
      dbPromise = undefined;
      reject(request.error);
    };
  });
  return dbPromise;
}

function done(request) {
  return new Promise((resolve, reject) => {
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => reject(request.error);
  });
}

function completed(tx) {
  return new Promise((resolve, reject) => {
    tx.oncomplete = () => resolve();
    tx.onerror = () => reject(tx.error);
    tx.onabort = () => reject(tx.error);
  });
}

export async function put(id, bytes) {
  const db = await open();
  const tx = db.transaction(STORE, "readwrite");
  tx.objectStore(STORE).put(new Blob([bytes], { type: "audio/mpeg" }), id);
  await completed(tx);
  forget(id);
}

export async function remove(id) {
  const db = await open();
  const tx = db.transaction(STORE, "readwrite");
  tx.objectStore(STORE).delete(id);
  await completed(tx);
  forget(id);
}

export async function exists(id) {
  const db = await open();
  return (await done(db.transaction(STORE, "readonly").objectStore(STORE).count(id))) > 0;
}

/** An object URL to play the sound with, or null when it isn't in this browser. */
export async function url(id) {
  if (urls.has(id)) return urls.get(id);
  const db = await open();
  const blob = await done(db.transaction(STORE, "readonly").objectStore(STORE).get(id));
  if (!blob) return null;
  const made = URL.createObjectURL(blob);
  urls.set(id, made);
  return made;
}

function forget(id) {
  const made = urls.get(id);
  if (made) {
    URL.revokeObjectURL(made);
    urls.delete(id);
  }
}
