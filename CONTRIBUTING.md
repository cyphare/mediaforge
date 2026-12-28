# Contributing to MediaForge

Thank you for your interest in contributing to **MediaForge**!

## Development Philosophy

MediaForge intentionally compiles directly with the **built-in Windows `.NET Framework 4.8` C# compiler (`csc.exe` v4.0.30319)** so anyone on Windows 10 or 11 can build the standalone executable in seconds without installing Visual Studio, .NET SDKs, or third-party package managers.

### Important Language Rule: C# 5.0 Syntax Only
Because `csc.exe` v4.0.30319 implements **C# 5.0**, please avoid C# 6+ language features:
- Use `string.Format(...)` or `+` instead of `$"..."` string interpolation.
- Use explicit `if (x != null)` checks instead of `?.` or `??=`.
- Declare `out` variables before calling `TryParse(..., out x)`.
- Initialize default property values in constructors rather than auto-property initializers.
- Use classic `using (...) { ... }` blocks rather than `using var`.

## Building & Testing Locally

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

`build.ps1` compiles `MediaForge.exe` and runs the 7-part standalone verification suite (`MediaForge.exe --selftest <tempDir>`) covering offline FFmpeg extraction, GPU probing, pixel-level alpha routing, EXIF auto-rotation, target-size JPEG & 8-bit alpha PNG compression, lossless MKV remuxing, H.264/HEVC video target compression, subfolder mirroring, Total Batch Budget, Crash-Safe Resume, Sample Preview, and zero-leak FFmpeg cleanup.

## Pull Requests
1. Keep changes focused and well-scoped.
2. Ensure `powershell -ExecutionPolicy Bypass -File .\build.ps1` finishes with `ALL CHECKS PASSED!`.
3. Do not commit compiled binaries (`MediaForge.exe`, `build/`, `*.zip`) or personal paths.
