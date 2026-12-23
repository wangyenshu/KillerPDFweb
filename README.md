# KillerPDF for the web

An unofficial port of [KillerPDF](https://github.com/SteveTheKiller/KillerPDF) 2.0.1 to WebAssembly. It runs the desktop app's C# code and user interface in a browser tab, including the PDF engine, OCR and signing. Documents are processed locally and are not uploaded.

This port is not made or supported by the KillerPDF project.

- [Requirements](#requirements)
- [Run it locally](#run-it-locally)
- [Deployment](#deployment)
- [Data and network access](#data-and-network-access)
- [Differences from the desktop app](#differences-from-the-desktop-app)
- [Build from source](#build-from-source)
- [Project structure](#project-structure)
- [Troubleshooting](#troubleshooting)
- [License](#license)

## Requirements

A desktop browser of at least the following version:

| Browser | Minimum version | Tested |
| --- | --- | --- |
| Chrome, Edge | 119 | Chrome on Linux: most features |
| Firefox | 121 | Firefox 142 on Linux: typing, saving, protecting and signing |
| Safari | 17.4 | Not tested. The same features as in Firefox were tested in WebKit 26 on Linux. |

The page must be served over HTTPS or from `localhost`. It does not run in a frame on another site.

## Run it locally

The prebuilt app is a folder of static files. In that folder, run:

```sh
python3 serve.py
```

Then open <http://localhost:8080>. To use another port, run `python3 serve.py <port>`.

## Deployment

### Static web server

Copy the folder to the server. The app uses threads, which browsers allow only if the server sends these response headers:

```
Cross-Origin-Opener-Policy: same-origin
Cross-Origin-Embedder-Policy: require-corp
```

| Server | Configuration |
| --- | --- |
| Netlify, Cloudflare Pages | Included (`_headers`) |
| Apache | Included (`.htaccess`). Requires `mod_headers`. |
| GitHub Pages and other servers without custom headers | Included (`isolate.js`). A service worker adds the headers, and the page reloads once on the first visit. |
| Other servers | Add the two headers to the server configuration. |

The app works in a subfolder, because all paths are relative.

### GitHub Pages

The workflow `.github/workflows/web-pages.yml` builds the app and publishes it to the `gh-pages` branch. It runs on each push to `main` or `master`, and can be started manually from the Actions tab.

This folder is the root of the repository. A fork of KillerPDF is not needed, because `build.sh` downloads its source.

Setup:

1. Create an empty repository on GitHub and push this folder to it:

   ```sh
   cd Web
   git init -b main
   git add .
   git commit -m "Add KillerPDF for the web"
   git remote add origin https://github.com/<user>/<repository>.git
   git push -u origin main
   ```

2. Wait for the workflow to finish. The first run creates the `gh-pages` branch.
3. In **Settings > Pages**, select **Deploy from a branch**, `gh-pages`, `/ (root)`. The workflow does not have permission to change this setting. It is required only once.

Behavior:

- Each run replaces the branch with a single commit. A version is about 50 MB, so the history is not kept.
- An existing `CNAME` file is preserved.
- If `gh-pages` contains another site, the workflow stops without changing it. To overwrite the site, start the workflow manually and select **replace**.

### Opening files from a link

`?open=<address>` loads a file from the same server when the app starts, for example `https://example.com/pdf/?open=manual.pdf`. The parameter can be repeated.

## Data and network access

| Data | Location |
| --- | --- |
| Open documents | In memory, until the tab is closed |
| Settings, signatures, stamps, macros, OCR languages | In the browser's storage (IndexedDB), separately for each site address |

**Saving.** In Chrome and Edge, Save writes to the original file. In other browsers, each save is a download.

**Network.** Besides its own files, the app requests:

- fallback fonts, from the same server, when text contains characters that the app's own fonts do not cover
- OCR language data, from `raw.githubusercontent.com`, when a language is added
- the latest KillerPDF version number, from `api.github.com`, at startup. This check can be turned off in the settings.

## Differences from the desktop app

| Feature | In the browser |
| --- | --- |
| `.doc` and `.xls` files | Converted without Word, Excel or LibreOffice. Word 97 and Excel 97 or later are supported. Password-protected files and older formats are not. If the layout of a document cannot be read, only its text is converted and a message is shown. Charts and text boxes in sheets are omitted, as with `.xlsx`. |
| Signing | Requires a `.pfx` or `.p12` file. The system's certificate store and hardware tokens are not accessible. |
| Signature timestamps | Not available, because timestamp servers do not accept requests from web pages. |
| Scanning | Uses the camera instead of a scanner. |
| Fonts | Limited to the app's own fonts and those in `wwwroot/fonts`. Fonts installed on the computer are not available. |
| Color management | Monitor profiles are applied by the browser, not by the app. |
| Memory | Limited to 2 GB per tab. Very large scans may not open. |
| Updates | Installed by whoever hosts the app. |
| System integration | No system tray, startup entry, file associations, File Explorer preview, command line or watching of folders on the computer. |

## Build from source

`build.sh` downloads the KillerPDF source, builds the app and packs the site.

Prerequisites:

- Linux. On Windows, use WSL. Other systems have not been tested.
- Git and Python 3
- The .NET SDK 10.0.400 or a later 10.0.4xx version
- About 6 GB of free memory for a release build

```sh
./build.sh
python3 site/serve.py
```

| Command | Result |
| --- | --- |
| `./build.sh` | Release build. Takes about 20 minutes. |
| `./build.sh --dev` | Development build. Takes about 2 minutes, but pages render more slowly. |
| `./build.sh --fetch` | Only downloads the KillerPDF source. |

The finished site is in `site/` and is ready for deployment. The KillerPDF source and all intermediate files are in `build/`, which can be deleted at any time.

The script performs these steps:

1. Downloads KillerPDF at the commit set in `KILLERPDF_COMMIT` to `build/KillerPDF`.
2. Copies this folder into it as `Web`, because the projects refer to the KillerPDF source as their parent folder. Edit the files in this folder, not the copy.
3. Installs the .NET workload `wasm-tools` if it is missing.
4. Compiles the app with `dotnet publish`.
5. Runs `pack.py`, which compresses the files, adds the server configuration and removes user names from build paths.

### Native libraries

Tesseract, Leptonica and OpenJPEG are included as compiled libraries. To rebuild them, run `Native/build.sh`:

```sh
DOTNET_ROOT=<folder of the .NET SDK> bash Native/build.sh <working folder>
```

### Updating to a newer KillerPDF version

1. Set `KILLERPDF_COMMIT` in `build.sh` to the new commit and build. `web.py` modifies parts of the KillerPDF source during the build. If a passage it expects has changed, the build stops and names the file. Update the matching rule in `web.py`.
2. If the new version uses another version of Avalonia, update it in `KillerPDF.Web.csproj` and `Windowing/KillerPDF.Web.Windowing.csproj`. `Windowing/` uses internal Avalonia types and may need changes.
3. If KillerPDF's `global.json` specifies another SDK version, update `WASM_TOOLS` in `build.sh`.

## Project structure

KillerPDF's Linux build translates the Windows app's WPF source to Avalonia. This project uses the same translation and replaces the parts that depend on a desktop system. It does not modify any files of the desktop app.

| Path | Contents |
| --- | --- |
| `build.sh` | Build script. Downloads the KillerPDF source. |
| `KillerPDF.Web.csproj` | Main project |
| `web.py` | Changes to shared source files, applied during the build |
| `Start.cs` | Entry point |
| `Windowing/` | Window system for Avalonia in a web page. Each window, dialog, menu and tooltip has its own canvas. The app runs on its own thread, so modal dialogs can block. |
| `Platform/` | Browser implementations of file dialogs, downloads, printing, clipboard, camera, fallback fonts and `.doc`/`.xls` conversion |
| `Engine/` | The PDF engine, with replacements for .NET features that are not available in browsers: ciphers and certificates (Bouncy Castle), Brotli and Unicode compatibility normalization |
| `Native/` | Native libraries, their build script, the font preparation script and `locks.c` (see below) |
| `FilterFix/` | Build tool that patches assemblies (see below) |
| `wwwroot/` | Web page, page script, service worker and fallback fonts |
| `pack.py`, `serve.py` | Packaging script and local web server |
| `.github/` | GitHub Pages workflow |

### Workarounds for .NET defects

The build includes three workarounds for defects in .NET 10. When you update .NET, check whether they are still required.

| Workaround | Without it |
| --- | --- |
| `Native/locks.c` | The runtime can deadlock when a document is opened, because two locks are taken in inconsistent order. |
| `FilterFix/` | The app terminates when it opens a file that is not a valid PDF, because the ahead-of-time compiler corrupts an argument of methods with exception filters. |
| Target `PauseChecks` in `KillerPDF.Web.csproj` | The app can hang during garbage collection, because the ahead-of-time compiler omits safepoints. |

## Troubleshooting

| Problem | Solution |
| --- | --- |
| "This address can't run KillerPDF" | The page is not cross-origin isolated. Send the two headers listed under [Deployment](#static-web-server), and use HTTPS or `localhost`. Private windows can block the service worker that GitHub Pages depends on. |
| "… is damaged or from another version" | The browser's cache contains files from an earlier version, or a file is incomplete. Reload without the cache (Ctrl+Shift+R). If the message remains, upload the complete folder again. |
| "KillerPDF is not answering" | The app has not responded for about 30 seconds. Wait if it is processing a large document. Reloading discards unsaved changes. |
| Folders starting with `_` are missing on GitHub Pages | The `.nojekyll` file is missing from the branch. `pack.py` creates it, but some upload tools skip hidden files. |
| The build is killed or runs out of memory | A release build needs about 6 GB of free memory. Close other programs, add swap space, or use `./build.sh --dev`. |
| "A compatible .NET SDK was not found" | Install the .NET SDK version named in the message. |
| "web.py: … no longer has" or "no longer matches" | The desktop source has changed. See [Updating to a newer KillerPDF version](#updating-to-a-newer-killerpdf-version). |

## License

GPL-3.0-only, like KillerPDF. The PDF engine is licensed under MPL-2.0.

| Component | License |
| --- | --- |
| Avalonia, SkiaSharp, .NET, Bouncy Castle, BrotliSharpLib, DocSharp | MIT |
| [b2xtranslator](https://github.com/EvolutionJobs/b2xtranslator), on which DocSharp is based | BSD-3-Clause |
| Tesseract | Apache-2.0 |
| Leptonica, OpenJPEG | BSD-2-Clause |
| Fallback fonts | See `wwwroot/fonts/LICENSES.txt` |
| Punktype, the logo font | Licensed to the KillerPDF project only. See `THIRD-PARTY-NOTICES.txt`. |

The full license texts are in `LICENSE.txt` and `THIRD-PARTY-NOTICES.txt`.
