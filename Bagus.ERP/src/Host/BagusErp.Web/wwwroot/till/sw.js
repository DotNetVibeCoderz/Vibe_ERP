// Keeps the till itself on the device. Data is kept by till.js; nothing from /api is stored here.
const NAME = "till-1", FILES = ["index.html", "till.css", "till.js", "../favicon.png", "../fonts/PlusJakartaSans-Regular.ttf", "../fonts/PlusJakartaSans-Bold.ttf"];
addEventListener("install", e => e.waitUntil(caches.open(NAME).then(c => c.addAll(FILES)).then(() => skipWaiting())));
addEventListener("activate", e => e.waitUntil(caches.keys().then(k => Promise.all(k.filter(x => x.startsWith("till-") && x !== NAME).map(x => caches.delete(x)))).then(() => clients.claim())));
addEventListener("fetch", e => {
  const url = new URL(e.request.url);
  if (e.request.method !== "GET" || url.origin !== location.origin || url.pathname.startsWith("/api/")) return;
  // The network first, so an update arrives; the copy when there is none or it is too slow.
  e.respondWith((async () => {
    const cache = await caches.open(NAME), old = await cache.match(e.request, { ignoreSearch: true });
    try {
      const fresh = await (old ? Promise.race([fetch(e.request), new Promise((_, no) => setTimeout(() => no(new Error("slow")), 3000))]) : fetch(e.request));
      if (fresh.ok && old) await cache.put(e.request, fresh.clone());
      return fresh.ok || !old ? fresh : old;
    } catch (x) { if (old) return old; throw x; }
  })());
});
