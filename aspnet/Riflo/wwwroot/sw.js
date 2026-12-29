// RIFLO offline copy for the pilgrim: the pages under /me (or /g for a guest without an account) (bus, room, hotel, notices, programme, plans) are kept on
// the phone when opened online, and shown when the network drops (inside the Haram, on the bus).
// Nothing from /account, /admin, /agency or /api is kept. Signing out deletes the copy.
const PAGES = "riflo-pages-v1", STATIC = "riflo-static-v1"; // v3: guest pages
const keepPage = p => p === "/me" || p.startsWith("/me/") || p === "/g" || (p.startsWith("/g/") && !p.startsWith("/g/k/")) || p.startsWith("/t/");
const isStatic = p => /^\/(css|js|fonts|lib)\//.test(p) || p === "/favicon.ico";

self.addEventListener("install", () => self.skipWaiting());
self.addEventListener("activate", e => e.waitUntil((async () => {
  for (const k of await caches.keys()) if (k !== PAGES && k !== STATIC) await caches.delete(k);
  await self.clients.claim();
})()));

self.addEventListener("message", e => { if (e.data === "clear") e.waitUntil(caches.delete(PAGES)); });

self.addEventListener("fetch", e => {
  const req = e.request, url = new URL(req.url);
  if (req.method !== "GET" || url.origin !== location.origin) return;
  if (req.mode === "navigate" && keepPage(url.pathname)) {
    e.respondWith((async () => {
      try {
        const res = await fetch(req);
        // only a real page of the signed-in pilgrim (not a redirect to the login page)
        if (res.ok && !res.redirected) (await caches.open(PAGES)).put(req, res.clone());
        return res;
      } catch {
        const cache = await caches.open(PAGES);
        return (await cache.match(req, { ignoreSearch: false })) || (await cache.match(url.pathname.startsWith("/g") ? "/g" : "/me")) ||
          new Response("<!doctype html><meta charset=utf-8><meta name=viewport content='width=device-width'><title>RIFLO</title>" +
            "<p dir=rtl>هذه الصفحة غير محفوظة على جهازك بعد. افتحها مرة وأنت متصل لتعمل بدون إنترنت.</p>" +
            "<p dir=ltr>This page is not saved on your phone yet. Open it once while online to use it offline.</p>",
            { status: 503, headers: { "Content-Type": "text/html; charset=utf-8" } });
      }
    })());
  } else if (isStatic(url.pathname)) {
    e.respondWith((async () => {
      const cache = await caches.open(STATIC), hit = await cache.match(req);
      const net = fetch(req).then(r => { if (r.ok) cache.put(req, r.clone()); return r; }).catch(() => hit);
      return hit || net;
    })());
  }
});
