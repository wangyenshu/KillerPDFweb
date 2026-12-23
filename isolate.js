// Service worker that adds the two headers required for threads, for servers that cannot send them, such as GitHub Pages.
addEventListener("install", () => skipWaiting());
addEventListener("activate", e => e.waitUntil(clients.claim()));
addEventListener("fetch", e => {
    if (e.request.cache === "only-if-cached" && e.request.mode !== "same-origin") return;
    e.respondWith(fetch(e.request).then(from => {
        if (from.status === 0) return from;
        const headers = new Headers(from.headers);
        headers.set("Cross-Origin-Embedder-Policy", "require-corp");
        headers.set("Cross-Origin-Opener-Policy", "same-origin");
        headers.set("Cross-Origin-Resource-Policy", "cross-origin");
        return new Response(from.body, { status: from.status, statusText: from.statusText, headers });
    }));
});
