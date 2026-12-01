// OnCue service worker. Its only job (for now) is reminder notifications: showing them with action buttons
// and routing clicks back to the open app. No fetch handler and no caching.

self.addEventListener('install', () => self.skipWaiting());
self.addEventListener('activate', event => event.waitUntil(self.clients.claim()));

self.addEventListener('notificationclick', event => {
    const notification = event.notification;
    const data = notification.data || {};
    notification.close();
    const action = event.action === 'snooze' ? 'snooze' : event.action === 'gotit' ? 'gotit' : 'open';

    event.waitUntil((async () => {
        const windows = await self.clients.matchAll({ type: 'window', includeUncontrolled: true });
        const client = windows.find(c => c.focused) || windows[0];
        if (client) {
            client.postMessage({ type: 'oncue-notification', action, key: data.key, eventId: data.eventId });
            if (action === 'open' && 'focus' in client) await client.focus();
        } else if (action === 'open') {
            // The tab was closed: just open the app (event ids are never put in a URL).
            await self.clients.openWindow('./');
        }
    })());
});
