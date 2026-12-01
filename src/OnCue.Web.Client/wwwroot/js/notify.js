// Reminder notifications in the browser. Timers live in this page, so reminders only arrive while OnCue is
// open in a tab (the UI says so; reliable reminders need the mobile app). Notifications are shown through the
// service worker (/sw.js) where possible: that is what allows action buttons and works on Android Chrome.

const timers = new Map(); // id -> { handle, item }
let dotnet = null;
let labels = { snooze: 'Snooze', gotIt: 'Got it' };
let registration = null;

// A timer that fires much later than planned (laptop asleep, tab frozen) is dropped instead of shown late.
const MaxLateMs = 5 * 60 * 1000;
const MaxDelayMs = 2147483647; // setTimeout limit (~24.8 days); the planning horizon is shorter

function supported() {
    return 'Notification' in window && window.isSecureContext;
}

export function access() {
    if (!supported()) return 'unsupported';
    return Notification.permission; // 'default' | 'granted' | 'denied'
}

async function worker() {
    if (registration || !('serviceWorker' in navigator)) return registration;
    try {
        registration = await navigator.serviceWorker.register('sw.js', { scope: './' });
        await navigator.serviceWorker.ready;
    } catch {
        registration = null; // plain Notification fallback below
    }
    return registration;
}

export async function init(ref, actionLabels) {
    dotnet = ref;
    labels = actionLabels ?? labels;
    if (!('serviceWorker' in navigator)) return;
    navigator.serviceWorker.addEventListener('message', event => {
        const m = event.data;
        if (m && m.type === 'oncue-notification') {
            dotnet?.invokeMethodAsync('OnResponse', m.action, m.key ?? '', m.eventId ?? null);
        }
    });
    navigator.serviceWorker.startMessages();
    if (access() === 'granted') await worker();
}

export async function request() {
    if (!supported()) return 'unsupported';
    try {
        await Notification.requestPermission();
    } catch {
        // Very old Safari only has the callback form; the permission is read below either way.
    }
    if (Notification.permission === 'granted') await worker();
    return Notification.permission;
}

export function pending() {
    return [...timers.keys()];
}

export function schedule(items) {
    for (const item of items) {
        cancelOne(item.id);
        const delay = item.fireAt - Date.now();
        if (delay > MaxDelayMs) continue;
        const handle = setTimeout(() => {
            timers.delete(item.id);
            if (Date.now() - item.fireAt <= MaxLateMs) show(item);
        }, Math.max(0, delay));
        timers.set(item.id, { handle, item });
    }
}

function cancelOne(id) {
    const t = timers.get(id);
    if (t) {
        clearTimeout(t.handle);
        timers.delete(id);
    }
}

export function cancel(ids) {
    for (const id of ids) cancelOne(id);
}

export async function clear(ids) {
    const reg = await worker();
    if (!reg || !reg.getNotifications) return;
    const wanted = new Set(ids);
    for (const n of await reg.getNotifications()) {
        if (n.data && wanted.has(n.data.id)) n.close();
    }
}

export async function show(item) {
    if (access() !== 'granted') return;
    const options = {
        body: item.body,
        tag: `oncue-${item.id}`,
        renotify: true,
        silent: !!item.silent,
        data: { id: item.id, key: item.key, eventId: item.eventId },
        icon: 'icon-192.png',
        badge: 'favicon-48.png',
    };
    const reg = await worker();
    if (reg && reg.showNotification) {
        if (item.kind !== 'Nudge' && item.key) {
            options.actions = [
                { action: 'snooze', title: labels.snooze },
                { action: 'gotit', title: labels.gotIt },
            ];
        }
        await reg.showNotification(item.title, options);
        return;
    }

    const n = new Notification(item.title, options);
    n.onclick = () => {
        window.focus();
        n.close();
        dotnet?.invokeMethodAsync('OnResponse', 'open', item.key ?? '', item.eventId ?? null);
    };
}
