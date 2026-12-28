<div align="center">
  <img src="docs/assets/mediaforge-icon.png" alt="MediaForge Icon" width="96" height="96" />
  <h1>MediaForge</h1>
  <p><strong>A single-file, hardware-accelerated Windows batch photo &amp; video converter + smart target-size compressor — 100% offline.</strong></p>

  <p>
    <a href="https://github.com/cyphare/mediaforge/releases/latest">
      <img src="https://img.shields.io/github/v/release/cyphare/mediaforge?style=flat-square&color=3b82f6&label=Release" alt="Latest Release" />
    </a>
    <a href="https://github.com/cyphare/mediaforge/actions/workflows/build.yml">
      <img src="https://img.shields.io/github/actions/workflow/status/cyphare/mediaforge/build.yml?style=flat-square&label=Build" alt="Build Status" />
    </a>
    <img src="https://img.shields.io/badge/Platform-Windows%2010%20%7C%2011%20x64-2563eb?style=flat-square" alt="Platform" />
    <img src="https://img.shields.io/badge/Privacy-100%25%20Offline-10b981?style=flat-square" alt="100% Offline" />
    <a href="LICENSE">
      <img src="https://img.shields.io/badge/License-GPLv3-64748b?style=flat-square" alt="GPLv3 License" />
    </a>
  </p>

  <p>
    <a href="https://github.com/cyphare/mediaforge/releases/latest"><strong>Download Portable .exe</strong></a> &nbsp;&middot;&nbsp;
    <a href="#features">Features</a> &nbsp;&middot;&nbsp;
    <a href="#compression-modes">Compression Modes</a> &nbsp;&middot;&nbsp;
    <a href="#architecture">Architecture</a> &nbsp;&middot;&nbsp;
    <a href="#building-from-source">Build from Source</a>
  </p>
</div>

---

<p align="center">
  <img src="docs/screenshots/studio-main.png" alt="MediaForge Dark Studio Main Window" width="860" />
</p>

<p align="center">
  <em>Dark Studio UI — virtualized 10,000+ file queue, live GPU status badge, pixel-level JPG/PNG routing, target size modes, and real-time space savings.</em>
</p>

<p align="center">
  <img src="docs/screenshots/sample-preview.png" alt="MediaForge Before and After Sample Preview" width="760" />
</p>

<p align="center">
  <em>Before / After Sample Preview — verify visual quality, checkerboard transparency preservation, and projected total batch size before processing thousands of files.</em>
</p>

---

## Why MediaForge?

Converting and shrinking thousands of mixed photos and videos normally forces you to juggle separate tools, pay per-file web subscriptions, or manually separate transparent PNGs from opaque exports.

**MediaForge** bundles a complete high-throughput photo & video pipeline—including a custom **pure-C# 8-bit Alpha PNG Quantizer** and **embedded portable FFmpeg**—into a **single standalone `.exe`** that runs 100% locally on Windows 10 and 11 with zero installers, accounts, or uploads.

| Capability | MediaForge | Online Compressors | Generic Desktop Converters |
| :--- | :---: | :---: | :---: |
| **Scale & Privacy** | **10,000+ local files, zero uploads** | File caps & cloud uploads | Often freezes UI on huge folders |
| **Pixel-Level Alpha Routing** | **Opaque → JPG, Real Alpha → PNG** | Manual format picking | Checks headers only (leaves opaque PNGs bloated) |
| **Transparent PNG Target Size** | **Built-in 8-bit `tRNS` PNG quantizer** | Paid / rate-limited | Usually breaks semi-transparent edges |
| **Video GPU Acceleration + Remux** | **Auto NVENC / QSV / AMF + instant `-c:v copy`** | Slow cloud queues | Manual preset tuning per file |
| **Total Batch Size Budget** | **Fit entire folder tree into X MB / GB** | Not supported | Not supported |
| **Crash-Safe Resume & Pause** | **Instant `NtSuspendProcess` + resume log** | Lost on tab refresh | Restart from scratch |

---

## Download

Grab the latest standalone executable from [**GitHub Releases (`v1.0.0`)**](https://github.com/cyphare/mediaforge/releases/latest):

| File | Notes |
| :--- | :--- |
| [**`MediaForge.exe`**](https://github.com/cyphare/mediaforge/releases/latest/download/MediaForge.exe) | Single self-contained Windows 10/11 x64 executable (~65.5 MB, portable FFmpeg embedded inside — unpacks offline on first launch). |
| [**`SHA256SUMS.txt`**](https://github.com/cyphare/mediaforge/releases/latest/download/SHA256SUMS.txt) | SHA-256 verification checksum for `MediaForge.exe`. |

> **Windows SmartScreen Note:** Because `MediaForge.exe` is an unsigned open-source portable binary, Windows Defender SmartScreen may show a warning on first launch. Click **More info → Run anyway**, verify against `SHA256SUMS.txt`, or compile it yourself from source in seconds with `build.ps1`.

---

## Features

### 1. Pixel-Accurate Photo Conversion (`Opaque → JPG`, `Alpha → PNG`)
- **True Pixel Alpha Scanning** — Decodes `JPG`, `PNG`, `WebP`, `HEIC/HEIF`, `AVIF`, `JPEG-XL (.jxl)`, `BMP`, `TIFF`, `GIF`, `ICO`, `TGA`, `PSD`, and `SVG` to 32-bit BGRA and scans actual pixel alpha values rather than trusting headers.
- **Smart Noise Cleanup** — Exported 32-bit RGBA PNG/WebP files with 100% opaque pixels (plus an optional `α ≥ 253` tolerance for tiny invisible export noise) convert cleanly into compact `.jpg` files.
- **TinyPNG-Grade 8-Bit Alpha PNG Compression** — Genuine transparent cutouts, icons, and soft drop shadows stay `.png` and compress via a custom pure-C# Median-Cut RGBA quantizer (`PLTE` + full 256-entry 8-bit `tRNS` + adaptive PNG scanline filtering) and premultiplied-alpha Bicubic resizing—shrinking files by 70–95% without dark edge halos.
- **EXIF Orientation & Metadata** — Automatically applies EXIF orientation (`0x0112`, values 1–8) so rotated camera photos export upright, preserves original `Date Created` / `Date Modified` timestamps, and lets you toggle EXIF/GPS stripping.

### 2. Universal GPU-Accelerated Video Conversion (`→ MP4`)
- **All Major Containers** — Converts `MKV`, `MOV`, `AVI`, `WebM`, `WMV`, `FLV`, `TS`, `MTS`, `M2TS`, `M4V`, `3GP`, `MPG`, `OGV`, `VOB`, `MP4`, and animated `GIF` into fast-start `.mp4` (`-movflags +faststart`).
- **Runtime-Verified Hardware Encoding** — Probes actual hardware encoders on your GPU at startup (**NVIDIA NVENC**, **Intel QuickSync QSV**, **AMD AMF**, **Media Foundation**) and automatically falls back per-file to CPU (`libx264` / `libx265`) if an unusual stream needs software decoding/encoding.
- **Instant Lossless Remux** — When an input `.mkv`, `.mov`, or `.ts` already contains a compatible H.264/HEVC stream within your resolution and target size limits, MediaForge remuxes (`-c:v copy`) in milliseconds with zero quality loss.
- **H.264 & H.265 (HEVC)** — Choose universal H.264 or 50%-smaller H.265/HEVC (tagged `-tag:v hvc1` for native Windows/Apple playback), with content-adaptive BPP resolution scaling, anti-inflation caps, and automatic overshoot correction.

### 3. Compression Modes {#compression-modes}
- **Target Percentage (`10%–95%`)** — Compresses each photo and video toward a chosen percentage of its original file size.
- **Per-File Max Size** — Independent limits for **Photos (`KB`/`MB`)** and **Videos (`MB`/`GB`)**, automatically skipping re-encoding for files already in the target format and under the cap.
- **Total Batch Budget** — Fit thousands of mixed photos and videos into a single target total size (e.g. `500 MB` or `2 GB`) using proportional byte budgets with dynamic rolling slack redistribution across workers.
- **Smart Visual Quality** — Perceptual presets (`Visually Lossless`, `Balanced`, `Compact`) with no strict byte cap.

### 4. Built for Thousands of Files
- **Virtualized 10,000+ Item Queue** — Smoothly drag-and-drop entire nested folder trees with instant tab filtering (`All`, `Photos`, `Videos`, `Done`, `Skipped`, `Failed`) and live search.
- **3 Safe Output Modes** — Mirror nested subfolders into a separate output folder *(default, originals untouched)*, save next to originals, or atomically verify and replace originals via the **Windows Recycle Bin**.
- **Instant Pause / Resume & Crash-Safe Resume** — Suspends and resumes running `ffmpeg.exe` processes cleanly mid-encode (`NtSuspendProcess`/`NtResumeProcess`), and logs finished files to `.mediaforge-resume.tsv` so interrupted runs skip completed files instantaneously.
- **Sample Before / After Preview** — Test your exact settings on one selected photo or video into `%TEMP%` with side-by-side comparison and projected batch size/ETA before running the full queue.

---

## Architecture

```mermaid
flowchart LR
    subgraph Input["Input & Discovery"]
        DROP["Drag & Drop / Folder Tree<br/>(10,000+ Mixed Media)"]
        SCAN["BatchCoordinator.ScanInputs<br/>(Recursive + Relative Paths)"]
        BUDGET["Target & Rolling Budget<br/>Allocator + Resume Journal"]
    end

    subgraph Engines["Parallel Processing Engines"]
        PHOTO["PhotoProcessor<br/>(WIC/GDI+ Fast Path + FFmpeg Fallback)"]
        SCAN_A["32-bit BGRA Pixel Alpha Scan<br/>+ EXIF Auto-Rotate"]
        JPG["JPEG Binary-Search +<br/>Adaptive Downscale"]
        PNGQ["PngQuantEncoder<br/>(Pure C# PLTE + 8-bit tRNS)"]
        VIDEO["VideoProcessor<br/>(Stream Probe + BPP Scaler)"]
        REMUX["Instant Lossless Remux<br/>(-c:v copy)"]
        GPU["GPU Encode (NVENC/QSV/AMF)<br/>+ CPU Fallback + Overshoot Fix"]
    end

    subgraph Output["Safe Atomic Commit"]
        OUT["Mirrored Tree / Next to Originals /<br/>Recycle Bin Replace + Timestamps"]
    end

    DROP --> SCAN --> BUDGET
    BUDGET --> PHOTO --> SCAN_A
    SCAN_A -->|"Opaque"| JPG --> OUT
    SCAN_A -->|"Transparent"| PNGQ --> OUT
    BUDGET --> VIDEO
    VIDEO -->|"Eligible H.264/HEVC"| REMUX --> OUT
    VIDEO -->|"Transcode / Compress"| GPU --> OUT
```

### Source Layout

| File | Responsibility |
| :--- | :--- |
| [`src/Program.cs`](src/Program.cs) | `[STAThread]` entry point, `--selftest` and `--capture-docs` CLI switches, WPF Dark Studio bootstrap, clean child-process shutdown |
| [`src/MainWindow.cs`](src/MainWindow.cs) | Virtualized `ListView` queue, drag-and-drop scanner, sidebar controls, live progress/savings/ETA bar, Pause/Resume/Cancel |
| [`src/PreviewDialog.cs`](src/PreviewDialog.cs) | Side-by-side Before/After comparison window with checkerboard transparency canvas and batch size/time extrapolation |
| [`src/BatchCoordinator.cs`](src/BatchCoordinator.cs) | Recursive folder mirroring, collision-safe path reservation, rolling Total Batch Budget tracker, `.mediaforge-resume.tsv` journal, Recycle Bin commit |
| [`src/PhotoProcessor.cs`](src/PhotoProcessor.cs) | Universal photo decoding (GDI+ fast path + FFmpeg stdout pipe fallback), EXIF orientation/metadata control, pixel alpha scan, target-size JPEG & PNG compression |
| [`src/PngQuantEncoder.cs`](src/PngQuantEncoder.cs) | Pure-C# 4D RGBA Median-Cut quantizer, Sierra-Lite dithering, RFC 1950 zlib + Adler32 + CRC32 indexed PNG writer (`PLTE` + full 8-bit `tRNS`), premultiplied-alpha resizer |
| [`src/VideoProcessor.cs`](src/VideoProcessor.cs) | FFmpeg stream prober, lossless remux detector, portrait-aware resolution cap, content-adaptive BPP scaling, GPU/CPU encoding, live `time=` progress, overshoot correction |
| [`src/FfmpegRuntime.cs`](src/FfmpegRuntime.cs) | Atomic self-extraction of embedded `ffmpeg_bundle.zip`, runtime GPU encoder probing, `NtSuspendProcess`/`NtResumeProcess`, zero-leak process registry |
| [`src/ThemeAndIcons.cs`](src/ThemeAndIcons.cs) | Dark Studio WPF control templates and crisp vector `Canvas` icon factory |
| [`src/SelfTestRunner.cs`](src/SelfTestRunner.cs) | 7-part end-to-end automated integration test suite (`--selftest`) |
| [`src/IconGen.cs`](src/IconGen.cs) & [`build.ps1`](build.ps1) | Multi-resolution icon generator, FFmpeg bundle packer, `.NET Framework 4.8` `csc.exe` single-file build & verification pipeline |

---

## Building from Source

No Visual Studio or .NET SDK installation is required — Windows 10 and 11 include `.NET Framework 4.8` (`csc.exe`) and WPF assemblies out of the box.

```powershell
git clone https://github.com/cyphare/mediaforge.git
cd mediaforge
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

`build.ps1` downloads the official portable Windows x64 FFmpeg GPL build (or reuses a local sibling cache), embeds it into **`MediaForge.exe`**, and runs the full 7-part automated verification suite + GUI launch smoke test.

### Running the Built-in Automated Self-Test Manually

```powershell
$p = Start-Process -FilePath ".\MediaForge.exe" -ArgumentList @("--selftest", "$env:TEMP\mediaforge_test") -Wait -PassThru
Get-Content "$env:TEMP\mediaforge_test\selftest-report.txt"
Write-Host "ExitCode=$($p.ExitCode)"
```

---

## Contributing & Third-Party Notices

- Contributions are welcome — see [CONTRIBUTING.md](CONTRIBUTING.md) (notably, keep source compatible with built-in C# 5.0 `csc.exe`).
- See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for attributions regarding bundled FFmpeg builds.

## License

Distributed under the [GNU General Public License v3.0](LICENSE). Copyright © 2026 Arnold ([@cyphare](https://github.com/cyphare)).
