const bar = document.getElementById("bar"), note = document.getElementById("note");
function stop(text) { note.textContent = text; bar.parentElement.style.display = "none"; }

// The app requires threads, which browsers allow only on cross-origin isolated pages. A server enables isolation with two response headers.
// If it does not send them, isolate.js adds them from a service worker after one reload.
if (!globalThis.crossOriginIsolated) {
    let tried = true;
    try { tried = sessionStorage.getItem("isolated"); sessionStorage.setItem("isolated", "1"); } catch { /* without session storage, do not reload, because that could loop */ }
    if (navigator.serviceWorker && !tried) {
        try { await navigator.serviceWorker.register("./isolate.js"); await navigator.serviceWorker.ready; location.reload(); await new Promise(() => { }); }
        catch (e) { console.error(e); }
    }
    stop("This address can't run KillerPDF: its server has to send the headers Cross-Origin-Opener-Policy: same-origin and Cross-Origin-Embedder-Policy: require-corp, over HTTPS or from localhost.");
    throw new Error("not cross-origin isolated");
}
try { sessionStorage.removeItem("isolated"); } catch { }
// Threads in Safari do not detect memory growth, and fail when they access the added memory. Allocate the maximum size at startup, or as
// much of it as the device allows.
if (navigator.vendor.startsWith("Apple")) {
    const Memory = WebAssembly.Memory;
    WebAssembly.Memory = function (wanted) {
        for (let pages = wanted.maximum; pages > wanted.initial; pages /= 2)
            try { return new Memory({ ...wanted, initial: pages, maximum: pages }); } catch { }
        return new Memory(wanted);
    };
}
// Import .NET only after the isolation check, because it does not load in a page without threads.
const [{ dotnet }, killer] = await Promise.all([import("./_framework/dotnet.js"), import("./killer.js")]);

// pack.py stores the large files compressed, because many simple web servers send files uncompressed. They are decompressed as they
// download.
const packed = "packed" in document.documentElement.dataset;
// .NET does not verify files supplied by a custom loader. Check them against the hashes in dotnet.js, which also detects cached files from
// another version.
const unpack = async (uri, integrity) => {
    const said = await fetch(uri + ".packed", { cache: "no-cache" });
    if (!said.ok) throw new Error(`${said.status} for ${uri}`);
    const data = await new Response(said.body.pipeThrough(new DecompressionStream("gzip"))).arrayBuffer();
    if (integrity?.startsWith("sha256-")) {
        const hash = btoa(String.fromCharCode(...new Uint8Array(await crypto.subtle.digest("SHA-256", data))));
        if (hash !== integrity.slice(7)) throw new Error(`${uri.split("/").pop()} is damaged or from another version. Reload the page without its cache (Ctrl+Shift+R).`);
    }
    return new Response(data, { headers: { "Content-Type": uri.endsWith(".wasm") ? "application/wasm" : "application/octet-stream" } });
};

try {
    const runtime = await dotnet
        .withResourceLoader((type, name, uri, integrity) => packed && /\.(wasm|dat)$/.test(name) ? unpack(uri, integrity) : undefined)
        .withModuleConfig({ onDownloadResourceProgress: (loaded, total) => { bar.style.width = Math.round(100 * loaded / Math.max(1, total)) + "%"; } })
        // By default, the runtime terminates if a thread takes more than five seconds to suspend for garbage collection, which can happen
        // on a busy computer.
        .withEnvironmentVariables({ MONO_SLEEP_ABORT_LIMIT: "3600000", HOME: "/home/web_user", XDG_CONFIG_HOME: "/home/web_user/.config", XDG_DATA_HOME: "/home/web_user/.local/share", XDG_DOCUMENTS_DIR: "/home/web_user/Documents" })
        .withApplicationCulture(navigator.language)
        .create();
    note.textContent = "Starting…";
    await killer.attach(runtime);
    await killer.restore();
    const paths = await killer.fromLink(), name = runtime.getConfig().mainAssemblyName;
    killer.setExports({
        "KillerPDF.Web.Windowing": await runtime.getAssemblyExports("KillerPDF.Web.Windowing.dll"),
        "KillerPDF": await runtime.getAssemblyExports(name),
    });
    const running = runtime.runMain(name, paths);
    killer.started();
    await running;
} catch (e) {
    console.error(e);
    if (document.getElementById("splash")) stop("KillerPDF could not start: " + (e?.message ?? e));
}
