// Page script for KillerPDF for the web: window management, file transfer, printing and persistent storage. Runs on the browser's main
// thread. The app runs in workers and calls these functions through JSHost (module "killer").
let exportsOf = null, runtime = null, FS = null;
const desk = () => document.getElementById("desk");

/** Called once by main.js, after the runtime has started and before the app starts. */
export async function attach(rt) {
    runtime = rt;
    FS = rt.Module.FS;
    globalThis.addEventListener("resize", report);
    watchZoom();
    document.addEventListener("fullscreenchange", () => { if (!document.fullscreenElement) call("KillerPDF.Web.Windowing", "OnLeftFullScreen"); });
}
export function setExports(byAssembly) { exportsOf = byAssembly; }

const paths = {
    "KillerPDF.Web.Windowing": e => e.KillerPDF.Web.Windowing.WebDesktop,
    "KillerPDF": e => e.KillerPDF.Web.Browser,
};
function call(assembly, name, ...args) {
    const from = exportsOf?.[assembly];
    if (!from) return;
    try { const done = paths[assembly](from)[name](...args); done?.catch?.(e => console.error(name, e)); return done; } catch (e) { console.error(name, e); }
}

// ---- Windows ----
// Avalonia tracks canvas sizes with a ResizeObserver, whose delayed notifications could overwrite a newer size. The app sets these sizes
// itself, so its canvases are excluded.
const RealObserver = globalThis.ResizeObserver;
globalThis.ResizeObserver = class extends RealObserver {
    observe(element, options) { if (!element.closest?.(".kp-window")) super.observe(element, options); }
};

let pressed = null;   // where the mouse button was pressed, or null
addEventListener("pointerdown", e => { pressed = { x: e.clientX, y: e.clientY }; }, { capture: true, passive: true });
for (const type of ["pointerup", "pointercancel"]) addEventListener(type, () => { pressed = null; }, { capture: true, passive: true });

function report() { call("KillerPDF.Web.Windowing", "OnPageSize", innerWidth, innerHeight, devicePixelRatio); }
function watchZoom() {
    const zoom = matchMedia(`(resolution: ${devicePixelRatio}dppx)`);
    zoom.addEventListener("change", () => { report(); watchZoom(); }, { once: true });
}
const px = n => n + "px";

export const windows = {
    pageSize: () => [innerWidth, innerHeight, devicePixelRatio],
    create(_, id) {
        const host = document.createElement("div");
        host.className = "kp-window";
        host.dataset.window = id;
        host.style.display = "none";
        // Avalonia receives mouse movement but is not notified when the pointer moves to another window.
        host.addEventListener("pointerleave", e => { if (e.pointerType === "mouse" && !e.buttons) call("KillerPDF.Web.Windowing", "OnLeave", id, e.pointerId); });
        desk().append(host);
        return host;
    },
    place(host, x, y, width, height) {
        host.place = { x, y, width, height };
        Object.assign(host.style, { left: px(x), top: px(y), width: px(width), height: px(height) });
    },
    show(host, z, kind) {
        document.getElementById("dock").querySelector(`[data-window="${host.dataset.window}"]`)?.remove();
        host.dataset.kind = kind;
        host.style.pointerEvents = "";
        host.style.zIndex = z;
        host.style.display = "block";
    },
    reveal() {
        const splash = document.getElementById("splash");
        if (!splash) return;
        splash.remove();
        if (matchMedia("(prefers-contrast: more)").matches) call("KillerPDF", "OnContrast", true);
        watch();
    },
    hide(host) {
        document.getElementById("dock").querySelector(`[data-window="${host.dataset.window}"]`)?.remove();
        host.style.display = "none";
    },
    raise(host, z) { host.style.zIndex = z; },
    title(host, title) { document.title = title || "KillerPDF"; },
    hit(host, on) { host.style.pointerEvents = on ? "" : "none"; },
    minimize(host, title) {
        host.style.display = "none";
        const button = document.createElement("button");
        button.dataset.window = host.dataset.window;
        button.textContent = title || "KillerPDF";
        button.onclick = () => call("KillerPDF.Web.Windowing", "OnRestore", +host.dataset.window);
        document.getElementById("dock").append(button);
    },
    fullScreen(_, on) {
        if (on) document.documentElement.requestFullscreen?.().catch(() => { });
        else if (document.fullscreenElement) document.exitFullscreen?.().catch(() => { });
    },
    /** Tracks a move or resize until the button is released, and reports the new position to the app. */
    drag(host, edge, minWidth, minHeight, maxWidth, maxHeight) {
        // The request arrives shortly after the button press, by which time a quick click has already ended.
        const start = { ...host.place }, id = +host.dataset.window;
        if (!pressed) { call("KillerPDF.Web.Windowing", "OnPlaced", id, start.x, start.y, start.width, start.height, true); return; }
        const from = pressed;
        const clamp = (n, low, high) => Math.min(high, Math.max(low, n));
        let queued = false;
        const tell = done => { const p = host.place; call("KillerPDF.Web.Windowing", "OnPlaced", id, p.x, p.y, p.width, p.height, done); };
        const move = e => {
            const dx = e.clientX - from.x, dy = e.clientY - from.y;
            let { x, y, width, height } = start;
            if (edge === "move") { x = clamp(x + dx, 80 - width, innerWidth - 80); y = clamp(y + dy, 0, innerHeight - 30); }
            else {
                if (edge.includes("e")) width = clamp(width + dx, minWidth, maxWidth);
                if (edge.includes("s")) height = clamp(height + dy, minHeight, maxHeight);
                if (edge.includes("w")) { const w = clamp(width - dx, minWidth, maxWidth); x += width - w; width = w; }
                if (edge.includes("n")) { const h = clamp(height - dy, minHeight, maxHeight); y += height - h; height = h; }
            }
            windows.place(host, Math.round(x), Math.round(y), Math.round(width), Math.round(height));
            e.stopPropagation();
            if (!queued) { queued = true; requestAnimationFrame(() => { queued = false; tell(false); }); }
        };
        const end = () => {
            removeEventListener("pointermove", move, true);
            removeEventListener("pointerup", end, true);
            removeEventListener("pointercancel", end, true);
            tell(true);
        };
        addEventListener("pointermove", move, true);
        addEventListener("pointerup", end, true);
        addEventListener("pointercancel", end, true);
    },
};

// Text from input methods, and text entered without key events: from an emoji panel, dictation or a phone keyboard.
const compose = (e, stage, text) => call("KillerPDF.Web.Windowing", "OnCompose", +e.target.closest(".kp-window").dataset.window, stage, text ?? "", e.timeStamp);
for (const stage of ["compositionstart", "compositionupdate", "compositionend"]) addEventListener(stage, e => {
    if (!e.target.closest?.(".kp-window")) return;
    e.stopPropagation();
    compose(e, stage, e.data);
}, true);
addEventListener("beforeinput", e => {
    if (!e.target.closest?.(".kp-window") || e.isComposing) return;
    e.stopPropagation();
    if (e.inputType === "insertText" && e.data) { e.preventDefault(); compose(e, "compositionstart"); compose(e, "compositionend", e.data); }
    else if (e.inputType === "deleteContentBackward") {
        e.preventDefault();
        for (const type of ["keydown", "keyup"]) e.target.dispatchEvent(new KeyboardEvent(type, { key: "Backspace", code: "Backspace", bubbles: true }));
    }
}, true);

// ---- Persistent storage in IndexedDB: settings, signatures, stamps, macros and OCR languages. Documents are not stored. ----
const HOME = "/home/web_user", KEEP = [HOME + "/.config/KillerPDF", HOME + "/.local/share/KillerPDF"], SKIP = /\/(Temp|run|web-fonts)(\/|$)/;
let kept = new Map(), db = null;
const ask = request => new Promise((yes, no) => { request.onsuccess = () => yes(request.result); request.onerror = () => no(request.error); });
export async function restore() {
    for (const folder of [...KEEP, HOME + "/Documents"]) FS.mkdirTree(folder);
    try {
        const open = indexedDB.open("KillerPDF", 1);
        open.onupgradeneeded = () => open.result.createObjectStore("files");
        db = await ask(open);
        const store = db.transaction("files").objectStore("files");
        const [names, files] = await Promise.all([ask(store.getAllKeys()), ask(store.getAll())]);
        names.forEach((name, i) => {
            FS.mkdirTree(name.slice(0, name.lastIndexOf("/")));
            FS.writeFile(name, files[i]);
            kept.set(name, stamp(name));
        });
    } catch (e) { db = null; console.warn("Settings can't be kept in this browser:", e?.message ?? e); }
    setInterval(keep, 1500);
    document.addEventListener("visibilitychange", () => { if (document.visibilityState === "hidden") keep(); });
    addEventListener("pagehide", keep);
}
const stamp = path => { const s = FS.stat(path); return s.size + ":" + (+s.mtime); };
function walk(folder, found) {
    let names;
    try { names = FS.readdir(folder); } catch { return; }
    for (const name of names) {
        if (name === "." || name === ".." || name.endsWith(".tmp") || name.endsWith(".new") || name.endsWith(".lock")) continue;
        const path = folder + "/" + name;
        if (SKIP.test(path)) continue;
        try { if (FS.isDir(FS.stat(path).mode)) walk(path, found); else found.set(path, stamp(path)); } catch { /* it went while this looked */ }
    }
}
function keep() {
    if (!db) return;
    const now = new Map();
    for (const folder of KEEP) walk(folder, now);
    const changed = [...now].filter(([path, s]) => kept.get(path) !== s), gone = [...kept.keys()].filter(path => !now.has(path));
    if (!changed.length && !gone.length) return;
    try {
        const store = db.transaction("files", "readwrite").objectStore("files");
        for (const [path] of changed) store.put(FS.readFile(path).slice(), path);
        for (const path of gone) store.delete(path);
        kept = now;
    } catch (e) { console.warn("Settings were not kept:", e?.message ?? e); }
}

// ---- Files ----
const handles = new Map();   // maps a path in the tab to its file handle on the computer
const chosen = new Set();    // paths just chosen in the save dialog, which the browser has already created as empty files
const ARRIVING = HOME + "/.arriving";
let arrived = 0;
const classic = new URLSearchParams(location.search).has("classic") || !globalThis.showOpenFilePicker || (() => { try { return self !== top && !top.location.href; } catch { return true; } })();
function free(folder, name) {
    name = name.replace(/[\/\x00-\x1f]/g, "_") || "file";   // names are passed to the app separated by line breaks
    const dot = name.lastIndexOf("."), stem = dot > 0 ? name.slice(0, dot) : name, end = dot > 0 ? name.slice(dot) : "";
    for (let n = 1; ; n++) { const path = `${folder}/${n > 1 ? `${stem} (${n})` : stem}${end}`; if (!FS.analyzePath(path).exists) return path; }
}
/** Copies files into the tab and returns their paths. Files are written next to the target folder and then moved into it together, so
 *  that the app does not treat a partially copied file as its own output. */
async function takeIn(folder, given) {
    const read = [];
    FS.mkdirTree(ARRIVING);
    for (const { file, handle } of given) {
        const to = `${ARRIVING}/${++arrived}`;
        try {
            // If the same file is opened again, reuse its existing path.
            let same = null;
            if (handle) for (const [path, known] of handles) if (FS.analyzePath(path).exists && await known.isSameEntry(handle)) { same = path; break; }
            const reader = file.stream().getReader(), out = FS.open(to, "w");
            try { for (; ;) { const { done, value } = await reader.read(); if (done) break; if (value.length) FS.write(out, value, 0, value.length); } } finally { FS.close(out); }
            read.push({ to, name: file.name, handle, same });
        } catch (e) {
            console.error(e);
            if (FS.analyzePath(to).exists) FS.unlink(to);
            page.say(null, `Could not read ${file.name}: ${e.message}`);
        }
    }
    return read.map(({ to, name, handle, same }) => {
        const path = same ?? free(folder, name);
        FS.rename(to, path);
        if (handle) handles.set(path, handle);
        return path;
    });
}
const types = accept => accept ? [{ description: "Files", accept: { "application/octet-stream": accept.split(",") } }] : undefined;
const mime = name => ({ pdf: "application/pdf", png: "image/png", jpg: "image/jpeg", jpeg: "image/jpeg", zip: "application/zip", txt: "text/plain", html: "text/html", csv: "text/csv", json: "application/json", docx: "application/vnd.openxmlformats-officedocument.wordprocessingml.document", xlsx: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", pptx: "application/vnd.openxmlformats-officedocument.presentationml.presentation", epub: "application/epub+zip" })[name.split(".").pop().toLowerCase()] ?? "application/octet-stream";

export const files = {
    canPickSave: () => !classic,
    async pick(_, folder, accept, several) {
        if (!classic) {
            let picked;
            try { picked = await showOpenFilePicker({ multiple: several, types: types(accept) }); }
            catch (e) { if (e.name === "AbortError") return null; picked = null; }
            if (picked) {
                const given = [];
                for (const handle of picked) try { given.push({ file: await handle.getFile(), handle }); } catch (e) { page.say(null, `Could not read ${handle.name}: ${e.message}`); }
                return (await takeIn(folder, given)).join("\n") || null;
            }
        }
        const input = Object.assign(document.createElement("input"), { type: "file", multiple: several, accept });
        input.style.display = "none";
        document.body.append(input);
        const chosen = await new Promise(done => { input.onchange = () => done([...input.files]); input.oncancel = () => done([]); input.click(); });
        input.remove();
        return (await takeIn(folder, chosen.map(file => ({ file })))).join("\n") || null;
    },
    async pickSave(_, folder, name, accept) {
        try {
            const handle = await showSaveFilePicker({ suggestedName: name, types: types(accept) });
            for (const [path, known] of handles) if (await known.isSameEntry(handle)) return path;
            const path = free(folder, handle.name);
            handles.set(path, handle);
            chosen.add(path);
            return path;
        } catch (e) { if (e.name === "AbortError") return null; throw e; }
    },
    async deliver(_, path, name) {
        const data = FS.readFile(path), blob = new Blob([data.slice()], { type: mime(name) }), handle = handles.get(path);
        let how = "downloaded";
        if (handle) {
            try {
                if (await handle.queryPermission({ mode: "readwrite" }) !== "granted" && await handle.requestPermission({ mode: "readwrite" }) !== "granted") throw new Error("not allowed");
                const out = await handle.createWritable();
                await out.write(blob);
                await out.close();
                chosen.delete(path);
                return "written";
            } catch (e) {
                // The next save retries. The file may be locked temporarily, or the browser may require a more recent click to ask for
                // permission.
                console.warn(e);
                how = "instead";
                if (await handle.queryPermission({ mode: "readwrite" }).catch(() => "denied") === "denied") handles.delete(path);
            }
        }
        // Exported page images get their own names, which leaves the chosen file empty. Remove it.
        for (const other of chosen) if (!FS.analyzePath(other).exists) { chosen.delete(other); handles.get(other)?.remove?.().catch(() => { }); handles.delete(other); }
        const link = Object.assign(document.createElement("a"), { href: URL.createObjectURL(blob), download: name });
        document.body.append(link);
        link.click();
        link.remove();
        setTimeout(() => URL.revokeObjectURL(link.href), 60000);
        return how;
    },
    hasPlace: (_, path) => handles.has(path),
    async fetch(_, url, path) {
        const said = await fetch(url);
        if (!said.ok) return false;
        FS.mkdirTree(path.slice(0, path.lastIndexOf("/")));
        FS.writeFile(path, new Uint8Array(await said.arrayBuffer()));
        return true;
    },
};
/** Loads the files named in the page's URL: ?open=address, which can be repeated. */
export async function fromLink() {
    const paths = [];
    for (const url of new URLSearchParams(location.search).getAll("open")) {
        try {
            const said = await fetch(url);
            if (!said.ok) throw new Error(said.status);
            const path = free(HOME + "/Documents", decodeURIComponent(new URL(url, location.href).pathname.split("/").pop()) || "document.pdf");
            FS.writeFile(path, new Uint8Array(await said.arrayBuffer()));
            paths.push(path);
        } catch (e) { page.say(null, `Could not open ${url}: ${e.message}`); }
    }
    return paths;
}

// Files dropped anywhere on the page. These listeners run in the capture phase, before Avalonia's own.
addEventListener("dragover", e => { if (e.dataTransfer?.types.includes("Files")) { e.preventDefault(); e.stopPropagation(); e.dataTransfer.dropEffect = "copy"; } }, true);
for (const type of ["dragenter", "dragleave"]) addEventListener(type, e => { if (e.dataTransfer?.types.includes("Files")) e.stopPropagation(); }, true);
addEventListener("drop", async e => {
    if (!e.dataTransfer?.types.includes("Files")) return;
    e.preventDefault(); e.stopPropagation();
    const items = [...e.dataTransfer.items].filter(i => i.kind === "file").map(i => ({ file: i.getAsFile(), handle: classic ? null : i.getAsFileSystemHandle?.() }));
    const shown = [...document.querySelectorAll('.kp-window[data-kind="window"]')].filter(el => el.style.display !== "none");
    // A drop outside all windows goes to the front window.
    const host = document.elementsFromPoint(e.clientX, e.clientY).map(el => el.closest(".kp-window")).find(el => shown.includes(el)) ?? shown.sort((a, b) => b.style.zIndex - a.style.zIndex)[0];
    const given = [];
    for (const { file, handle } of items) { const from = await handle?.catch(() => null); if (file && from?.kind !== "directory") given.push({ file, handle: from }); }
    if (!host) return;
    const inside = (n, size) => Math.min(size - 1, Math.max(1, n));
    const at = [inside(e.clientX - host.place.x, host.place.width), inside(e.clientY - host.place.y, host.place.height)];
    const paths = await takeIn(HOME + "/Documents", given);
    if (paths.length) call("KillerPDF", "OnDropped", +host.dataset.window, ...at, paths.join("\n"));
}, true);

/** Returns the PNG with its resolution added, in pixels per meter. */
function sized(png, perMeter) {
    const chunk = new Uint8Array(21), view = new DataView(chunk.buffer);
    view.setUint32(0, 9);
    chunk.set([0x70, 0x48, 0x59, 0x73], 4);   // pHYs
    view.setUint32(8, Math.round(perMeter)); view.setUint32(12, Math.round(perMeter)); chunk[16] = 1;
    let crc = ~0;
    for (const byte of chunk.subarray(4, 17)) { crc ^= byte; for (let bit = 0; bit < 8; bit++) crc = crc >>> 1 ^ (crc & 1 ? 0xEDB88320 : 0); }
    view.setUint32(17, ~crc >>> 0);
    const made = new Uint8Array(png.length + 21);
    made.set(png.subarray(0, 33)); made.set(chunk, 33); made.set(png.subarray(33), 54);   // insert after the header chunk
    return made;
}

// ---- Page functions ----
let unsaved = false, toastTimer = 0;
addEventListener("beforeunload", e => { if (unsaved) { e.preventDefault(); e.returnValue = ""; } });
export const page = {
    openLink(_, url) { if (/^(https?|mailto):/i.test(url)) open(url, "_blank", "noopener"); },
    /** The SHA-256 hash of the app's main assembly, from the list that its download was checked against. */
    hash() {
        const own = Object.values(runtime.getConfig().resources).flatMap(list => Array.isArray(list) ? list : []).find(file => file.name === "KillerPDF.wasm" || file.virtualPath === "KillerPDF.wasm");
        return own?.hash?.startsWith("sha256-") ? [...atob(own.hash.slice(7))].map(c => c.charCodeAt(0).toString(16).padStart(2, "0")).join("") : "";
    },
    hasCamera: () => !!navigator.mediaDevices?.getUserMedia,
    unsaved(_, on) { unsaved = on; },
    say(_, text) {
        const toast = document.getElementById("toast");
        toast.textContent = text;
        toast.classList.add("on");
        clearTimeout(toastTimer);
        toastTimer = setTimeout(() => toast.classList.remove("on"), Math.max(4000, text.length * 75));
    },
    ended() {
        keep();
        document.title = "KillerPDF";
        desk().innerHTML = '<div class="ended"><p>KillerPDF is closed.</p><button onclick="location.reload()">Open again</button></div>';
    },
    async pickColor() {
        if (!globalThis.EyeDropper) return "none";
        try { return (await new EyeDropper().open()).sRGBHex; } catch { return null; }
    },
    async print(_, path) {
        const url = URL.createObjectURL(new Blob([FS.readFile(path).slice()], { type: "application/pdf" }));
        document.getElementById("print")?.remove();
        const frame = Object.assign(document.createElement("iframe"), { id: "print", src: url });
        document.body.append(frame);
        // If the browser is set to download PDFs, the frame never loads and no error is raised.
        const shown = await Promise.race([new Promise(done => { frame.onload = () => done(true); }), new Promise(done => setTimeout(() => done(false), 20000))]);
        if (!shown) { frame.remove(); open(url, "_blank"); return; }
        // Firefox needs time to load the document into its built-in viewer.
        await new Promise(done => setTimeout(done, 300));
        try { frame.contentWindow.focus(); frame.contentWindow.print(); }
        catch { open(url, "_blank"); }
        setTimeout(() => URL.revokeObjectURL(url), 600000);
    },
    /** Captures pages with the camera until stopped, and stores each as a page of the scan. Returns an empty string on success. */
    async camera(_, folder, done, cancel, take) {
        let stream;
        try { stream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: "environment", width: { ideal: 3840 }, height: { ideal: 2160 } } }); }
        catch (e) { return e.message || e.name; }
        const box = document.createElement("div");
        box.className = "camera";
        box.innerHTML = "<video autoplay playsinline muted></video><div><button data-do=cancel></button><span>0</span><button data-do=take class=main></button><button data-do=done></button></div>";
        const [video, count] = [box.querySelector("video"), box.querySelector("span")], names = { done, cancel, take };
        for (const button of box.querySelectorAll("button")) button.textContent = names[button.dataset.do];
        video.srcObject = stream;
        document.body.append(box);
        const pages = [];
        const how = await new Promise(end => {
            box.onclick = e => {
                const does = e.target.dataset?.do;
                if (does !== "take") { if (does) end(does); return; }
                if (!video.videoWidth) return;   // no frame available yet
                const canvas = new OffscreenCanvas(video.videoWidth, video.videoHeight);
                canvas.getContext("2d").drawImage(video, 0, 0);
                // Camera images have no physical size, so the long side is set to that of A4. Encoding is asynchronous and may still be
                // running when the user clicks Done.
                pages.push(canvas.convertToBlob({ type: "image/png" }).then(blob => blob.arrayBuffer()).then(data => sized(new Uint8Array(data), Math.max(canvas.width, canvas.height) / 0.297)));
                count.textContent = pages.length;
            };
        });
        stream.getTracks().forEach(track => track.stop());
        box.remove();
        if (how === "cancel") return "canceled";
        FS.mkdirTree(folder);
        (await Promise.all(pages)).forEach((data, i) => FS.writeFile(`${folder}/page${String(i + 1).padStart(5, "0")}.png`, data));
        return "";
    },
};
matchMedia("(prefers-contrast: more)").addEventListener("change", e => call("KillerPDF", "OnContrast", e.matches));
export function started() {
    setTimeout(() => {
        const note = document.getElementById("note");
        if (note) note.innerHTML = 'This is taking longer than usual. <button onclick="location.reload()">Reload</button>';
    }, 60000);
}

// Detects an unresponsive app. The page keeps running when the app's threads stop, so the browser does not report it. Missed checks are
// counted instead of elapsed time, so that sleep is not reported as a failure.
function watch() {
    const bar = document.getElementById("stuck");
    let waiting = 0, ended = false, answered = false;   // nothing is reported before the first response
    setInterval(async () => {
        if (ended || document.querySelector(".ended")) { ended = true; bar.hidden = true; return; }
        if (waiting++) { if (waiting > 5) bar.hidden = !answered; return; }
        try { await call("KillerPDF", "OnAsked"); } catch { waiting = 0; bar.hidden = !answered; return; }
        waiting = 0; answered = true; bar.hidden = true;
    }, 5000);
}
