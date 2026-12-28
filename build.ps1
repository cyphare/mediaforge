param(
    [switch]$SkipVerify,
    [switch]$HeadlessCI
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$srcDir = Join-Path $root "src"
$buildDir = Join-Path $root "build"
$outExe = Join-Path $root "MediaForge.exe"
$icoPath = Join-Path $buildDir "app.ico"
$manifestPath = Join-Path $root "app.manifest"
$ffBundleZip = Join-Path $buildDir "ffmpeg_bundle.zip"

$fwDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$csc = Join-Path $fwDir "csc.exe"
if (-not (Test-Path $csc)) {
    throw "C# compiler not found at $csc"
}

if (-not (Test-Path $buildDir)) { New-Item -ItemType Directory -Path $buildDir -Force | Out-Null }

# 1. Provision compressed FFmpeg bundle (reuse local sibling cache if available, else download GPL build)
Write-Host "[1/4] Provisioning embedded FFmpeg bundle..."
if (-not (Test-Path $ffBundleZip)) {
    $scratchRoot = Split-Path -Parent $root
    $cachedZip = Join-Path $scratchRoot "local-pdf-converter\src\ffmpeg_bundle.zip"
    $cachedExe1 = Join-Path $scratchRoot "local-pdf-converter\tools\ffmpeg.exe"
    $cachedExe2 = Join-Path $scratchRoot "yt-playlist-music\tools\ffmpeg.exe"

    if (Test-Path $cachedZip) {
        Write-Host "  Reusing local compressed FFmpeg bundle from local-pdf-converter..."
        Copy-Item -Path $cachedZip -Destination $ffBundleZip -Force
    }
    elseif ((Test-Path $cachedExe1) -or (Test-Path $cachedExe2)) {
        $srcFf = if (Test-Path $cachedExe1) { $cachedExe1 } else { $cachedExe2 }
        Write-Host "  Compressing local ffmpeg.exe into build\ffmpeg_bundle.zip..."
        Add-Type -AssemblyName System.IO.Compression
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $fz = [System.IO.Compression.ZipFile]::Open($ffBundleZip, [System.IO.Compression.ZipArchiveMode]::Create)
        try {
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($fz, $srcFf, "ffmpeg.exe", [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        } finally {
            $fz.Dispose()
        }
    }
    else {
        Write-Host "  Downloading official FFmpeg win64 GPL build..."
        $tempZip = Join-Path $env:TEMP ("mediaforge_ff_" + [Guid]::NewGuid().ToString("N").Substring(0, 8) + ".zip")
        $tempExe = Join-Path $buildDir "ffmpeg.exe"
        try {
            & curl.exe -sSL --fail -o $tempZip "https://github.com/yt-dlp/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip"
            if ($LASTEXITCODE -ne 0) { throw "Failed to download FFmpeg archive" }
            Add-Type -AssemblyName System.IO.Compression
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            $archive = [System.IO.Compression.ZipFile]::OpenRead($tempZip)
            try {
                foreach ($e in $archive.Entries) {
                    if ($e.Name -ieq "ffmpeg.exe") {
                        [System.IO.Compression.ZipFileExtensions]::ExtractToFile($e, $tempExe, $true)
                        break
                    }
                }
            } finally {
                $archive.Dispose()
            }
            if (-not (Test-Path $tempExe)) { throw "ffmpeg.exe not found inside downloaded archive" }
            $fz = [System.IO.Compression.ZipFile]::Open($ffBundleZip, [System.IO.Compression.ZipArchiveMode]::Create)
            try {
                [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($fz, $tempExe, "ffmpeg.exe", [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
            } finally {
                $fz.Dispose()
            }
            Remove-Item -Path $tempExe -Force -ErrorAction SilentlyContinue
        } finally {
            if (Test-Path $tempZip) { Remove-Item -Path $tempZip -Force -ErrorAction SilentlyContinue }
        }
    }
}
Write-Host ("  Embedded FFmpeg archive: {0:N1} MB" -f ((Get-Item $ffBundleZip).Length / 1MB))

# 2. Generate app.ico and compile standalone MediaForge.exe
Write-Host "[2/4] Generating icon & compiling single-file MediaForge.exe..."
$iconGenExe = Join-Path $buildDir "IconGen.exe"
& $csc /nologo /optimize+ /target:exe /r:System.Drawing.dll /out:$iconGenExe (Join-Path $srcDir "IconGen.cs")
if ($LASTEXITCODE -ne 0) { throw "Failed to compile IconGen.cs" }
$iconPngPath = Join-Path $root "docs\assets\mediaforge-icon.png"
& $iconGenExe $icoPath $iconPngPath
if ($LASTEXITCODE -ne 0) { throw "Failed to generate app.ico" }
Remove-Item -Path $iconGenExe -Force -ErrorAction SilentlyContinue

$wpfDir = Join-Path $fwDir "WPF"
$refs = @(
    (Join-Path $wpfDir "PresentationFramework.dll"),
    (Join-Path $wpfDir "PresentationCore.dll"),
    (Join-Path $wpfDir "WindowsBase.dll"),
    (Join-Path $fwDir "System.Xaml.dll"),
    "System.dll",
    "System.Core.dll",
    "System.Drawing.dll",
    "System.Windows.Forms.dll",
    "Microsoft.VisualBasic.dll",
    (Join-Path $fwDir "System.IO.Compression.dll"),
    (Join-Path $fwDir "System.IO.Compression.FileSystem.dll")
)

$sources = @(
    "ThemeAndIcons.cs",
    "FfmpegRuntime.cs",
    "PngQuantEncoder.cs",
    "PhotoProcessor.cs",
    "VideoProcessor.cs",
    "BatchCoordinator.cs",
    "PreviewDialog.cs",
    "MainWindow.cs",
    "SelfTestRunner.cs",
    "Program.cs"
)

$cscArgs = @(
    "/nologo",
    "/optimize+",
    "/target:winexe",
    "/platform:anycpu",
    "/win32icon:$icoPath",
    "/win32manifest:$manifestPath",
    "/resource:$ffBundleZip,ffmpeg_bundle.zip",
    "/out:$outExe"
)
foreach ($r in $refs) {
    $cscArgs += "/r:$r"
}
foreach ($s in $sources) {
    $cscArgs += (Join-Path $srcDir $s)
}

# If an existing MediaForge.exe is currently open/running, move it aside cleanly (NTFS allows renaming a running EXE)
Get-ChildItem -Path $buildDir -Filter "MediaForge.prev_*.exe" -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
if (Test-Path $outExe) {
    $isLocked = $false
    try {
        $fs = [System.IO.File]::Open($outExe, [System.IO.FileMode]::Open, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
        $fs.Close()
    }
    catch {
        $isLocked = $true
    }
    if ($isLocked) {
        $prevExe = Join-Path $buildDir ("MediaForge.prev_" + [Guid]::NewGuid().ToString("N").Substring(0, 6) + ".exe")
        Write-Host "  Existing MediaForge.exe is currently open; renaming running binary aside to build\..."
        Move-Item -Path $outExe -Destination $prevExe -Force
    }
}

& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "Failed to compile MediaForge.exe (exit $LASTEXITCODE)" }

$exeInfo = Get-Item $outExe
Write-Host ("  Built: {0} ({1:N1} MB, self-contained single-file EXE)" -f $exeInfo.FullName, ($exeInfo.Length / 1MB))

if ($SkipVerify) { exit 0 }

# 3. Standalone Single-File Portability + End-to-End 7-Part Automated Self-Test
Write-Host "[3/4] Running standalone single-file extraction & end-to-end verification suite..."
$testDir = Join-Path $env:TEMP ("MediaForge_Verify_" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
$standaloneDir = Join-Path $testDir "standalone"
$isolatedToolsDir = Join-Path $testDir "isolated_tools"
New-Item -ItemType Directory -Path $standaloneDir,$isolatedToolsDir -Force | Out-Null

$ffBefore = @(Get-Process -Name "ffmpeg" -ErrorAction SilentlyContinue).Count

try {
    $standaloneExe = Join-Path $standaloneDir "MediaForge.exe"
    Copy-Item -Path $outExe -Destination $standaloneExe -Force

    $prevEnv = $env:MEDIAFORGE_TOOLS_DIR
    $env:MEDIAFORGE_TOOLS_DIR = $isolatedToolsDir
    try {
        $p = Start-Process -FilePath $standaloneExe -ArgumentList @("--selftest", $testDir) -Wait -PassThru
    } finally {
        $env:MEDIAFORGE_TOOLS_DIR = $prevEnv
    }

    if (-not (Test-Path (Join-Path $isolatedToolsDir "ffmpeg.exe"))) {
        throw "Standalone MediaForge.exe did not self-extract embedded ffmpeg.exe!"
    }
    Write-Host "  PASS Standalone self-extraction verified (offline single-file EXE)"

    $reportPath = Join-Path $testDir "selftest-report.txt"
    if (Test-Path $reportPath) {
        Get-Content -Path $reportPath -Encoding UTF8 | ForEach-Object { Write-Host "  $_" }
    }
    if ($p.ExitCode -ne 0) {
        throw "Self-test suite failed with exit code $($p.ExitCode)"
    }

    # 4. GUI Launch Smoke Test & Zero-Orphan FFmpeg Check
    if ($HeadlessCI) {
        Write-Host "[4/4] Skipping interactive GUI window title check (-HeadlessCI mode)"
    }
    else {
        Write-Host "[4/4] Running GUI launch smoke test & zero-leak check..."
        $guiProc = Start-Process -FilePath $outExe -PassThru
        $titleSeen = ""
        for ($i = 0; $i -lt 35; $i++) {
            Start-Sleep -Milliseconds 150
            if ($guiProc.HasExited) {
                throw "MediaForge.exe exited unexpectedly on GUI launch (exit $($guiProc.ExitCode))"
            }
            $guiProc.Refresh()
            if (-not [string]::IsNullOrEmpty($guiProc.MainWindowTitle)) {
                $titleSeen = $guiProc.MainWindowTitle
                break
            }
        }
        if ($titleSeen -notlike "*MediaForge*") {
            $guiProc | Stop-Process -Force -ErrorAction SilentlyContinue
            throw "GUI window title did not appear. Saw: '$titleSeen'"
        }
        Write-Host ("  PASS GUI window opened cleanly: '{0}'" -f $titleSeen)
        $null = $guiProc.CloseMainWindow()
        if (-not $guiProc.WaitForExit(3500)) {
            $guiProc | Stop-Process -Force -ErrorAction SilentlyContinue
        }
    }

    Start-Sleep -Milliseconds 400
    $ffAfter = @(Get-Process -Name "ffmpeg" -ErrorAction SilentlyContinue).Count
    if ($ffAfter -gt $ffBefore) {
        throw "Detected orphaned background ffmpeg.exe processes ($ffBefore -> $ffAfter)"
    }
    Write-Host "  PASS Zero orphaned ffmpeg.exe processes"
    Write-Host "ALL CHECKS PASSED!"
}
finally {
    if (Test-Path $testDir) {
        Remove-Item -Path $testDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
