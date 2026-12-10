# QuickLook.Plugin.LiveText

A third-party **Live Text** plugin for [QuickLook](https://github.com/QL-Win/QuickLook): images and PDFs become selectable, copyable text the moment they open — with zero visual change.

**[中文](README.md) | [English](README_EN.md)**

![Drag-selecting text in a QuickLook preview and copying it from the context menu](image/demo.png)

*Preview and select right away: drag over the text → right-click "Copy Text" (or `Ctrl+C`) → pasted as a reflowed paragraph or a table.*

## What problem it solves

When you preview an image or a PDF, the text on screen is normally read-only. With this plugin, text inside images and PDFs behaves like a web page: drag to select, `Ctrl+C` to copy — matching Windows 11 Photos "Scan text", WeChat image text extraction, and macOS Live Text:

- **Images**: OneOCR by default (the engine built into the Windows 11 Snipping Tool — zero downloads, no network); falls back to WinOCR (Windows.Media.Ocr) automatically when unavailable
- **PDF**: fully taken over — files with a text layer are read directly through pdfium (exact, no recognition errors); scanned pages go through OCR page by page
- `IViewer.Priority = int.MaxValue` outranks the built-in `ImageViewer` / `PDFViewer`; both original plugins remain in place as fallbacks if this plugin fails to load

## Requirements

- Windows 10/11 **x64** + QuickLook **4.5**
- **Why x64 is mandatory**: both native dependencies shipped in the release exist only in x64 — pdfium (PDF rendering and text layer) and OneOCR (a component of the system Snipping Tool, x64 only); the packaging script explicitly strips the x86/arm64 native libraries. The host runs as a 64-bit process on 64-bit Windows, so the plugin itself stays AnyCPU.
- The OneOCR component comes from the system app "Snipping Tool (ScreenSketch)" and is copied automatically by the plugin (see below); when it is missing, WinOCR takes over transparently and text selection still works.

## Installation

### Option 1: preview the .qlplugin with the spacebar (recommended)

1. Download **`QuickLook.Plugin.LiveText-<version>.qlplugin`** from Releases (current v1.0.2; ~25 MB / 122 files):
   - GitHub: <https://github.com/Likang1988/QuickLook.Plugin.LiveText/releases>
   - Gitea (LAN): <http://192.168.31.2:30000/likang/QuickLook.Plugin.LiveText/releases>
2. **Select** the file in Explorer and press **Space** to preview it in QuickLook → click **Install**;
3. **Quit QuickLook completely (tray icon → Exit) and start it again** — the plugin takes effect.

The plugin lands in the host's "user plugin directory", which depends on the host layout:

| Host layout | Install path |
|---|---|
| Portable | `<QuickLook dir>\UserData\QuickLook.Plugin\QuickLook.Plugin.LiveText\` |
| Store / new cargo install | `%APPDATA%\pooi.moe\QuickLook\QuickLook.Plugin\QuickLook.Plugin.LiveText\` |
| Legacy non-portable install | `%LOCALAPPDATA%\QuickLook\QuickLook.Plugin\QuickLook.Plugin.LiveText\` |

### Option 2: build from source

Clone the repository and follow the build commands in the [Development appendix](#development-appendix), or in one line: `./scripts/pack-plugin.ps1 -Configuration Release -Install -Restart`.

### Temporarily disabling (no uninstall needed)

```powershell
./scripts/plugin-toggle.ps1 -Name LiveText -Disable -Restart   # disable and restart the host
./scripts/plugin-toggle.ps1 -Status                            # list enable/disable state
./scripts/plugin-toggle.ps1 -Name LiveText -Enable             # re-enable
```

How it works: the script renames `QuickLook.Plugin.LiveText.dll` to `.dll.off`, so it no longer matches the host scan pattern `QuickLook.Plugin.*.dll`. The script targets `D:\PortableApps\QuickLook` by default; use `-QuickLookDir <path>` for other layouts, and if you skip `-Restart`, quit QuickLook from the tray and start it again.

## How to use

### Images

1. Press Space to preview an image; recognition **starts automatically** once shown (`LiveTextAuto` is on by default — no button to click);
2. A light badge in the top-left shows "Recognizing…" → "N regions · engine · elapsed time", fades out after a few seconds, and reappears when you hover the top-left corner; you can start selecting before recognition finishes — regions pop in as they arrive;
3. **Drag on text = character-level selection; drag on blank area = pan the image**; double-click selects a word, triple-click selects the whole line;
4. `Ctrl+A` select all, `Ctrl+C` copy (the badge confirms "Copied N characters"), `Esc` clears the selection; the right-click menu offers Copy text / Select all / Clear selection / Turn off text recognition (the low-frequency toggle sits at the bottom);
5. After zooming or panning, region boxes and the selection are remapped automatically — the selection never gets lost; the toolbar is hidden by default and fades in when the mouse moves over it.

### PDF

- **Paging**: mouse wheel, `PageUp`/`PageDown`, `←`/`→`, `Home`/`End`;
- **Thumbnail rail** on the left: click a thumbnail to jump; **single-page PDFs hide the rail automatically**, giving all width to the page;
- **Zoom**: `Ctrl+wheel` or `+`/`-`; the page opens fitted whole (contain) inside the content area;
- Hovering the top-right reveals the toolbar: rotate counter-clockwise/clockwise, **Copy current page as image** (2× resolution, no UI elements), **Save current page as PNG**;
- Top-left badge: "Page N/M · text layer/OneOCR/WinOCR · N regions" (same shared control as image previews: dark-on-light, auto-fade, hover to re-show);
- Text-layer PDFs read character boxes directly via pdfium `FPDFText_GetCharBox`, accurate to the character; scanned pages are rendered at 144 DPI and then OCR'd.

### Copy keeps the layout

- **Table to TSV**: when the selection spans multiple rows and columns it is laid out as TSV (columns separated by `\t`, rows by newline) — paste into Excel / WPS and cells land in place; a single-cell title row above the table is kept, missing cells are padded with empty fields; two-column prose is never misread as a table;
- **Paragraph reflow**: visual lines from OCR/PDF are merged back into real paragraphs (using paragraph spacing, sentence-final punctuation, first-line indents, numbered bullets), so pasting into Word needs no manual line fixes;
- Both copy paths (`Ctrl+C` / right-click "Copy text") auto-detect whether to use the table or the paragraph format — nothing to choose.

### Recognition quality (measured on the same machine, same samples; 12 ground-truth lines per page)

| Sample | Windows OCR (legacy) | **OneOCR (default)** | PaddleOCR (experimental) |
|---|---|---|---|
| 1920×1080 Chinese | 7/12 | **12/12** | 12/12 |
| 800×450 (9px small text) | 0/12 | 9/12 | 11/12 |
| Dark-background terminal | 8/12 | **12/12** | 12/12 |
| 4000px long screenshot | 11/12 | **12/12** | 12/12 |
| Mixed Chinese/English | 10/12 | **12/12** | 12/12 |
| Total | 36/60 | **57/60** | 59/60 |
| Time per image | 0.1–0.4s | **0.17–0.38s** | 0.6–2.3s |

OneOCR shares its lineage with the Windows 11 Photos "Scan text" feature (`oneocr.dll` + `oneocr.onemodel` + `onnxruntime.dll`); on first use it is copied from the Snipping Tool package into `%LOCALAPPDATA%\QuickLook\LiveText\oneocr` (~110 MB, no network; deleting it self-heals).
Research: [docs/live-text-research.md](docs/live-text-research.md). Benchmarks: [docs/ocr-bench-results.md](docs/ocr-bench-results.md).

## UI language

- **Follows the system UI language**: Chinese systems show Chinese, everything else shows English (same `CultureInfo.CurrentUICulture` logic as the QuickLook host).
- Force it: set the environment variable `QUICKLOOK_LIVETEXT_LANG=zh` or `en`, then restart QuickLook.
- **UI language ≠ OCR language**: what language the buttons and menus are in has no effect on what text gets recognized. The recognition language is controlled by the `LiveTextOcrLanguages` setting (default `auto`, driven by content) — see the next section.

## Settings

All keys live in namespace `QuickLook.Plugin.ImageViewer.LiveText` (the QuickLook host settings store); edit them manually as needed:

| Key | Default | Description |
|---|---|---|
| `LiveTextAuto` | `true` | Recognize automatically on open |
| `LiveTextOcrEngine` | `oneocr` | `oneocr` or `winocr` |
| `LiveTextOcrQuality` | `1` | 0=Fast / 1=Balanced / 2=Best |
| `LiveTextOcrLanguages` | `auto` | **OCR language**: `auto`, or a comma-separated priority list such as `zh-Hans,en` |
| `LiveTextOcrMultilingual` | `true` | Under `auto`, CJK and Latin recognizers vote and merge (mixed-language text) |
| `LiveTextMinConfidence` | `0.45` | Line confidence threshold (OneOCR uses word averages) |
| `LiveTextMaxImageSize` | `2600` | Long-edge cap (px) before recognition |
| `LiveTextEnableCache` | `true` | OCR result cache (LRU 5) |
| `LiveTextDim` | `false` | Dim the background after recognition (zero-change look by default) |
| `LiveTextOcrMultiPass` | `true` | Union of preprocessed passes (grayscale + binarize + invert) to recall small text and low contrast |
| `LiveTextOcrBinarize` | `false` | OTSU binarization — enable only for severe low-contrast scans |
| `LiveTextOcrContrast` | `true` | Contrast-stretch preprocessing |
| `LiveTextOcrAutoInvert` | `true` | Auto-invert dark backgrounds before recognition |
| `LiveTextOcrTiling` | `true` | Tile very large images for recognition |
| `LiveTextMinTextHeight` | `24` | Target glyph height (px); smaller text may be upscaled and re-recognized |

## FAQ

**Q: The preview crashes, or falls back to the file-info page?**
The usual cause is a **duplicate of the plugin assembly inside a scan root**: leftover `QuickLook.Plugin.LiveText.bak-*` / `QuickLook.Plugin.ImageViewer.bak-*` backup directories, or a nested `QuickLook.Plugin` subtree within the plugin folder — the same assembly loaded from two paths makes WPF throw resource errors. Move every `.bak-*` outside the scan roots (`QuickLook\_plugin-backups\` is the convention; `pack-plugin.ps1` migrates them automatically). If PDFs report "pdfium cannot open", check that `pdfium.dll` shipped with the plugin.

**Q: Installed, but I see no text-selection at all?**
Check in order: ① was it disabled by `plugin-toggle`, leaving a `.dll.off` behind (`-Status` to inspect, `-Enable` to restore)? ② leftover old `QuickLook.Plugin.ImageViewer` directory — two copies of the same assembly conflict; keep exactly one. ③ did you only close the preview window? After renaming or replacing files you must **quit QuickLook from the tray and start it again**. ④ hover the top-left to re-show the badge and read the failure reason: if it reports missing OneOCR components, confirm the Snipping Tool is installed, or accept the automatic WinOCR fallback.

**Q: The badge says "N regions recognized, but all filtered out by the confidence threshold"?**
Lower `LiveTextMinConfidence` (default 0.45) to 0.3–0.2; or raise `LiveTextOcrQuality` to 2 (Best) for higher raw confidence.

**Q: Wrong recognition language / English sentences split apart?**
Recognition language is a separate concern from UI language: edit `LiveTextOcrLanguages` (default `auto` follows content; pin it to a priority list like `zh-Hans,en`). Mixed Chinese/English relies on `LiveTextOcrMultilingual` (on by default; switch it off if it over-triggers). To change only the button/menu language, see "UI language".

**Q: Why is the PDF window this size? How do I make the page fit fully?**
On open, the window is requested from the host based on **first-page aspect ratio + thumbnail rail width**, capped at 80% of the work area of the monitor under the cursor — which is why whole-page fitting (contain) truly fills the content area with no top/bottom letterboxing; rotation and `Ctrl+wheel` adjust at any time.

**Q: The preview window is too big / overflows on a secondary monitor?**
Fixed: window sizing now uses the work area of the **monitor under the cursor** (`TargetWorkArea`) instead of the primary screen, so a smaller secondary display no longer overflows. If you still hit this, upgrade to 1.0.2 first.

## Known limitations

- **OneOCR is an unpublished internal interface** of the Snipping Tool; future revisions of that tool may break it → the plugin falls back to WinOCR at runtime. Component discovery relies on the store registration info (under default WindowsApps ACLs a normal user cannot enumerate the directory, only read files by full path).
- 9px-class small text: OneOCR trails PaddleOCR (measured 9/12 vs 11/12 on the same machine and samples; PaddleOCR is an experimental path and is not shipped).
- OCR quality on scanned pages is bound by the source scan (contrast, skew, noise); try `LiveTextOcrBinarize` / `LiveTextOcrMultiPass`.
- Package size ~25 MB / 122 files: includes the x64 pdfium (BSD-3-Clause) and Magick.NET native libraries; x86/arm64 stripped.
- Character boundaries inside a Latin word are interpolated proportionally within the word box; CJK is word-per-character, so selection is exact.
- Animated images (GIF/APNG etc.) skip auto-recognition; password-protected PDFs are not supported yet.
- `FPDFText_GetRect` always fails in this pdfium build, so the text layer uses `FPDFText_GetCharBox` (noted in the code).
- PDF pages are rendered at a fixed 144 DPI and then scaled; extreme zoom shows some softness (raise the DPI if needed).

## Development appendix

### Repository and structure

- Solution: `QuickLook.Plugin.LiveText.sln`; the repository was originally named `QuickLook.Plugin.ImageViewer-with-LiveText` and renamed alongside the plugin (the old GitHub URL redirects); the assembly and root namespace remain `QuickLook.Plugin.ImageViewer` (as does the settings namespace).
- Entry point `Plugin.cs`: `CanHandle` = the image extension table plus a `%PDF` magic-byte check on the file header; `Priority = int.MaxValue` takes over both images and PDFs.

```
├── Plugin.cs                              # entry: takeover decision and priority
├── ImagePanel.* / ImagePanel.LiveText.cs  # image preview and recognition orchestration (cache/remap/badge)
├── PdfLiveTextPanel.xaml(.cs)             # PDF panel: paging/thumbnail rail/rotation/page fitting/page-image copy
├── TargetWorkArea.cs                      # work area of the cursor monitor (multi-monitor window fitting)
├── LiveText/
│   ├── OneOcrNative.cs / OneOcrEngine.cs  # OneOCR P/Invoke (undocumented ABI)
│   ├── WindowsOcrEngine.cs                # WinOCR fallback
│   ├── OcrEngineFactory.cs / OcrOptions.cs / OcrImagePreprocessor.cs
│   ├── TextRegion.cs / TextSelectionManager.cs / TableText.cs  # selection and table TSV
│   ├── LiveTextOverlay.xaml(.cs)          # transparent overlay: hit-testing/highlight/context menu/keys
│   ├── StatusBadge.xaml(.cs)              # badge shared by image and PDF previews
│   ├── LiveTextSettings.cs / Localization.cs
│   └── Pdf/ PdfiumNative.cs / PdfDocumentModel.cs  # pdfium rendering + text layer
├── AnimatedImage/ Webview/                # image decoding and lottie/svg/svga (inherited from ImageViewer)
├── scripts/                               # deploy/pack/publish scripts (UTF-8 BOM + CRLF)
├── tools/                                 # dev smoke/bench console tools (table below)
└── docs/                                  # research and benchmark records
```

### Build commands

```powershell
./scripts/update-deps.ps1        # fetch QuickLook.Common and HtmlViewer into deps/
./scripts/fetch-pdfium.ps1       # obtain pdfium.dll (~30 MB, not committed; prefers a copy from your local QuickLook)
dotnet build QuickLook.Plugin.LiveText.sln -c Release
./scripts/pack-plugin.ps1 -Configuration Release -Install -Restart   # assemble and install into the local QuickLook
./scripts/pack-qlplugin.ps1 -Version 1.0.2                           # release artifact: dist\QuickLook.Plugin.LiveText-1.0.2.qlplugin
```

- `pack-plugin.ps1` performs a **build-freshness check**: if any source is newer than the DLL it fails loudly (no silent deployment of stale builds); `-AllowStale` overrides once you have verified;
- `pack-qlplugin.ps1`: a `.qlplugin` is just a ZIP (host `PluginInstaller` contract) — the root must contain `QuickLook.Plugin.Metadata.config` (Namespace starting with `QuickLook.Plugin.`) with plugin files flat at the root; the release package keeps x64 native libraries only.

### Publishing (publish-release.ps1)

```powershell
$env:GHTOK=<github token>; $env:GTOK=<gitea token>
./scripts/publish-release.ps1 -Version 1.0.3                  # publish to both GitHub and Gitea
./scripts/publish-release.ps1 -Version 1.0.2 -Targets github  # top up one side only
```

Creates a release for tag `v<version>` on both ends and uploads the `.qlplugin` asset; `-Targets both|github|gitea` allows topping up a single side. Pitfalls baked into the script: PS 5.1 `Invoke-RestMethod` encodes Chinese bodies with the ANSI code page (convert to UTF-8 bytes before sending); Gitea requires PATCH to modify a release (POST to `/releases/{id}` returns 405) and its create endpoint also mangles non-ASCII bodies (PATCH again after creation); Windows curl does not understand the MSYS `/tmp` (temp files go to `%TEMP%`); `dist/` is gitignored, so cross-machine top-ups download the asset from the other side (byte-comparable).

### Dev tools (tools/)

| Tool | Purpose |
|---|---|
| `dispatch-test` | Replicates the host PluginManager sort/CanHandle — "which plugin takes this file?" |
| `panel-smoke` | Headless WPF smoke for the PDF panel: paging, rotation (plus copying the current page to verify regions rotate with it) |
| `pdf-probe` | PDF probe: page rendering, text-layer dump, OCR verification, wrapping an image into a scanned-PDF |
| `image-smoke` | Image-preview smoke through Init/Prepare/View with auto-recognition; reads badge and region counts
| `locator-test` | OneOCR locator smoke: enumerate the ScreenSketch package via WinRT PackageManager, verify the three-file cache |
| `copy-check` | Reflection-loads the plugin to validate copy output (table/paragraph unified-entry regression) |
| `ocr-bench` | Recognition bench: same sample set across modes (source of docs/ocr-bench-results.md) |
| `oneocr-spike` / `ocr-spike` | OneOCR ABI spike / PaddleOCR (experimental) spike |
| `ocr-table` / `table-fmt` / `para-test` | End-to-end table TSV, table-detection case set, paragraph reflow |
| `plugin-load-test` | Image-plugin dll load/instantiation smoke |

### Script pitfalls (must read)

- Deployment/packaging scripts under `scripts/` must stay **UTF-8 (with BOM) + CRLF**: Windows PowerShell 5.1 parses BOM-less scripts using the system ANSI code page (GBK on this machine), turning Chinese messages and exception text into mojibake — do not let an editor rename or resave strip the BOM;
- Backups must never sit inside a plugin scan root (same assembly from two paths → WPF resource errors and preview crashes); keep them in `QuickLook\_plugin-backups\`;
- The plugin stays AnyCPU: the 64-bit host JITs to x64, so OneOCR/pdfium load in-process.

## Acknowledgements

- [QuickLook](https://github.com/QL-Win/QuickLook) — host and plugin framework
- [pdfium](https://pdfium.googlesource.com/pdfium/) / [pdfium-binaries](https://github.com/bblanchon/pdfium-binaries) — PDF rendering (BSD-3-Clause)
- [Magick.NET](https://github.com/dlemstra/Magick.NET) — image processing
- [Coxxs/sp-oneocr](https://github.com/Coxxs/sp-oneocr), [AuroraWright/oneocr](https://github.com/AuroraWright/oneocr) — OneOCR ABI reverse-engineering references

## License

[GNU General Public License v3.0](LICENSE). The bundled pdfium is BSD-3-Clause.
