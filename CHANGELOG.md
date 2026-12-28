# Changelog

All notable changes to **MediaForge** are documented in this file.

## [1.0.1] - 2026-12-28

### Fixed
- **Strict Zero File-Size Inflation Guarantee (All Modes & Formats):**
  - Added pure-C# lossless metadata strippers for JPEG (`StripJpegMetadataLossless` removing `APP1`/`APP12`/`APP13`/`COM` without re-encoding pixels) and PNG (`StripPngMetadataLossless` removing `eXIf`/`tEXt`/`zTXt`/`iTXt`/`tIME`), plus lossless FFmpeg `-c copy -map_metadata -1` metadata stripping for already-optimal `.mp4` files.
  - Pre-compressed images (such as WhatsApp JPEGs) and compact videos run under **Smart Visual Quality (High / Q88 / CRF 20)** with **Strip EXIF & GPS metadata** enabled now preserve or shrink file size instead of re-encoding larger.
  - Enforced `outputBytes <= originalBytes` across cross-format photo conversions (e.g., tight `.webp` → `.jpg`) and re-encoded videos across every compression mode.
- **Laptop Resolution `WorkArea` Window Fitting:** Clamped `MainWindow` (`1180 × 680`) and `PreviewDialog` (`900 × 600`) inside `SystemParameters.WorkArea` with visible top/left margins and `SourceInitialized` bounds clamping so the title bar never starts off-screen on `1366 × 768` (`1366 × 728` work area) or smaller displays and stays effortlessly draggable.
- **Automated Verification (`8/8`):** Added Test 8 in `--selftest` covering WhatsApp-style Q70 JPEG lossless EXIF stripping, tight WebP → JPG, compact MP4/WebM zero-inflation checks, and WorkArea window bounds validation.

## [1.0.0] - 2026-12-28

### Added
- **Smart Pixel-Level Transparency Photo Routing:** Decodes JPG, PNG, WebP, HEIC/HEIF, AVIF, JXL, BMP, TIFF, GIF, ICO, TGA, PSD, and SVG into 32-bit BGRA pixels; converts opaque images (including 100%-opaque RGBA exports and optional near-opaque alpha noise `α ≥ 253`) into `.jpg`, and preserves genuine transparency as `.png`.
- **Built-in Pure-C# 8-Bit Alpha PNG Quantizer (`PngQuantEncoder`):** Writes standards-compliant indexed PNGs (`IHDR` + `PLTE` + full 8-bit `tRNS` + adaptive filtered zlib `IDAT` + `IEND`) with Sierra-Lite error diffusion and premultiplied-alpha Bicubic resizing so transparent logos and soft drop shadows compress cleanly without dark edge halos.
- **Universal Batch Video → MP4 Engine:** Converts MKV, MOV, AVI, WebM, WMV, FLV, TS, MTS, M2TS, M4V, 3GP, MPG, OGV, VOB, MP4, and animated GIFs into fast-start `.mp4` (`H.264` or `H.265/HEVC` with `-tag:v hvc1`).
- **Runtime GPU Encoder Probing & Instant Lossless Remux:** Dynamically verifies working NVIDIA NVENC, Intel QuickSync (`h264_qsv` / `hevc_qsv`), AMD AMF, and Media Foundation encoders at startup with automatic per-file CPU (`libx264`/`libx265`) fallback, plus instant lossless stream-copy remuxing (`-c:v copy`) when inputs already carry compatible H.264/HEVC streams under target size.
- **4 Compression Target Modes:** Target Percentage (`10%–95%`), Per-File Max Size (separate Photo KB/MB and Video MB/GB limits with auto-skip for already-optimal files), Total Batch Budget (proportional allocation with rolling slack recycling), and Smart Visual Quality.
- **High-Throughput Virtualized Queue & Workflow Controls:** Virtualized 10,000+ item drag-and-drop `ListView`, parallel multi-core photo & concurrent video workers, live per-video progress and ETA, instant Pause/Resume via `NtSuspendProcess`/`NtResumeProcess`, Crash-Safe Resume (`.mediaforge-resume.tsv`), EXIF auto-rotation, original timestamp preservation, optional EXIF/GPS stripping, Max Resolution limiters, Sample Before/After Preview dialog, and 3 output modes (mirrored subfolder tree, next to originals, or safe Recycle Bin replacement).
- **Single-File Portable Packaging & Automated Verification:** Self-extracting embedded FFmpeg archive, zero external runtime dependencies on Windows 10/11, and a 7-part headless `--selftest` suite verified automatically during builds and CI.
