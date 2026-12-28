using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace MediaForge
{
    public sealed class GpuCapabilities
    {
        public string BestH264HwEncoder { get; set; }
        public string BestH264HwLabel { get; set; }
        public string BestHevcHwEncoder { get; set; }
        public string BestHevcHwLabel { get; set; }
        public List<string> AvailableH264Encoders { get; private set; }
        public List<string> AvailableHevcEncoders { get; private set; }
        public bool HasAnyHardwareEncoder { get; set; }
        public string FriendlySummary { get; set; }

        public GpuCapabilities()
        {
            AvailableH264Encoders = new List<string>();
            AvailableHevcEncoders = new List<string>();
            FriendlySummary = "CPU Multi-Core (x264 / x265)";
        }
    }

    public sealed class FfmpegRunResult
    {
        public int ExitCode { get; set; }
        public string StderrText { get; set; }
        public bool WasCancelled { get; set; }
    }

    public static class FfmpegRuntime
    {
        private const string BundleResourceName = "ffmpeg_bundle.zip";
        private static readonly object _extractLock = new object();
        private static readonly object _probeLock = new object();
        private static readonly object _procLock = new object();
        private static readonly HashSet<Process> _activeProcesses = new HashSet<Process>();
        private static string _cachedFfmpegPath;
        private static GpuCapabilities _cachedCapabilities;
        private static volatile bool _isSuspended;

        [DllImport("ntdll.dll", PreserveSig = false)]
        private static extern void NtSuspendProcess(IntPtr processHandle);

        [DllImport("ntdll.dll", PreserveSig = false)]
        private static extern void NtResumeProcess(IntPtr processHandle);

        public static string GetManagedToolsDir()
        {
            string overrideDir = Environment.GetEnvironmentVariable("MEDIAFORGE_TOOLS_DIR");
            if (!string.IsNullOrWhiteSpace(overrideDir))
            {
                return overrideDir.Trim();
            }
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, "MediaForge", "tools");
        }

        public static string EnsureFfmpegPath()
        {
            string envOverride = Environment.GetEnvironmentVariable("MEDIAFORGE_TOOLS_DIR");
            if (string.IsNullOrWhiteSpace(envOverride) && !string.IsNullOrEmpty(_cachedFfmpegPath) && File.Exists(_cachedFfmpegPath))
            {
                return _cachedFfmpegPath;
            }

            lock (_extractLock)
            {
                string managedDir = GetManagedToolsDir();
                string managedExe = Path.Combine(managedDir, "ffmpeg.exe");

                if (File.Exists(managedExe) && new FileInfo(managedExe).Length > 1024 * 1024)
                {
                    if (string.IsNullOrWhiteSpace(envOverride)) _cachedFfmpegPath = managedExe;
                    return managedExe;
                }

                // Try extracting embedded ffmpeg_bundle.zip first (proves 100% single-file portability)
                string extracted = ExtractEmbeddedFfmpeg(managedDir);
                if (!string.IsNullOrEmpty(extracted) && File.Exists(extracted))
                {
                    if (string.IsNullOrWhiteSpace(envOverride)) _cachedFfmpegPath = extracted;
                    return extracted;
                }

                // Only if running from an unbundled dev build without MEDIAFORGE_TOOLS_DIR override, check local fallback
                if (string.IsNullOrWhiteSpace(envOverride))
                {
                    string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                    string[] candidates = new string[]
                    {
                        Path.Combine(baseDir, "tools", "ffmpeg.exe"),
                        Path.Combine(baseDir, "ffmpeg.exe")
                    };
                    for (int i = 0; i < candidates.Length; i++)
                    {
                        if (File.Exists(candidates[i]))
                        {
                            _cachedFfmpegPath = candidates[i];
                            return candidates[i];
                        }
                    }
                }

                throw new FileNotFoundException("Embedded FFmpeg binary could not be extracted to " + managedExe);
            }
        }

        private static string ExtractEmbeddedFfmpeg(string targetDir)
        {
            string destPath = Path.Combine(targetDir, "ffmpeg.exe");
            using (Stream resStream = Assembly.GetExecutingAssembly().GetManifestResourceStream(BundleResourceName))
            {
                if (resStream == null) return null;
                if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);

                using (ZipArchive archive = new ZipArchive(resStream, ZipArchiveMode.Read, false))
                {
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        if (string.Equals(entry.Name, "ffmpeg.exe", StringComparison.OrdinalIgnoreCase))
                        {
                            string partPath = destPath + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".part";
                            try
                            {
                                using (Stream input = entry.Open())
                                using (FileStream output = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None))
                                {
                                    byte[] buf = new byte[131072];
                                    int read;
                                    while ((read = input.Read(buf, 0, buf.Length)) > 0)
                                    {
                                        output.Write(buf, 0, read);
                                    }
                                    output.Flush(true);
                                }
                                if (!File.Exists(destPath))
                                {
                                    File.Move(partPath, destPath);
                                }
                            }
                            finally
                            {
                                if (File.Exists(partPath))
                                {
                                    try { File.Delete(partPath); } catch { }
                                }
                            }
                            return File.Exists(destPath) ? destPath : null;
                        }
                    }
                }
            }
            return null;
        }

        public static GpuCapabilities ProbeCapabilities()
        {
            if (_cachedCapabilities != null) return _cachedCapabilities;

            lock (_probeLock)
            {
                if (_cachedCapabilities != null) return _cachedCapabilities;

                GpuCapabilities caps = new GpuCapabilities();
                string ffmpeg = EnsureFfmpegPath();

                string[,] h264Candidates = new string[,]
                {
                    { "h264_nvenc", "NVIDIA NVENC" },
                    { "h264_qsv", "Intel QuickSync (QSV)" },
                    { "h264_amf", "AMD AMF" },
                    { "h264_mf", "Windows Media Foundation GPU" }
                };

                for (int i = 0; i < h264Candidates.GetLength(0); i++)
                {
                    string enc = h264Candidates[i, 0];
                    string label = h264Candidates[i, 1];
                    if (TestEncoderWorks(ffmpeg, enc))
                    {
                        caps.AvailableH264Encoders.Add(enc);
                        if (string.IsNullOrEmpty(caps.BestH264HwEncoder))
                        {
                            caps.BestH264HwEncoder = enc;
                            caps.BestH264HwLabel = label;
                            caps.HasAnyHardwareEncoder = true;
                        }
                    }
                }
                caps.AvailableH264Encoders.Add("libx264");

                string[,] hevcCandidates = new string[,]
                {
                    { "hevc_nvenc", "NVIDIA NVENC HEVC" },
                    { "hevc_qsv", "Intel QuickSync HEVC (QSV)" },
                    { "hevc_amf", "AMD AMF HEVC" }
                };

                for (int i = 0; i < hevcCandidates.GetLength(0); i++)
                {
                    string enc = hevcCandidates[i, 0];
                    string label = hevcCandidates[i, 1];
                    if (TestEncoderWorks(ffmpeg, enc))
                    {
                        caps.AvailableHevcEncoders.Add(enc);
                        if (string.IsNullOrEmpty(caps.BestHevcHwEncoder))
                        {
                            caps.BestHevcHwEncoder = enc;
                            caps.BestHevcHwLabel = label;
                            caps.HasAnyHardwareEncoder = true;
                        }
                    }
                }
                caps.AvailableHevcEncoders.Add("libx265");

                if (!string.IsNullOrEmpty(caps.BestH264HwLabel))
                {
                    caps.FriendlySummary = "GPU Ready: " + caps.BestH264HwLabel;
                }
                else
                {
                    caps.FriendlySummary = "CPU Multi-Core (libx264 / libx265)";
                }

                _cachedCapabilities = caps;
                return caps;
            }
        }

        private static bool TestEncoderWorks(string ffmpegPath, string encoderName)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = ffmpegPath;
                psi.Arguments = string.Format(
                    "-hide_banner -loglevel error -f lavfi -i \"color=c=black:s=256x256:d=0.1:r=15\" -pix_fmt yuv420p -c:v {0} -f null -",
                    encoderName);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardError = true;
                psi.RedirectStandardOutput = true;

                using (Process p = Process.Start(psi))
                {
                    if (p == null) return false;
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(5000))
                    {
                        try { p.Kill(); } catch { }
                        return false;
                    }
                    return p.ExitCode == 0;
                }
            }
            catch
            {
                return false;
            }
        }

        public static FfmpegRunResult RunFfmpeg(string arguments, Action<string> onStderrLine, CancellationToken ct, int timeoutMs)
        {
            string ffmpegPath = EnsureFfmpegPath();
            FfmpegRunResult result = new FfmpegRunResult();
            StringBuilder stderrBuilder = new StringBuilder();
            object sbLock = new object();

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = ffmpegPath;
            psi.Arguments = arguments;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardError = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardInput = true;

            Process proc = null;
            CancellationTokenRegistration cancelReg = default(CancellationTokenRegistration);
            try
            {
                proc = new Process();
                proc.StartInfo = psi;
                proc.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { };
                proc.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data == null) return;
                    lock (sbLock)
                    {
                        if (stderrBuilder.Length < 12000)
                        {
                            stderrBuilder.AppendLine(e.Data);
                        }
                    }
                    if (onStderrLine != null)
                    {
                        try { onStderrLine(e.Data); } catch { }
                    }
                };

                proc.Start();
                RegisterProcess(proc);
                try { proc.StandardInput.Close(); } catch { }

                if (ct.CanBeCanceled)
                {
                    cancelReg = ct.Register(delegate
                    {
                        SafeKill(proc);
                    });
                }

                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                bool exited;
                if (timeoutMs > 0)
                {
                    exited = proc.WaitForExit(timeoutMs);
                    if (!exited)
                    {
                        SafeKill(proc);
                        result.ExitCode = -1;
                        result.StderrText = "FFmpeg timed out.";
                        return result;
                    }
                    proc.WaitForExit(); // flush async readers
                }
                else
                {
                    proc.WaitForExit();
                }

                result.WasCancelled = ct.IsCancellationRequested;
                result.ExitCode = result.WasCancelled ? -2 : proc.ExitCode;
                lock (sbLock)
                {
                    result.StderrText = stderrBuilder.ToString();
                }
                return result;
            }
            finally
            {
                try { cancelReg.Dispose(); } catch { }
                if (proc != null)
                {
                    UnregisterProcess(proc);
                    try { proc.Dispose(); } catch { }
                }
            }
        }

        public static byte[] RunFfmpegCaptureStdoutBytes(string arguments, CancellationToken ct, out string stderrOut)
        {
            string ffmpegPath = EnsureFfmpegPath();
            StringBuilder stderrBuilder = new StringBuilder();
            object sbLock = new object();

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = ffmpegPath;
            psi.Arguments = arguments;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardError = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardInput = true;

            Process proc = null;
            CancellationTokenRegistration cancelReg = default(CancellationTokenRegistration);
            try
            {
                proc = new Process();
                proc.StartInfo = psi;
                proc.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data == null) return;
                    lock (sbLock)
                    {
                        if (stderrBuilder.Length < 4000) stderrBuilder.AppendLine(e.Data);
                    }
                };

                proc.Start();
                RegisterProcess(proc);
                try { proc.StandardInput.Close(); } catch { }

                if (ct.CanBeCanceled)
                {
                    cancelReg = ct.Register(delegate { SafeKill(proc); });
                }

                proc.BeginErrorReadLine();

                byte[] bytes;
                using (MemoryStream ms = new MemoryStream())
                {
                    proc.StandardOutput.BaseStream.CopyTo(ms);
                    bytes = ms.ToArray();
                }

                proc.WaitForExit();
                lock (sbLock)
                {
                    stderrOut = stderrBuilder.ToString();
                }
                if (proc.ExitCode != 0 || ct.IsCancellationRequested)
                {
                    return null;
                }
                return bytes;
            }
            finally
            {
                try { cancelReg.Dispose(); } catch { }
                if (proc != null)
                {
                    UnregisterProcess(proc);
                    try { proc.Dispose(); } catch { }
                }
            }
        }

        private static void RegisterProcess(Process proc)
        {
            lock (_procLock)
            {
                _activeProcesses.Add(proc);
                if (_isSuspended)
                {
                    try { NtSuspendProcess(proc.Handle); } catch { }
                }
            }
        }

        private static void UnregisterProcess(Process proc)
        {
            lock (_procLock)
            {
                _activeProcesses.Remove(proc);
            }
        }

        public static void SuspendActiveProcesses()
        {
            lock (_procLock)
            {
                _isSuspended = true;
                foreach (Process p in _activeProcesses)
                {
                    try
                    {
                        if (!p.HasExited) NtSuspendProcess(p.Handle);
                    }
                    catch { }
                }
            }
        }

        public static void ResumeActiveProcesses()
        {
            lock (_procLock)
            {
                _isSuspended = false;
                foreach (Process p in _activeProcesses)
                {
                    try
                    {
                        if (!p.HasExited) NtResumeProcess(p.Handle);
                    }
                    catch { }
                }
            }
        }

        public static void KillAllActiveProcesses()
        {
            lock (_procLock)
            {
                _isSuspended = false;
                foreach (Process p in _activeProcesses)
                {
                    SafeKill(p);
                }
                _activeProcesses.Clear();
            }
        }

        private static void SafeKill(Process p)
        {
            if (p == null) return;
            try
            {
                if (!p.HasExited)
                {
                    try { NtResumeProcess(p.Handle); } catch { }
                    p.Kill();
                }
            }
            catch { }
        }
    }
}
