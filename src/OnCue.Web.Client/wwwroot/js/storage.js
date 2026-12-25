// IndexedDB storage for the web head.
//  - "docs":    JSON documents keyed by [collection, id]
//  - "secrets": subscription URLs, AES-GCM encrypted
//  - "keys":    the AES key: a NON-EXTRACTABLE WebCrypto key (script can use it, never read its bytes)
// This protects secrets against casual reads of the browser profile/backups, not against XSS. See DECISIONS.md.

const DB_NAME = "oncue";
const DB_VERSION = 1;
let dbPromise;

function open() {
  dbPromise ??= new Promise((resolve, reject) => {
    const request = indexedDB.open(DB_NAME, DB_VERSION);
    request.onupgradeneeded = () => {
      const db = request.result;
      if (!db.objectStoreNames.contains("docs")) {
        db.createObjectStore("docs", { keyPath: ["c", "id"] }).createIndex("c", "c");
      }
      if (!db.objectStoreNames.contains("secrets")) db.createObjectStore("secrets");
      if (!db.objectStoreNames.contains("keys")) db.createObjectStore("keys");
    };
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => reject(request.error);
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

/** Ask the browser not to evict our data under storage pressure (best effort). */
export async function requestPersistence() {
  try { return await navigator.storage?.persist?.() ?? false; } catch { return false; }
}

export async function getAll(collection) {
  const db = await open();
  const rows = await done(db.transaction("docs", "readonly").objectStore("docs").index("c").getAll(IDBKeyRange.only(collection)));
  return rows.map((r) => r.json);
}

export async function getEntries(collection) {
  const db = await open();
  const rows = await done(db.transaction("docs", "readonly").objectStore("docs").index("c").getAll(IDBKeyRange.only(collection)));
  return rows.map((r) => ({ id: r.id, json: r.json }));
}

export async function write(collection, puts, deletes) {
  const db = await open();
  const tx = db.transaction("docs", "readwrite");
  const store = tx.objectStore("docs");
  for (const id of deletes) store.delete([collection, id]);
  for (const p of puts) store.put({ c: collection, id: p.id, json: p.json });
  await completed(tx);
}

// ---------------------------------------------------------------- secrets

async function getKey(db) {
  let key = await done(db.transaction("keys", "readonly").objectStore("keys").get("main"));
  if (!key) {
    key = await crypto.subtle.generateKey({ name: "AES-GCM", length: 256 }, false, ["encrypt", "decrypt"]);
    const tx = db.transaction("keys", "readwrite");
    tx.objectStore("keys").put(key, "main");
    await completed(tx);
  }
  return key;
}

export async function secretSet(name, value) {
  const db = await open();
  const key = await getKey(db);
  const iv = crypto.getRandomValues(new Uint8Array(12));
  const data = await crypto.subtle.encrypt({ name: "AES-GCM", iv }, key, new TextEncoder().encode(value));
  const tx = db.transaction("secrets", "readwrite");
  tx.objectStore("secrets").put({ iv, data }, name);
  await completed(tx);
}

export async function secretGet(name) {
  const db = await open();
  const record = await done(db.transaction("secrets", "readonly").objectStore("secrets").get(name));
  if (!record) return null;
  try {
    const key = await getKey(db);
    const plain = await crypto.subtle.decrypt({ name: "AES-GCM", iv: record.iv }, key, record.data);
    return new TextDecoder().decode(plain);
  } catch {
    return null; // key was reset: treat as missing so the UI asks for the link again
  }
}

export async function secretRemove(name) {
  const db = await open();
  const tx = db.transaction("secrets", "readwrite");
  tx.objectStore("secrets").delete(name);
  await completed(tx);
}

// ---------------------------------------------------------------- other tabs (DECISIONS §43)
// Every tab keeps the account and its data in memory. When one signs in or out, the others start over at once, so
// nothing of the previous account stays on screen or gets written back. (AccountService also checks before it writes.)

const tabs = "BroadcastChannel" in globalThis ? new BroadcastChannel("oncue-account") : null;
if (tabs) tabs.onmessage = restart;

export function restartOtherTabs() {
  tabs?.postMessage("changed"); // never reaches the tab that sends it
}

export function restart() {
  location.replace(document.baseURI);
}

// ---------------------------------------------------------------- clipboard

export async function readClipboard() {
  try { return await navigator.clipboard.readText(); } catch { return null; }
}
