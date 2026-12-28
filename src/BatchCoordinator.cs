using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using Microsoft.VisualBasic.FileIO;

namespace MediaForge
{
    public enum MediaKind
    {
        Photo,
        Video
    }

    public enum CompressionMode
    {
        Percentage,
        PerFileMaxSize,
        TotalBatchBudget,
        SmartQuality
    }

    public enum OutputMode
    {
        SeparateFolder,
        NextToOriginals,
        ReplaceOriginals
    }

    public enum QualityPreset
    {
        VisuallyLossless,
        Balanced,
        Compact
    }

    public enum ItemStatus
    {
        Queued,
        Processing,
        Done,
        Skipped,
        Failed,
        Cancelled
    }

    public sealed class BatchSettings
    {
        public bool ProcessPhotos { get; set; }
        public bool ProcessVideos { get; set; }
        public bool IgnoreNearOpaqueNoise { get; set; }
        public bool UseHevc { get; set; }
        public bool PreferGpu { get; set; }
        public bool AllowLosslessRemux { get; set; }

        public CompressionMode Mode { get; set; }
        public int TargetPercentage { get; set; }
        public long PhotoMaxBytes { get; set; }
        public long VideoMaxBytes { get; set; }
        public long TotalBatchBudgetBytes { get; set; }
        public QualityPreset QualityPreset { get; set; }
        public bool SkipIfAlreadyUnderTarget { get; set; }

        public int MaxPhotoDimensionPx { get; set; }
        public int MaxVideoHeightPx { get; set; }

        public bool PreserveTimestamps { get; set; }
        public bool StripMetadata { get; set; }
        public bool EnableCrashSafeResume { get; set; }

        public OutputMode OutputMode { get; set; }
        public string OutputRootFolder { get; set; }

        public BatchSettings()
        {
            ProcessPhotos = true;
            ProcessVideos = true;
            IgnoreNearOpaqueNoise = true;
            UseHevc = false;
            PreferGpu = true;
            AllowLosslessRemux = true;

            Mode = CompressionMode.Percentage;
            TargetPercentage = 50;
            PhotoMaxBytes = 500L * 1024L;
            VideoMaxBytes = 25L * 1024L * 1024L;
            TotalBatchBudgetBytes = 500L * 1024L * 1024L;
            QualityPreset = QualityPreset.Balanced;
            SkipIfAlreadyUnderTarget = true;

            MaxPhotoDimensionPx = 0;
            MaxVideoHeightPx = 0;

            PreserveTimestamps = true;
            StripMetadata = true;
            EnableCrashSafeResume = true;

            OutputMode = OutputMode.SeparateFolder;
            OutputRootFolder = string.Empty;
        }

        public BatchSettings Clone()
        {
            BatchSettings c = new BatchSettings();
            c.ProcessPhotos = ProcessPhotos;
            c.ProcessVideos = ProcessVideos;
            c.IgnoreNearOpaqueNoise = IgnoreNearOpaqueNoise;
            c.UseHevc = UseHevc;
            c.PreferGpu = PreferGpu;
            c.AllowLosslessRemux = AllowLosslessRemux;
            c.Mode = Mode;
            c.TargetPercentage = TargetPercentage;
            c.PhotoMaxBytes = PhotoMaxBytes;
            c.VideoMaxBytes = VideoMaxBytes;
            c.TotalBatchBudgetBytes = TotalBatchBudgetBytes;
            c.QualityPreset = QualityPreset;
            c.SkipIfAlreadyUnderTarget = SkipIfAlreadyUnderTarget;
            c.MaxPhotoDimensionPx = MaxPhotoDimensionPx;
            c.MaxVideoHeightPx = MaxVideoHeightPx;
            c.PreserveTimestamps = PreserveTimestamps;
            c.StripMetadata = StripMetadata;
            c.EnableCrashSafeResume = EnableCrashSafeResume;
            c.OutputMode = OutputMode;
            c.OutputRootFolder = OutputRootFolder;
            return c;
        }
    }

    public sealed class ProcessResult
    {
        public bool Success { get; set; }
        public bool Skipped { get; set; }
        public string SkipReason { get; set; }
        public bool UsedLosslessRemux { get; set; }
        public string SourcePath { get; set; }
        public string OutputPath { get; set; }
        public long OriginalBytes { get; set; }
        public long OutputBytes { get; set; }
        public int OriginalWidth { get; set; }
        public int OriginalHeight { get; set; }
        public int OutputWidth { get; set; }
        public int OutputHeight { get; set; }
        public string OutputExtension { get; set; }
        public string FormatSummary { get; set; }
        public string ErrorMessage { get; set; }
    }

    public sealed class SamplePreviewReport
    {
        public QueueItem SourceItem { get; set; }
        public ProcessResult Result { get; set; }
        public string TempDir { get; set; }
        public string BeforeVisualPath { get; set; }
        public string AfterVisualPath { get; set; }
        public double ElapsedSeconds { get; set; }
        public long ProjectedBatchOutputBytes { get; set; }
        public double ProjectedBatchSeconds { get; set; }
        public int TotalBatchCount { get; set; }
        public long TotalBatchOriginalBytes { get; set; }
    }

    public sealed class BatchRunSummary
    {
        public int TotalProcessed { get; set; }
        public int SucceededCount { get; set; }
        public int SkippedCount { get; set; }
        public int FailedCount { get; set; }
        public int CancelledCount { get; set; }
        public long TotalOriginalBytes { get; set; }
        public long TotalOutputBytes { get; set; }
        public double ElapsedSeconds { get; set; }
    }

    public sealed class QueueItem : INotifyPropertyChanged
    {
        private ItemStatus _status;
        private string _statusText;
        private double _progressPct;
        private string _outputSummary;
        private string _outputSizeText;
        private string _savingsText;
        private Brush _statusBrush;
        private Brush _savingsBrush;
        private string _targetText;

        public string SourcePath { get; private set; }
        public string RootBaseDir { get; private set; }
        public string RelativeFolder { get; private set; }
        public string FileName { get; private set; }
        public string DisplayLocation { get; private set; }
        public MediaKind Kind { get; private set; }
        public string KindBadge { get; private set; }
        public Brush KindBrush { get; private set; }
        public long OriginalBytes { get; private set; }
        public string OriginalSizeText { get; private set; }
        public long LastWriteUtcTicks { get; private set; }

        public string OutputPath { get; set; }
        public long OutputBytes { get; set; }
        public string ErrorMessage { get; set; }

        public event PropertyChangedEventHandler PropertyChanged;

        public QueueItem(string sourcePath, string rootBaseDir, string relativeFolder, MediaKind kind, long sizeBytes, long lastWriteUtcTicks)
        {
            SourcePath = sourcePath;
            RootBaseDir = rootBaseDir ?? string.Empty;
            RelativeFolder = relativeFolder ?? string.Empty;
            FileName = Path.GetFileName(sourcePath);
            DisplayLocation = string.IsNullOrEmpty(RelativeFolder) ? FileName : (RelativeFolder + "\\" + FileName);
            Kind = kind;
            KindBadge = kind == MediaKind.Photo ? "PHOTO" : "VIDEO";
            KindBrush = kind == MediaKind.Photo ? Theme.Success : Theme.Primary;
            OriginalBytes = sizeBytes;
            OriginalSizeText = FormatBytes(sizeBytes);
            LastWriteUtcTicks = lastWriteUtcTicks;

            _status = ItemStatus.Queued;
            _statusText = "Queued";
            _statusBrush = Theme.TextMuted;
            _outputSummary = "—";
            _outputSizeText = "—";
            _savingsText = "—";
            _savingsBrush = Theme.TextMuted;
            _targetText = "Auto";
        }

        public ItemStatus Status
        {
            get { return _status; }
            set { if (_status != value) { _status = value; Notify("Status"); } }
        }

        public string StatusText
        {
            get { return _statusText; }
            set { if (_statusText != value) { _statusText = value; Notify("StatusText"); } }
        }

        public double ProgressPct
        {
            get { return _progressPct; }
            set { if (Math.Abs(_progressPct - value) > 0.005) { _progressPct = value; Notify("ProgressPct"); } }
        }

        public string TargetText
        {
            get { return _targetText; }
            set { if (_targetText != value) { _targetText = value; Notify("TargetText"); } }
        }

        public string OutputSummary
        {
            get { return _outputSummary; }
            set { if (_outputSummary != value) { _outputSummary = value; Notify("OutputSummary"); } }
        }

        public string OutputSizeText
        {
            get { return _outputSizeText; }
            set { if (_outputSizeText != value) { _outputSizeText = value; Notify("OutputSizeText"); } }
        }

        public string SavingsText
        {
            get { return _savingsText; }
            set { if (_savingsText != value) { _savingsText = value; Notify("SavingsText"); } }
        }

        public Brush StatusBrush
        {
            get { return _statusBrush; }
            set { if (_statusBrush != value) { _statusBrush = value; Notify("StatusBrush"); } }
        }

        public Brush SavingsBrush
        {
            get { return _savingsBrush; }
            set { if (_savingsBrush != value) { _savingsBrush = value; Notify("SavingsBrush"); } }
        }

        public void ResetForRun()
        {
            Status = ItemStatus.Queued;
            StatusText = "Queued";
            StatusBrush = Theme.TextMuted;
            ProgressPct = 0.0;
            OutputSummary = "—";
            OutputSizeText = "—";
            SavingsText = "—";
            SavingsBrush = Theme.TextMuted;
            OutputPath = null;
            OutputBytes = 0;
            ErrorMessage = null;
        }

        private void Notify(string prop)
        {
            PropertyChangedEventHandler h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(prop));
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 0) bytes = 0;
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024L * 1024L) return string.Format(CultureInfo.InvariantCulture, "{0:0.#} KB", bytes / 1024.0);
            if (bytes < 1024L * 1024L * 1024L) return string.Format(CultureInfo.InvariantCulture, "{0:0.##} MB", bytes / (1024.0 * 1024.0));
            return string.Format(CultureInfo.InvariantCulture, "{0:0.##} GB", bytes / (1024.0 * 1024.0 * 1024.0));
        }
    }

    internal sealed class ResumeEntry
    {
        public string SourcePath;
        public long SourceBytes;
        public long LastWriteUtcTicks;
        public string OutputPath;
        public long OutputBytes;
        public string FormatSummary;
    }

    public static class BatchCoordinator
    {
        private static readonly object _reserveLock = new object();
        private static HashSet<string> _reservedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private sealed class BatchBudgetTracker
        {
            private readonly object _lock = new object();
            private long _remainingOrigBytes;
            private long _remainingBudgetBytes;

            public BatchBudgetTracker(long totalOrigBytes, long totalBudgetBytes)
            {
                _remainingOrigBytes = Math.Max(1L, totalOrigBytes);
                // 3% container/overhead safety cushion so aggregate output stays <= totalBudgetBytes
                _remainingBudgetBytes = Math.Max(4096L, (long)(totalBudgetBytes * 0.97));
            }

            public long ClaimBudget(long itemOrigBytes)
            {
                lock (_lock)
                {
                    if (_remainingOrigBytes <= 0) return Math.Max(4096L, _remainingBudgetBytes);
                    double share = (double)itemOrigBytes / (double)_remainingOrigBytes;
                    if (share > 1.0) share = 1.0;
                    long alloc = Math.Max(4096L, (long)(_remainingBudgetBytes * share));
                    _remainingOrigBytes = Math.Max(0L, _remainingOrigBytes - itemOrigBytes);
                    _remainingBudgetBytes = Math.Max(4096L, _remainingBudgetBytes - alloc);
                    return alloc;
                }
            }

            public void ReconcileActual(long claimedBudget, long actualOutputBytes)
            {
                lock (_lock)
                {
                    long delta = claimedBudget - actualOutputBytes;
                    _remainingBudgetBytes = Math.Max(4096L, _remainingBudgetBytes + delta);
                }
            }
        }

        public static List<QueueItem> ScanInputs(string[] droppedPaths, HashSet<string> existingPaths, Action<int> onScanProgress, CancellationToken ct)
        {
            List<QueueItem> discovered = new List<QueueItem>();
            if (droppedPaths == null || droppedPaths.Length == 0) return discovered;

            for (int i = 0; i < droppedPaths.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                string p = droppedPaths[i];
                if (string.IsNullOrWhiteSpace(p)) continue;

                try
                {
                    if (File.Exists(p))
                    {
                        QueueItem item = TryCreateQueueItem(p, Path.GetDirectoryName(p), string.Empty, existingPaths);
                        if (item != null)
                        {
                            discovered.Add(item);
                            if (onScanProgress != null && (discovered.Count % 100 == 0)) onScanProgress(discovered.Count);
                        }
                    }
                    else if (Directory.Exists(p))
                    {
                        string rootDir = Path.GetFullPath(p).TrimEnd('\\', '/');
                        Stack<string> dirs = new Stack<string>();
                        dirs.Push(rootDir);

                        while (dirs.Count > 0)
                        {
                            ct.ThrowIfCancellationRequested();
                            string curDir = dirs.Pop();

                            string[] subDirs = null;
                            try { subDirs = Directory.GetDirectories(curDir); } catch { }
                            if (subDirs != null)
                            {
                                for (int d = subDirs.Length - 1; d >= 0; d--)
                                {
                                    dirs.Push(subDirs[d]);
                                }
                            }

                            string[] files = null;
                            try { files = Directory.GetFiles(curDir); } catch { }
                            if (files == null) continue;

                            string relFolder = ComputeRelativePath(rootDir, curDir);
                            for (int f = 0; f < files.Length; f++)
                            {
                                QueueItem item = TryCreateQueueItem(files[f], rootDir, relFolder, existingPaths);
                                if (item != null)
                                {
                                    discovered.Add(item);
                                    if (onScanProgress != null && (discovered.Count % 100 == 0)) onScanProgress(discovered.Count);
                                }
                            }
                        }
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch { }
            }

            if (onScanProgress != null) onScanProgress(discovered.Count);
            return discovered;
        }

        private static QueueItem TryCreateQueueItem(string filePath, string rootBaseDir, string relFolder, HashSet<string> existingPaths)
        {
            string full;
            try { full = Path.GetFullPath(filePath); } catch { return null; }

            string fileName = Path.GetFileName(full);
            if (fileName.IndexOf(".mediaforge.", StringComparison.OrdinalIgnoreCase) >= 0) return null;
            if (string.Equals(fileName, ".mediaforge-resume.tsv", StringComparison.OrdinalIgnoreCase)) return null;

            string ext = Path.GetExtension(full);
            MediaKind kind;
            if (VideoProcessor.IsVideoExtension(ext))
            {
                kind = MediaKind.Video;
            }
            else if (PhotoProcessor.IsPhotoExtension(ext))
            {
                if (string.Equals(ext, ".gif", StringComparison.OrdinalIgnoreCase) && PhotoProcessor.IsAnimatedImageFile(full))
                {
                    kind = MediaKind.Video;
                }
                else
                {
                    kind = MediaKind.Photo;
                }
            }
            else
            {
                return null;
            }

            if (existingPaths != null)
            {
                if (existingPaths.Contains(full)) return null;
                existingPaths.Add(full);
            }

            try
            {
                FileInfo fi = new FileInfo(full);
                if (!fi.Exists || fi.Length <= 0) return null;
                return new QueueItem(full, rootBaseDir, relFolder, kind, fi.Length, fi.LastWriteTimeUtc.Ticks);
            }
            catch
            {
                return null;
            }
        }

        public static string ComputeRelativePath(string rootDir, string childDir)
        {
            if (string.IsNullOrEmpty(rootDir) || string.IsNullOrEmpty(childDir)) return string.Empty;
            string r = rootDir.TrimEnd('\\', '/');
            string c = childDir.TrimEnd('\\', '/');
            if (string.Equals(r, c, StringComparison.OrdinalIgnoreCase)) return string.Empty;
            if (c.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase))
            {
                return c.Substring(r.Length + 1);
            }
            return string.Empty;
        }

        public static string ResolveOutputDirectory(QueueItem item, BatchSettings settings)
        {
            string resolved;
            if (settings.OutputMode == OutputMode.SeparateFolder)
            {
                string rootOut = settings.OutputRootFolder;
                if (string.IsNullOrWhiteSpace(rootOut))
                {
                    string fallbackBase = !string.IsNullOrEmpty(item.RootBaseDir)
                        ? item.RootBaseDir
                        : Path.GetDirectoryName(item.SourcePath);
                    rootOut = fallbackBase.TrimEnd('\\', '/') + "_MediaForge";
                }
                resolved = string.IsNullOrEmpty(item.RelativeFolder)
                    ? rootOut
                    : Path.Combine(rootOut, item.RelativeFolder);
            }
            else
            {
                resolved = Path.GetDirectoryName(item.SourcePath);
            }
            try { if (!string.IsNullOrEmpty(resolved)) resolved = Path.GetFullPath(resolved); } catch { }
            return resolved;
        }

        public static string ResolveFinalOutputPath(
            string sourcePath,
            string resolvedOutputDir,
            string baseNameNoExt,
            string targetExt,
            BatchSettings settings,
            bool isSamplePreview)
        {
            if (isSamplePreview)
            {
                return Path.Combine(resolvedOutputDir, baseNameNoExt + "_preview" + targetExt);
            }

            if (settings.OutputMode == OutputMode.ReplaceOriginals)
            {
                return Path.Combine(Path.GetDirectoryName(sourcePath), baseNameNoExt + targetExt);
            }

            if (settings.OutputMode == OutputMode.NextToOriginals)
            {
                string dir = Path.GetDirectoryName(sourcePath);
                string cand = Path.Combine(dir, baseNameNoExt + targetExt);
                if (string.Equals(cand, sourcePath, StringComparison.OrdinalIgnoreCase))
                {
                    cand = Path.Combine(dir, baseNameNoExt + "_compressed" + targetExt);
                }
                return ReserveUniquePath(cand, sourcePath);
            }

            // SeparateFolder (mirrored tree)
            string baseCandidate = Path.Combine(resolvedOutputDir, baseNameNoExt + targetExt);
            return ReserveUniquePath(baseCandidate, null);
        }

        private static string ReserveUniquePath(string candidate, string avoidEqualsPath)
        {
            lock (_reserveLock)
            {
                string dir = Path.GetDirectoryName(candidate) ?? string.Empty;
                string name = Path.GetFileNameWithoutExtension(candidate);
                string ext = Path.GetExtension(candidate);

                string cur = candidate;
                int counter = 2;
                while (_reservedPaths.Contains(cur)
                    || (!string.IsNullOrEmpty(avoidEqualsPath) && string.Equals(cur, avoidEqualsPath, StringComparison.OrdinalIgnoreCase)))
                {
                    cur = Path.Combine(dir, string.Format("{0} ({1}){2}", name, counter, ext));
                    counter++;
                }
                _reservedPaths.Add(cur);
                return cur;
            }
        }

        public static void ResetPathReservations()
        {
            lock (_reserveLock)
            {
                _reservedPaths.Clear();
            }
        }

        public static void CommitTempFile(
            string tmpPath,
            string finalDestPath,
            string sourcePath,
            BatchSettings settings,
            bool replaceOriginalViaRecycleBin)
        {
            FileInfo srcInfo = new FileInfo(sourcePath);
            DateTime origCreateUtc = srcInfo.CreationTimeUtc;
            DateTime origWriteUtc = srcInfo.LastWriteTimeUtc;

            if (!File.Exists(tmpPath) || new FileInfo(tmpPath).Length == 0)
            {
                throw new IOException("Encoded output file was empty or missing.");
            }

            if (settings.PreserveTimestamps)
            {
                try
                {
                    File.SetCreationTimeUtc(tmpPath, origCreateUtc);
                    File.SetLastWriteTimeUtc(tmpPath, origWriteUtc);
                }
                catch { }
            }

            if (replaceOriginalViaRecycleBin)
            {
                if (File.Exists(sourcePath))
                {
                    FileSystem.DeleteFile(sourcePath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                }
                if (File.Exists(finalDestPath))
                {
                    File.Delete(finalDestPath);
                }
                File.Move(tmpPath, finalDestPath);
            }
            else
            {
                if (File.Exists(finalDestPath))
                {
                    File.Delete(finalDestPath);
                }
                File.Move(tmpPath, finalDestPath);
            }

            if (settings.PreserveTimestamps)
            {
                try
                {
                    File.SetCreationTimeUtc(finalDestPath, origCreateUtc);
                    File.SetLastWriteTimeUtc(finalDestPath, origWriteUtc);
                }
                catch { }
            }
        }

        public static long ComputeItemTargetBytes(QueueItem item, BatchSettings settings, long totalBatchOrigBytes)
        {
            if (settings.Mode == CompressionMode.SmartQuality)
            {
                return 0;
            }
            if (settings.Mode == CompressionMode.Percentage)
            {
                int pct = Math.Max(5, Math.Min(98, settings.TargetPercentage));
                return Math.Max(4096L, (long)(item.OriginalBytes * (pct / 100.0)));
            }
            if (settings.Mode == CompressionMode.PerFileMaxSize)
            {
                return item.Kind == MediaKind.Photo
                    ? Math.Max(4096L, settings.PhotoMaxBytes)
                    : Math.Max(32768L, settings.VideoMaxBytes);
            }
            if (settings.Mode == CompressionMode.TotalBatchBudget)
            {
                if (totalBatchOrigBytes <= 0) return item.OriginalBytes;
                double share = (double)item.OriginalBytes / (double)totalBatchOrigBytes;
                return Math.Max(4096L, (long)(settings.TotalBatchBudgetBytes * 0.97 * share));
            }
            return 0;
        }

        public static string DescribeTargetForItem(QueueItem item, BatchSettings settings, long totalBatchOrigBytes)
        {
            if (settings.Mode == CompressionMode.SmartQuality)
            {
                return settings.QualityPreset == QualityPreset.VisuallyLossless ? "Quality: High"
                    : settings.QualityPreset == QualityPreset.Balanced ? "Quality: Balanced" : "Quality: Compact";
            }
            if (settings.Mode == CompressionMode.Percentage)
            {
                long tb = ComputeItemTargetBytes(item, settings, totalBatchOrigBytes);
                return string.Format("{0}% (~{1})", settings.TargetPercentage, QueueItem.FormatBytes(tb));
            }
            if (settings.Mode == CompressionMode.PerFileMaxSize)
            {
                long cap = item.Kind == MediaKind.Photo ? settings.PhotoMaxBytes : settings.VideoMaxBytes;
                return "≤ " + QueueItem.FormatBytes(cap);
            }
            if (settings.Mode == CompressionMode.TotalBatchBudget)
            {
                long tb = ComputeItemTargetBytes(item, settings, totalBatchOrigBytes);
                return "Budget ~" + QueueItem.FormatBytes(tb);
            }
            return "Auto";
        }

        public static BatchRunSummary ExecuteBatch(
            List<QueueItem> allItems,
            BatchSettings settings,
            ManualResetEventSlim pauseGate,
            CancellationToken ct,
            Action<QueueItem, bool> onItemUpdated,
            Action<int, int, long, long> onAggregateProgress)
        {
            Stopwatch sw = Stopwatch.StartNew();
            ResetPathReservations();

            // Filter eligible items
            List<QueueItem> photos = new List<QueueItem>();
            List<QueueItem> videos = new List<QueueItem>();
            long totalEligibleOrig = 0;

            for (int i = 0; i < allItems.Count; i++)
            {
                QueueItem it = allItems[i];
                if (it.Kind == MediaKind.Photo && settings.ProcessPhotos)
                {
                    photos.Add(it);
                    totalEligibleOrig += it.OriginalBytes;
                }
                else if (it.Kind == MediaKind.Video && settings.ProcessVideos)
                {
                    videos.Add(it);
                    totalEligibleOrig += it.OriginalBytes;
                }
            }

            int totalCount = photos.Count + videos.Count;
            BatchRunSummary summary = new BatchRunSummary();
            if (totalCount == 0)
            {
                summary.ElapsedSeconds = sw.Elapsed.TotalSeconds;
                return summary;
            }

            // Prepare Crash-Safe Resume Journal
            string journalPath = GetResumeJournalPath(settings);
            Dictionary<string, ResumeEntry> resumeMap = settings.EnableCrashSafeResume
                ? LoadResumeJournal(journalPath, settings)
                : new Dictionary<string, ResumeEntry>(StringComparer.OrdinalIgnoreCase);
            object journalLock = new object();

            BatchBudgetTracker budgetTracker = (settings.Mode == CompressionMode.TotalBatchBudget)
                ? new BatchBudgetTracker(totalEligibleOrig, settings.TotalBatchBudgetBytes)
                : null;

            object statsLock = new object();
            int completedCount = 0;
            long aggOrigBytes = 0;
            long aggOutBytes = 0;

            Action<QueueItem> processSingle = delegate(QueueItem item)
            {
                if (pauseGate != null) pauseGate.Wait(ct);
                ct.ThrowIfCancellationRequested();

                // Check crash-safe resume first
                string rKey = MakeResumeKey(item.SourcePath, item.OriginalBytes, item.LastWriteUtcTicks);
                ResumeEntry prev;
                if (settings.EnableCrashSafeResume && resumeMap.TryGetValue(rKey, out prev) && File.Exists(prev.OutputPath))
                {
                    long existingOutLen = new FileInfo(prev.OutputPath).Length;
                    if (existingOutLen > 0)
                    {
                        item.Status = ItemStatus.Skipped;
                        item.StatusText = "Skipped (Resume)";
                        item.StatusBrush = Theme.Warning;
                        item.ProgressPct = 1.0;
                        item.OutputPath = prev.OutputPath;
                        item.OutputBytes = existingOutLen;
                        item.OutputSummary = string.IsNullOrEmpty(prev.FormatSummary) ? "Resumed from previous run" : prev.FormatSummary;
                        item.OutputSizeText = QueueItem.FormatBytes(existingOutLen);
                        ApplySavingsFormatting(item, item.OriginalBytes, existingOutLen);

                        if (budgetTracker != null)
                        {
                            long claimed = budgetTracker.ClaimBudget(item.OriginalBytes);
                            budgetTracker.ReconcileActual(claimed, existingOutLen);
                        }

                        lock (statsLock)
                        {
                            completedCount++;
                            summary.TotalProcessed++;
                            summary.SkippedCount++;
                            summary.TotalOriginalBytes += item.OriginalBytes;
                            summary.TotalOutputBytes += existingOutLen;
                            aggOrigBytes = summary.TotalOriginalBytes;
                            aggOutBytes = summary.TotalOutputBytes;
                        }
                        if (onItemUpdated != null) onItemUpdated(item, true);
                        if (onAggregateProgress != null) onAggregateProgress(completedCount, totalCount, aggOrigBytes, aggOutBytes);
                        return;
                    }
                }

                item.Status = ItemStatus.Processing;
                item.StatusText = item.Kind == MediaKind.Photo ? "Converting..." : "Encoding 0%";
                item.StatusBrush = Theme.Primary;
                item.ProgressPct = 0.02;
                if (onItemUpdated != null) onItemUpdated(item, true);

                long targetBytes = (budgetTracker != null)
                    ? budgetTracker.ClaimBudget(item.OriginalBytes)
                    : ComputeItemTargetBytes(item, settings, totalEligibleOrig);

                string outDir = ResolveOutputDirectory(item, settings);
                string baseNameNoExt = Path.GetFileNameWithoutExtension(item.SourcePath);

                try
                {
                    ProcessResult res;
                    if (item.Kind == MediaKind.Photo)
                    {
                        res = PhotoProcessor.ProcessPhoto(item.SourcePath, outDir, baseNameNoExt, targetBytes, settings, false, ct);
                    }
                    else
                    {
                        long lastTick = 0;
                        Action<double> progCb = delegate(double pct)
                        {
                            long now = Environment.TickCount;
                            if (now - lastTick < 140 && pct < 0.99) return;
                            lastTick = now;
                            item.ProgressPct = pct;
                            item.StatusText = string.Format("Encoding {0:0}%", pct * 100.0);
                            if (onItemUpdated != null) onItemUpdated(item, false);
                        };
                        res = VideoProcessor.ProcessVideo(item.SourcePath, outDir, baseNameNoExt, targetBytes, settings, false, progCb, ct);
                    }

                    if (budgetTracker != null)
                    {
                        budgetTracker.ReconcileActual(targetBytes, res.OutputBytes);
                    }

                    item.ProgressPct = 1.0;
                    item.OutputPath = res.OutputPath;
                    item.OutputBytes = res.OutputBytes;
                    item.OutputSummary = res.FormatSummary;
                    item.OutputSizeText = QueueItem.FormatBytes(res.OutputBytes);
                    ApplySavingsFormatting(item, res.OriginalBytes, res.OutputBytes);

                    if (res.Skipped)
                    {
                        item.Status = ItemStatus.Skipped;
                        item.StatusText = "Skipped";
                        item.StatusBrush = Theme.Warning;
                    }
                    else
                    {
                        item.Status = ItemStatus.Done;
                        item.StatusText = res.UsedLosslessRemux ? "Remuxed" : "Done";
                        item.StatusBrush = Theme.Success;
                    }

                    if (settings.EnableCrashSafeResume && !string.IsNullOrEmpty(res.OutputPath))
                    {
                        AppendResumeEntry(journalPath, journalLock, item, res);
                    }

                    lock (statsLock)
                    {
                        completedCount++;
                        summary.TotalProcessed++;
                        if (res.Skipped) summary.SkippedCount++;
                        else summary.SucceededCount++;
                        summary.TotalOriginalBytes += res.OriginalBytes;
                        summary.TotalOutputBytes += res.OutputBytes;
                        aggOrigBytes = summary.TotalOriginalBytes;
                        aggOutBytes = summary.TotalOutputBytes;
                    }
                }
                catch (OperationCanceledException)
                {
                    item.Status = ItemStatus.Cancelled;
                    item.StatusText = "Cancelled";
                    item.StatusBrush = Theme.Warning;
                    lock (statsLock)
                    {
                        summary.CancelledCount++;
                    }
                    if (onItemUpdated != null) onItemUpdated(item, true);
                    throw;
                }
                catch (Exception ex)
                {
                    item.Status = ItemStatus.Failed;
                    item.StatusText = "Failed";
                    item.StatusBrush = Theme.Danger;
                    item.ErrorMessage = ex.Message;
                    item.OutputSummary = ex.Message;
                    if (budgetTracker != null)
                    {
                        budgetTracker.ReconcileActual(targetBytes, 0);
                    }
                    lock (statsLock)
                    {
                        completedCount++;
                        summary.TotalProcessed++;
                        summary.FailedCount++;
                    }
                }

                if (onItemUpdated != null) onItemUpdated(item, true);
                if (onAggregateProgress != null) onAggregateProgress(completedCount, totalCount, aggOrigBytes, aggOutBytes);
            };

            // Run Photo parallel pool and Video worker pool concurrently!
            int photoWorkers = Math.Max(2, Math.Min(8, Environment.ProcessorCount - 1));
            GpuCapabilities caps = FfmpegRuntime.ProbeCapabilities();
            int videoWorkers = (settings.PreferGpu && caps.HasAnyHardwareEncoder) ? 2 : 1;

            Task photoTask = Task.Run(delegate
            {
                if (photos.Count == 0) return;
                ParallelOptions po = new ParallelOptions();
                po.MaxDegreeOfParallelism = photoWorkers;
                po.CancellationToken = ct;
                try
                {
                    Parallel.ForEach(photos, po, delegate(QueueItem item)
                    {
                        processSingle(item);
                    });
                }
                catch (OperationCanceledException) { }
            });

            Task videoTask = Task.Run(delegate
            {
                if (videos.Count == 0) return;
                ParallelOptions vo = new ParallelOptions();
                vo.MaxDegreeOfParallelism = videoWorkers;
                vo.CancellationToken = ct;
                try
                {
                    Parallel.ForEach(videos, vo, delegate(QueueItem item)
                    {
                        processSingle(item);
                    });
                }
                catch (OperationCanceledException) { }
            });

            try
            {
                Task.WaitAll(photoTask, videoTask);
            }
            catch (AggregateException)
            {
                // Cancellation already captured per item
            }

            summary.ElapsedSeconds = sw.Elapsed.TotalSeconds;
            return summary;
        }

        public static SamplePreviewReport RunSamplePreview(QueueItem sampleItem, List<QueueItem> fullQueue, BatchSettings settings, CancellationToken ct)
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "MediaForge_Preview_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempDir);

            long totalOrig = 0;
            int eligibleCount = 0;
            if (fullQueue != null)
            {
                for (int i = 0; i < fullQueue.Count; i++)
                {
                    QueueItem q = fullQueue[i];
                    if ((q.Kind == MediaKind.Photo && settings.ProcessPhotos) || (q.Kind == MediaKind.Video && settings.ProcessVideos))
                    {
                        totalOrig += q.OriginalBytes;
                        eligibleCount++;
                    }
                }
            }
            if (eligibleCount == 0)
            {
                eligibleCount = 1;
                totalOrig = sampleItem.OriginalBytes;
            }

            long targetBytes = ComputeItemTargetBytes(sampleItem, settings, totalOrig);
            string baseNoExt = Path.GetFileNameWithoutExtension(sampleItem.SourcePath);

            Stopwatch sw = Stopwatch.StartNew();
            ProcessResult res;
            if (sampleItem.Kind == MediaKind.Photo)
            {
                res = PhotoProcessor.ProcessPhoto(sampleItem.SourcePath, tempDir, baseNoExt, targetBytes, settings, true, ct);
            }
            else
            {
                res = VideoProcessor.ProcessVideo(sampleItem.SourcePath, tempDir, baseNoExt, targetBytes, settings, true, null, ct);
            }
            sw.Stop();

            SamplePreviewReport report = new SamplePreviewReport();
            report.SourceItem = sampleItem;
            report.Result = res;
            report.TempDir = tempDir;
            report.ElapsedSeconds = Math.Max(0.01, sw.Elapsed.TotalSeconds);
            report.TotalBatchCount = eligibleCount;
            report.TotalBatchOriginalBytes = totalOrig;

            double ratio = sampleItem.OriginalBytes > 0 ? ((double)res.OutputBytes / (double)sampleItem.OriginalBytes) : 1.0;
            report.ProjectedBatchOutputBytes = settings.Mode == CompressionMode.TotalBatchBudget
                ? Math.Min(totalOrig, settings.TotalBatchBudgetBytes)
                : (long)(totalOrig * ratio);

            int parallelism = sampleItem.Kind == MediaKind.Photo ? Math.Max(2, Environment.ProcessorCount - 1) : 2;
            report.ProjectedBatchSeconds = (report.ElapsedSeconds * eligibleCount) / Math.Max(1.0, (double)parallelism);

            if (sampleItem.Kind == MediaKind.Photo)
            {
                // For exotic formats (webp/avif/heic) decode original to PNG in tempDir so WPF displays Before image reliably
                string origExt = Path.GetExtension(sampleItem.SourcePath) ?? string.Empty;
                if (string.Equals(origExt, ".jpg", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(origExt, ".jpeg", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(origExt, ".png", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(origExt, ".bmp", StringComparison.OrdinalIgnoreCase))
                {
                    report.BeforeVisualPath = sampleItem.SourcePath;
                }
                else
                {
                    string beforePng = Path.Combine(tempDir, "before_visual.png");
                    try
                    {
                        int ori;
                        List<System.Drawing.Imaging.PropertyItem> props;
                        byte[] raw = PhotoProcessor.ReadFileBytesShared(sampleItem.SourcePath);
                        using (System.Drawing.Bitmap bmp = PhotoProcessor.DecodeToArgb32(sampleItem.SourcePath, raw, false, ct, out ori, out props))
                        {
                            bmp.Save(beforePng, System.Drawing.Imaging.ImageFormat.Png);
                        }
                        report.BeforeVisualPath = beforePng;
                    }
                    catch { report.BeforeVisualPath = sampleItem.SourcePath; }
                }
                report.AfterVisualPath = res.OutputPath;
            }
            else
            {
                VideoProbeInfo probe = VideoProcessor.ProbeVideo(sampleItem.SourcePath, ct);
                string beforeFrame = Path.Combine(tempDir, "before_frame.png");
                string afterFrame = Path.Combine(tempDir, "after_frame.png");
                report.BeforeVisualPath = VideoProcessor.ExtractPreviewFramePng(sampleItem.SourcePath, beforeFrame, probe.DurationSeconds, ct);
                report.AfterVisualPath = VideoProcessor.ExtractPreviewFramePng(res.OutputPath, afterFrame, probe.DurationSeconds, ct);
            }

            return report;
        }

        private static void ApplySavingsFormatting(QueueItem item, long origBytes, long outBytes)
        {
            if (origBytes <= 0)
            {
                item.SavingsText = "—";
                item.SavingsBrush = Theme.TextMuted;
                return;
            }
            double deltaPct = ((double)(outBytes - origBytes) / (double)origBytes) * 100.0;
            if (deltaPct <= -0.1)
            {
                item.SavingsText = string.Format(CultureInfo.InvariantCulture, "{0:0.0}%", deltaPct);
                item.SavingsBrush = Theme.Success;
            }
            else if (deltaPct >= 0.5)
            {
                item.SavingsText = string.Format(CultureInfo.InvariantCulture, "+{0:0.0}%", deltaPct);
                item.SavingsBrush = Theme.Warning;
            }
            else
            {
                item.SavingsText = "0.0%";
                item.SavingsBrush = Theme.TextMuted;
            }
        }

        private static string GetResumeJournalPath(BatchSettings settings)
        {
            if (settings.OutputMode == OutputMode.SeparateFolder && !string.IsNullOrWhiteSpace(settings.OutputRootFolder))
            {
                return Path.Combine(settings.OutputRootFolder, ".mediaforge-resume.tsv");
            }
            string appDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MediaForge");
            if (!Directory.Exists(appDir)) Directory.CreateDirectory(appDir);
            return Path.Combine(appDir, "resume-journal.tsv");
        }

        private static string MakeResumeKey(string sourcePath, long sizeBytes, long ticks)
        {
            string normSrc = sourcePath ?? string.Empty;
            try { if (normSrc.Length > 0) normSrc = Path.GetFullPath(normSrc); } catch { }
            return string.Format("{0}|{1}|{2}", normSrc.ToLowerInvariant(), sizeBytes, ticks);
        }

        private static Dictionary<string, ResumeEntry> LoadResumeJournal(string journalPath, BatchSettings settings)
        {
            Dictionary<string, ResumeEntry> map = new Dictionary<string, ResumeEntry>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(journalPath) || !File.Exists(journalPath)) return map;

            try
            {
                string[] lines = File.ReadAllLines(journalPath, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string[] parts = lines[i].Split('\t');
                    if (parts.Length < 5) continue;
                    long srcBytes, ticks, outBytes;
                    if (!long.TryParse(parts[1], out srcBytes)) continue;
                    if (!long.TryParse(parts[2], out ticks)) continue;
                    if (!long.TryParse(parts[4], out outBytes)) continue;

                    string outPath = parts[3];
                    try { outPath = Path.GetFullPath(outPath); } catch { }
                    if (settings.OutputMode == OutputMode.SeparateFolder && !string.IsNullOrWhiteSpace(settings.OutputRootFolder))
                    {
                        string normRoot = Path.GetFullPath(settings.OutputRootFolder).TrimEnd('\\') + "\\";
                        if (!outPath.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase)) continue;
                    }

                    ResumeEntry e = new ResumeEntry();
                    e.SourcePath = parts[0];
                    e.SourceBytes = srcBytes;
                    e.LastWriteUtcTicks = ticks;
                    e.OutputPath = outPath;
                    e.OutputBytes = outBytes;
                    e.FormatSummary = parts.Length >= 6 ? parts[5] : string.Empty;

                    map[MakeResumeKey(e.SourcePath, e.SourceBytes, e.LastWriteUtcTicks)] = e;
                }
            }
            catch { }
            return map;
        }

        private static void AppendResumeEntry(string journalPath, object journalLock, QueueItem item, ProcessResult res)
        {
            if (string.IsNullOrEmpty(journalPath)) return;
            lock (journalLock)
            {
                try
                {
                    string dir = Path.GetDirectoryName(journalPath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    string normSrc = item.SourcePath;
                    string normOut = res.OutputPath;
                    try { normSrc = Path.GetFullPath(normSrc); } catch { }
                    try { normOut = Path.GetFullPath(normOut); } catch { }
                    string line = string.Format(
                        "{0}\t{1}\t{2}\t{3}\t{4}\t{5}",
                        normSrc,
                        item.OriginalBytes,
                        item.LastWriteUtcTicks,
                        normOut,
                        res.OutputBytes,
                        (res.FormatSummary ?? string.Empty).Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '));
                    File.AppendAllText(journalPath, line + Environment.NewLine, Encoding.UTF8);
                }
                catch { }
            }
        }
    }
}
