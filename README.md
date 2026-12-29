<div align="center">
  <img src="docs/assets/mediaforge-icon.png" alt="MediaForge Icon" width="96" height="96" />
  <h1>MediaForge</h1>
  <p><strong>A single-file, hardware-accelerated batch photo &amp; video converter + smart target-size compressor for Windows &amp; Android — 100% offline.</strong></p>

  <p>
    <a href="https://github.com/cyphare/mediaforge/releases/latest">
      <img src="https://img.shields.io/github/v/release/cyphare/mediaforge?style=flat-square&color=3b82f6&label=Release" alt="Latest Release" />
    </a>
    <a href="https://github.com/cyphare/mediaforge/actions/workflows/build.yml">
      <img src="https://img.shields.io/github/actions/workflow/status/cyphare/mediaforge/build.yml?style=flat-square&label=Build" alt="Build Status" />
    </a>
    <img src="https://img.shields.io/badge/Platform-Windows%20%7C%20Android-2563eb?style=flat-square" alt="Platform" />
    <img src="https://img.shields.io/badge/Privacy-100%25%20Offline-10b981?style=flat-square" alt="100% Offline" />
    <a href="LICENSE">
      <img src="https://img.shields.io/badge/License-GPLv3-64748b?style=flat-square" alt="GPLv3 License" />
    </a>
  </p>

  <p>
    <a href="#download"><strong>Download (.exe &amp; .apk)</strong></a> &nbsp;&middot;&nbsp;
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

**MediaForge** ships as both a **single portable Windows `.exe`** and a **zero-`INTERNET` Android `.apk`**, bundling a custom **8-bit Alpha PNG Quantizer**, **GPU hardware video encoding** (QuickSync / NVENC / AMF on Windows; `MediaCodec` + EGL Surface on Android), and **offline FFmpeg** — with zero installers, accounts, ads, or cloud uploads.

| Capability | MediaForge (Windows & Android) | Online Compressors | Generic Converters |
| :--- | :---: | :---: | :---: |
| **Scale & Offline Privacy** | **10,000+ local files, zero `INTERNET` on Android** | File caps & cloud uploads | Often freezes on huge folders |
| **Pixel-Level Alpha Routing** | **Opaque → JPG, Real Alpha → PNG** | Manual format picking | Checks headers only (leaves opaque PNGs bloated) |
| **Transparent PNG Target Size** | **Built-in 8-bit `tRNS` PNG quantizer** | Paid / rate-limited | Usually breaks semi-transparent edges |
| **Video GPU Acceleration + Remux** | **Hardware GPU + instant lossless `-c:v copy`** | Slow cloud queues | Manual preset tuning per file |
| **Total Batch Size Budget** | **Fit entire folder tree into X MB / GB** | Not supported | Not supported |
| **Zero-Inflation Guarantee** | **Lossless EXIF/PNG/MP4 strip — never inflates** | Can re-compress larger | Often inflates pre-compressed JPGs |
| **Crash-Safe Resume & Pause** | **Instant Pause/Resume + background Android service** | Lost on tab refresh | Restart from scratch |

---

## Download

Grab the latest pre-built binaries from [**GitHub Releases**](https://github.com/cyphare/mediaforge/releases/latest):

| Platform | File | Size | Notes |
| :--- | :--- | :---: | :--- |
| **Windows (x64)** | [**`MediaForge.exe`**](https://github.com/cyphare/mediaforge/releases/latest/download/MediaForge.exe) | ~65.5 MB | Single self-contained Windows 10/11 executable with portable FFmpeg embedded inside. Zero setup required. |
| **Android (Recommended — Modern Phones)** | [**`MediaForge-arm64.apk`**](https://github.com/cyphare/mediaforge/releases/latest/download/MediaForge-arm64.apk) | ~45.3 MB | Slim 64-bit ARM (`arm64-v8a`) APK for Android 8.0+ (API 26+). Hybrid GPU `MediaCodec` + offline FFmpeg. **Zero `INTERNET` permission.** |
| **Android (Universal — All ABIs)** | [**`MediaForge-universal.apk`**](https://github.com/cyphare/mediaforge/releases/latest/download/MediaForge-universal.apk) | ~144.2 MB | Universal APK covering `arm64-v8a`, `armeabi-v7a`, `x86_64`, and `x86` (older 32-bit devices & emulators). |
| **Checksums** | [**`SHA256SUMS.txt`**](https://github.com/cyphare/mediaforge/releases/latest/download/SHA256SUMS.txt) | — | SHA-256 verification checksums for every release binary. |

> **Windows SmartScreen / Android Sideload Note:** Because these are unsigned/self-signed open-source portable binaries, Windows SmartScreen or Android's installer may prompt on first install. Verify hashes against `SHA256SUMS.txt` or build from source yourself in minutes.

---

## Features

### 1. Pixel-Accurate Photo Conversion (`Opaque → JPG`, `Alpha → PNG`)
- **True Pixel Alpha Scanning** — Decodes `JPG`, `PNG`, `WebP`, `HEIC/HEIF`, `AVIF`, `JPEG-XL (.jxl)`, `BMP`, `TIFF`, `GIF`, `ICO`, `TGA`, `PSD`, and `SVG` to 32-bit BGRA/ARGB and scans actual pixel alpha values rather than trusting headers.
- **Smart Noise Cleanup** — Exported 32-bit RGBA PNG/WebP files with 100% opaque pixels (plus an optional `α ≥ 253` tolerance for tiny invisible export noise) convert cleanly into compact `.jpg` files.
- **TinyPNG-Grade 8-Bit Alpha PNG Compression** — Genuine transparent cutouts, icons, and soft drop shadows stay `.png` and compress via a custom Median-Cut RGBA quantizer (`PLTE` + full 256-entry 8-bit `tRNS` + adaptive PNG scanline filtering) and premultiplied-alpha resizing—shrinking files by 70–95% without dark edge halos.
- **Zero-Inflation Lossless Metadata Stripping** — Strips EXIF/GPS/XMP/IPTC chunks from already-compact JPEGs, PNGs, and MP4s losslessly without re-encoding pixels, guaranteeing pre-compressed files (like WhatsApp photos) never grow larger.

### 2. Universal GPU-Accelerated Video Conversion (`→ MP4`)
- **All Major Containers** — Converts `MKV`, `MOV`, `AVI`, `WebM`, `WMV`, `FLV`, `TS`, `MTS`, `M2TS`, `M4V`, `3GP`, `MPG`, `OGV`, `VOB`, `MP4`, and animated `GIF` into fast-start `.mp4` (`-movflags +faststart`).
- **Hardware GPU Acceleration** —
  - **Windows:** Runtime-probes NVIDIA NVENC, Intel QuickSync (`h264_qsv` / `hevc_qsv`), AMD AMF, and Media Foundation with automatic per-file CPU (`libx264` / `libx265`) fallback.
  - **Android:** Uses native hardware **`MediaCodec` + EGL 1.4 / OpenGL ES 2.0 `SurfaceTexture`** GPU transcoding (zero CPU pixel copies) with seamless offline FFmpeg fallback for legacy `.avi`/`.flv`/`.wmv` containers.
- **Instant Lossless Remux** — When an input `.mkv`, `.mov`, or `.ts` already contains a compatible H.264/HEVC stream within your resolution and target size limits, MediaForge remuxes (`-c:v copy`) in milliseconds with zero quality loss.
- **H.264 & H.265 (HEVC)** — Choose universal H.264 or 50%-smaller H.265/HEVC (tagged `-tag:v hvc1` for native Windows/Apple/Android playback), with content-adaptive BPP resolution scaling and overshoot correction.

### 3. Compression Modes {#compression-modes}
- **Target Percentage (`10%–95%`)** — Compresses each photo and video toward a chosen percentage of its original file size.
- **Per-File Max Size** — Independent limits for **Photos (`KB`/`MB`)** and **Videos (`MB`/`GB`)**, automatically skipping re-encoding for files already in the target format and under the cap.
- **Total Batch Budget** — Fit thousands of mixed photos and videos into a single target total size (e.g. `500 MB` or `2 GB`) using proportional byte budgets with dynamic rolling slack redistribution across workers.
- **Smart Visual Quality** — Perceptual presets (`Visually Lossless`, `Balanced`, `Compact`) with no strict byte cap.

### 4. Android-Specific Power Features
- **Zero `INTERNET` Permission Enforced at OS Level** — `android/app/src/main/AndroidManifest.xml` strips `INTERNET` and `ACCESS_NETWORK_STATE` (`tools:node="remove"`), verified automatically via `aapt2 dump permissions` in CI.
- **Flexible Input & Output** — Add from **Gallery Multi-Select**, **Files**, **Entire Folder Trees** (fast `DocumentsContract` cursor scanning mirroring nested subfolders), or **Share directly to MediaForge** from WhatsApp, Telegram, or Gallery. Outputs publish to `Pictures/MediaForge` & `Movies/MediaForge` (visible immediately in Gallery), `Download/MediaForge`, or any custom SAF folder, with one-tap **Share Results**.
- **Foreground Service with Notification Controls** — Large batches keep running reliably with the screen off or while switching apps, featuring live progress, **Pause/Resume**, and **Cancel** buttons right in the notification shade.
- **Pinch-to-Zoom Sample Preview** — Compare Before vs. After quality and checkerboard alpha preservation on 1 sample file before processing thousands.

---

## Architecture

```mermaid
flowchart LR
    subgraph Input["Input & Discovery (Windows & Android)"]
        DROP["Drag & Drop / Gallery / SAF Folder Tree / Share Sheet"]
        SCAN["Recursive Scanner + Relative Subfolder Mapping"]
        BUDGET["Target & Rolling Budget Allocator + Crash-Safe Resume"]
    end

    subgraph Engines["Parallel Processing Engines"]
        PHOTO["Photo Engine (OOM-Safe Decode + EXIF Auto-Rotate)"]
        SCAN_A["32-bit Pixel Alpha Scan"]
        JPG["JPEG Binary-Search + Lossless EXIF Strip"]
        PNGQ["8-Bit Alpha PNG Quantizer (PLTE + tRNS)"]
        VIDEO["Video Engine (Hybrid Probe + BPP Scaler)"]
        REMUX["Instant Lossless Remux (-c:v copy)"]
        GPU["GPU Encode (QSV/NVENC/AMF or Android MediaCodec+EGL)<br/>+ Offline FFmpeg Fallback"]
    end

    subgraph Output["Safe Output Publish"]
        OUT["Mirrored Folder Tree / Gallery MediaStore /<br/>Recycle Bin Replace (Windows) + Timestamps"]
    end

    DROP --> SCAN --> BUDGET
    BUDGET --> PHOTO --> SCAN_A
    SCAN_A -->|"Opaque"| JPG --> OUT
    SCAN_A -->|"Transparent"| PNGQ --> OUT
    BUDGET --> VIDEO
    VIDEO -->|"Eligible H.264/HEVC"| REMUX --> OUT
    VIDEO -->|"Transcode / Compress"| GPU --> OUT
```

### Repository Layout

| Path | Responsibility |
| :--- | :--- |
| [`src/`](src/) & [`build.ps1`](build.ps1) | Windows Dark Studio WPF app (C# 5.0 compiled via built-in `.NET Framework 4.8` `csc.exe`, zero SDK required) + 8-part `--selftest` suite |
| [`android/`](android/) | Native Android Kotlin + Jetpack Compose app (`minSdk = 26`, `targetSdk = 34`, zero `INTERNET` permission) with Hybrid `MediaCodec` + EGL GPU transcoder, pure-Kotlin `PngQuantEncoder`, `BatchForegroundService`, and JVM unit tests |
| [`.github/workflows/build.yml`](.github/workflows/build.yml) | Dual-platform CI running Windows 8-part `--selftest` on `windows-latest` and Android JVM tests + `arm64-v8a` APK + `aapt2` zero-`INTERNET` audit on `ubuntu-latest` |

---

## Building from Source

### Windows (`MediaForge.exe`)
No Visual Studio or .NET SDK installation is required — Windows 10 and 11 include `.NET Framework 4.8` (`csc.exe`) out of the box.

```powershell
git clone https://github.com/cyphare/mediaforge.git
cd mediaforge
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

### Android (`MediaForge-arm64.apk` / `MediaForge-universal.apk`)
Requires JDK 17 and Android SDK Platform 34:

```bash
cd android
# Run pure-JVM unit tests (alpha scan, 8-bit PNG quantizer CRC/zlib, lossless strippers, budget math)
./gradlew :app:testDebugUnitTest

# Build slim 64-bit ARM APK (recommended for modern phones)
./gradlew -PabiFilter=arm64-v8a :app:assembleRelease

# Build universal APK (all ABIs)
./gradlew :app:assembleRelease
```

---

## Contributing & Third-Party Notices

- Contributions are welcome — see [CONTRIBUTING.md](CONTRIBUTING.md).
- See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for attributions regarding bundled FFmpeg builds and AndroidX libraries.

## License

Distributed under the [GNU General Public License v3.0](LICENSE). Copyright © 2026 Arnold ([@cyphare](https://github.com/cyphare)).
