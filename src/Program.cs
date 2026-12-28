using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MediaForge
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            AppDomain.CurrentDomain.ProcessExit += delegate
            {
                FfmpegRuntime.KillAllActiveProcesses();
            };

            if (args != null && args.Length >= 2 && string.Equals(args[0], "--selftest", StringComparison.OrdinalIgnoreCase))
            {
                return SelfTestRunner.Run(args[1]);
            }

            if (args != null && args.Length >= 2 && string.Equals(args[0], "--capture-docs", StringComparison.OrdinalIgnoreCase))
            {
                return CaptureDocsScreenshots(args[1]);
            }

            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            Theme.ApplyDarkTheme(app);
            app.Exit += delegate
            {
                FfmpegRuntime.KillAllActiveProcesses();
            };

            MainWindow window = new MainWindow(args);
            app.MainWindow = window;
            app.Run(window);
            return 0;
        }

        private static int CaptureDocsScreenshots(string docsDir)
        {
            try
            {
                string shotsDir = Path.Combine(docsDir, "screenshots");
                if (!Directory.Exists(shotsDir)) Directory.CreateDirectory(shotsDir);

                Application app = new Application();
                Theme.ApplyDarkTheme(app);

                // 1. Capture Main Studio Window (populated showcase state)
                MainWindow mainWin = new MainWindow(null);
                mainWin.PopulateShowcaseDemoState();
                UIElement mainContent = mainWin.Content as UIElement;
                mainWin.Content = null;
                RenderElementToPng(mainContent, 1180, 680, Path.Combine(shotsDir, "studio-main.png"));

                // 2. Capture Before / After Sample Preview Dialog on a realistic transparent RGBA logo badge
                string tempDir = Path.Combine(Path.GetTempPath(), "MediaForge_DocShot_" + Guid.NewGuid().ToString("N").Substring(0, 6));
                Directory.CreateDirectory(tempDir);
                try
                {
                    string sampleLogo = Path.Combine(tempDir, "brand_badge_alpha.png");
                    CreateShowcaseTransparentBadge(sampleLogo, 1024, 1024);

                    FileInfo fi = new FileInfo(sampleLogo);
                    QueueItem sampleItem = new QueueItem(sampleLogo, tempDir, "BrandKit", MediaKind.Photo, fi.Length, fi.LastWriteTimeUtc.Ticks);
                    List<QueueItem> fakeBatch = new List<QueueItem>();
                    for (int i = 0; i < 420; i++) fakeBatch.Add(sampleItem);

                    BatchSettings s = new BatchSettings();
                    s.Mode = CompressionMode.PerFileMaxSize;
                    s.PhotoMaxBytes = 120L * 1024L;

                    SamplePreviewReport report = BatchCoordinator.RunSamplePreview(sampleItem, fakeBatch, s, CancellationToken.None);
                    try
                    {
                        PreviewDialog prevDlg = new PreviewDialog(report);
                        UIElement prevContent = prevDlg.Content as UIElement;
                        prevDlg.Content = null;
                        RenderElementToPng(prevContent, 900, 600, Path.Combine(shotsDir, "sample-preview.png"));
                    }
                    finally
                    {
                        if (!string.IsNullOrEmpty(report.TempDir) && Directory.Exists(report.TempDir))
                        {
                            try { Directory.Delete(report.TempDir, true); } catch { }
                        }
                    }
                }
                finally
                {
                    try { Directory.Delete(tempDir, true); } catch { }
                }

                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("CaptureDocsScreenshots failed: " + ex.ToString());
                return 1;
            }
        }

        private static void RenderElementToPng(UIElement content, int width, int height, string outPath)
        {
            Border host = new Border();
            host.Width = width;
            host.Height = height;
            host.Background = Theme.Bg;
            host.Child = content;

            host.Measure(new System.Windows.Size(width, height));
            host.Arrange(new Rect(0, 0, width, height));
            host.UpdateLayout();

            RenderTargetBitmap rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(host);

            PngBitmapEncoder enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (FileStream fs = new FileStream(outPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                enc.Save(fs);
            }
        }

        private static void CreateShowcaseTransparentBadge(string path, int w, int h)
        {
            using (Bitmap bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(System.Drawing.Color.Transparent);

                // Soft translucent outer glow rings (demonstrates true 8-bit alpha preservation!)
                for (int i = 0; i < 18; i++)
                {
                    int alpha = Math.Max(4, 34 - i * 2);
                    float pad = 70f + i * 5f;
                    using (SolidBrush glow = new SolidBrush(System.Drawing.Color.FromArgb(alpha, 59, 130, 246)))
                    {
                        g.FillEllipse(glow, pad, pad, w - pad * 2f, h - pad * 2f);
                    }
                }

                // Main glossy gradient medallion
                float mPad = 155f;
                using (System.Drawing.Drawing2D.LinearGradientBrush medBrush = new System.Drawing.Drawing2D.LinearGradientBrush(
                    new PointF(mPad, mPad),
                    new PointF(w - mPad, h - mPad),
                    System.Drawing.Color.FromArgb(255, 16, 185, 129),
                    System.Drawing.Color.FromArgb(255, 37, 99, 235)))
                {
                    g.FillEllipse(medBrush, mPad, mPad, w - mPad * 2f, h - mPad * 2f);
                }

                using (System.Drawing.Pen ringPen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(210, 248, 250, 252), 14f))
                {
                    g.DrawEllipse(ringPen, mPad + 28f, mPad + 28f, w - (mPad + 28f) * 2f, h - (mPad + 28f) * 2f);
                }

                // Crisp vector play + mountain emblem inside
                PointF[] tri = new PointF[]
                {
                    new PointF(w * 0.43f, h * 0.34f),
                    new PointF(w * 0.43f, h * 0.66f),
                    new PointF(w * 0.68f, h * 0.50f)
                };
                using (SolidBrush whiteBrush = new SolidBrush(System.Drawing.Color.FromArgb(245, 248, 250, 252)))
                {
                    g.FillPolygon(whiteBrush, tri);
                }

                bmp.Save(path, ImageFormat.Png);
            }
        }
    }
}
