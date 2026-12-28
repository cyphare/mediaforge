using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MediaForge
{
    public sealed class PreviewDialog : Window
    {
        private readonly SamplePreviewReport _report;

        public PreviewDialog(SamplePreviewReport report)
        {
            _report = report;

            Title = "Sample Before / After Preview — " + report.SourceItem.FileName;
            Width = 940;
            Height = 660;
            MinWidth = 760;
            MinHeight = 520;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Theme.Bg;
            Foreground = Theme.TextPrimary;
            FontFamily = new FontFamily("Segoe UI");

            Grid root = new Grid();
            root.Margin = new Thickness(16);
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Row 0: Header Metrics Strip
            Border headerCard = new Border();
            headerCard.Background = Theme.Surface;
            headerCard.BorderBrush = Theme.Border;
            headerCard.BorderThickness = new Thickness(1);
            headerCard.CornerRadius = new CornerRadius(8);
            headerCard.Padding = new Thickness(14, 10, 14, 10);
            headerCard.Margin = new Thickness(0, 0, 0, 12);

            DockPanel headerDock = new DockPanel();
            headerDock.LastChildFill = true;

            double deltaPct = report.Result.OriginalBytes > 0
                ? ((double)(report.Result.OutputBytes - report.Result.OriginalBytes) / report.Result.OriginalBytes) * 100.0
                : 0.0;

            Border savingsBadge = new Border();
            savingsBadge.Background = deltaPct <= 0 ? Theme.SuccessSoft : Theme.WarningSoft;
            savingsBadge.BorderBrush = deltaPct <= 0 ? Theme.Success : Theme.Warning;
            savingsBadge.BorderThickness = new Thickness(1);
            savingsBadge.CornerRadius = new CornerRadius(6);
            savingsBadge.Padding = new Thickness(12, 6, 12, 6);
            savingsBadge.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(savingsBadge, Dock.Right);

            TextBlock savingsTb = new TextBlock();
            savingsTb.Text = string.Format(
                CultureInfo.InvariantCulture,
                "{0} → {1} ({2:+0.0;-0.0;0.0}%)",
                QueueItem.FormatBytes(report.Result.OriginalBytes),
                QueueItem.FormatBytes(report.Result.OutputBytes),
                deltaPct);
            savingsTb.Foreground = deltaPct <= 0 ? Theme.Success : Theme.Warning;
            savingsTb.FontWeight = FontWeights.SemiBold;
            savingsTb.FontSize = 13;
            savingsBadge.Child = savingsTb;
            headerDock.Children.Add(savingsBadge);

            StackPanel titleStack = new StackPanel();
            TextBlock fileTitle = new TextBlock();
            fileTitle.Text = report.SourceItem.FileName;
            fileTitle.FontSize = 15;
            fileTitle.FontWeight = FontWeights.SemiBold;
            fileTitle.Foreground = Theme.TextPrimary;
            titleStack.Children.Add(fileTitle);

            TextBlock subInfo = new TextBlock();
            subInfo.Text = string.Format(
                CultureInfo.InvariantCulture,
                "Route: {0}  •  Dimensions: {1}×{2} → {3}×{4}  •  Encoded in {5:0.00}s",
                report.Result.FormatSummary,
                report.Result.OriginalWidth, report.Result.OriginalHeight,
                report.Result.OutputWidth, report.Result.OutputHeight,
                report.ElapsedSeconds);
            subInfo.FontSize = 12;
            subInfo.Foreground = Theme.TextMuted;
            subInfo.Margin = new Thickness(0, 3, 0, 0);
            titleStack.Children.Add(subInfo);

            headerDock.Children.Add(titleStack);
            headerCard.Child = headerDock;
            Grid.SetRow(headerCard, 0);
            root.Children.Add(headerCard);

            // Row 1: Side-by-Side Before / After Comparison
            Grid compareGrid = new Grid();
            compareGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            compareGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            compareGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border beforePanel = BuildVisualCard(
                "ORIGINAL (" + Path.GetExtension(report.SourceItem.SourcePath).ToUpperInvariant().TrimStart('.') + ")",
                QueueItem.FormatBytes(report.Result.OriginalBytes) + string.Format(" • {0}×{1}", report.Result.OriginalWidth, report.Result.OriginalHeight),
                report.BeforeVisualPath,
                Theme.TextMuted);
            Grid.SetColumn(beforePanel, 0);
            compareGrid.Children.Add(beforePanel);

            Border afterPanel = BuildVisualCard(
                "CONVERTED OUTPUT (" + (report.Result.OutputExtension ?? string.Empty).ToUpperInvariant().TrimStart('.') + ")",
                QueueItem.FormatBytes(report.Result.OutputBytes) + string.Format(" • {0}×{1}", report.Result.OutputWidth, report.Result.OutputHeight),
                report.AfterVisualPath,
                Theme.Success);
            Grid.SetColumn(afterPanel, 2);
            compareGrid.Children.Add(afterPanel);

            Grid.SetRow(compareGrid, 1);
            root.Children.Add(compareGrid);

            // Row 2: Batch Extrapolation Projection Bar
            Border projCard = new Border();
            projCard.Background = Theme.AccentSoft;
            projCard.BorderBrush = Theme.Primary;
            projCard.BorderThickness = new Thickness(1);
            projCard.CornerRadius = new CornerRadius(7);
            projCard.Padding = new Thickness(12, 8, 12, 8);
            projCard.Margin = new Thickness(0, 12, 0, 12);

            TextBlock projText = new TextBlock();
            projText.Text = string.Format(
                CultureInfo.InvariantCulture,
                "Batch Projection ({0:N0} eligible items):  {1} original  →  est. ~{2} output  •  Est. time: ~{3}",
                report.TotalBatchCount,
                QueueItem.FormatBytes(report.TotalBatchOriginalBytes),
                QueueItem.FormatBytes(report.ProjectedBatchOutputBytes),
                FormatEta(report.ProjectedBatchSeconds));
            projText.Foreground = Theme.TextPrimary;
            projText.FontSize = 12.2;
            projCard.Child = projText;
            Grid.SetRow(projCard, 2);
            root.Children.Add(projCard);

            // Row 3: Action Buttons
            DockPanel btnBar = new DockPanel();
            TextBlock hint = new TextBlock();
            hint.Text = "Sample was rendered to a temporary folder — your actual output folder is untouched.";
            hint.Foreground = Theme.TextMuted;
            hint.FontSize = 11.5;
            hint.VerticalAlignment = VerticalAlignment.Center;
            btnBar.Children.Add(hint);

            StackPanel rightBtns = new StackPanel();
            rightBtns.Orientation = Orientation.Horizontal;
            rightBtns.HorizontalAlignment = HorizontalAlignment.Right;
            DockPanel.SetDock(rightBtns, Dock.Right);

            Button openBtn = new Button();
            openBtn.Content = report.SourceItem.Kind == MediaKind.Video ? "Play Sample MP4" : "Open Sample Output";
            openBtn.Margin = new Thickness(0, 0, 8, 0);
            openBtn.Click += delegate
            {
                try
                {
                    if (!string.IsNullOrEmpty(report.Result.OutputPath) && File.Exists(report.Result.OutputPath))
                    {
                        Process.Start(new ProcessStartInfo(report.Result.OutputPath) { UseShellExecute = true });
                    }
                }
                catch { }
            };
            rightBtns.Children.Add(openBtn);

            Button closeBtn = new Button();
            closeBtn.Content = "Close Preview";
            closeBtn.Style = (Style)Application.Current.FindResource("PrimaryButton");
            closeBtn.Click += delegate { Close(); };
            rightBtns.Children.Add(closeBtn);

            btnBar.Children.Add(rightBtns);
            Grid.SetRow(btnBar, 3);
            root.Children.Add(btnBar);

            Content = root;
        }

        private static Border BuildVisualCard(string title, string subtitle, string imagePath, Brush badgeBrush)
        {
            Border card = new Border();
            card.Background = Theme.Surface;
            card.BorderBrush = Theme.Border;
            card.BorderThickness = new Thickness(1);
            card.CornerRadius = new CornerRadius(8);
            card.Padding = new Thickness(10);

            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            DockPanel hdr = new DockPanel();
            hdr.Margin = new Thickness(0, 0, 0, 8);
            TextBlock t = new TextBlock();
            t.Text = title;
            t.FontWeight = FontWeights.SemiBold;
            t.FontSize = 11.5;
            t.Foreground = badgeBrush;
            hdr.Children.Add(t);

            TextBlock sub = new TextBlock();
            sub.Text = subtitle;
            sub.FontSize = 11.5;
            sub.Foreground = Theme.TextMuted;
            sub.HorizontalAlignment = HorizontalAlignment.Right;
            DockPanel.SetDock(sub, Dock.Right);
            hdr.Children.Add(sub);
            Grid.SetRow(hdr, 0);
            g.Children.Add(hdr);

            // Checkerboard background so transparent PNGs show transparency clearly!
            Border imgHost = new Border();
            imgHost.Background = CreateCheckerboardBrush();
            imgHost.BorderBrush = Theme.Border;
            imgHost.BorderThickness = new Thickness(1);
            imgHost.CornerRadius = new CornerRadius(6);
            imgHost.ClipToBounds = true;

            BitmapImage bi = LoadImageWithoutLock(imagePath);
            if (bi != null)
            {
                Image img = new Image();
                img.Source = bi;
                img.Stretch = Stretch.Uniform;
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                imgHost.Child = img;
            }
            else
            {
                TextBlock noImg = new TextBlock();
                noImg.Text = "Visual preview unavailable";
                noImg.Foreground = Theme.TextMuted;
                noImg.HorizontalAlignment = HorizontalAlignment.Center;
                noImg.VerticalAlignment = VerticalAlignment.Center;
                imgHost.Child = noImg;
            }

            Grid.SetRow(imgHost, 1);
            g.Children.Add(imgHost);
            card.Child = g;
            return card;
        }

        private static BitmapImage LoadImageWithoutLock(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                BitmapImage bi = new BitmapImage();
                using (MemoryStream ms = new MemoryStream(bytes))
                {
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.StreamSource = ms;
                    bi.EndInit();
                    bi.Freeze();
                }
                return bi;
            }
            catch
            {
                return null;
            }
        }

        private static DrawingBrush CreateCheckerboardBrush()
        {
            DrawingGroup group = new DrawingGroup();
            group.Children.Add(new GeometryDrawing(
                new SolidColorBrush(Color.FromRgb(26, 34, 52)),
                null,
                new RectangleGeometry(new Rect(0, 0, 16, 16))));

            GeometryGroup lightSquares = new GeometryGroup();
            lightSquares.Children.Add(new RectangleGeometry(new Rect(0, 0, 8, 8)));
            lightSquares.Children.Add(new RectangleGeometry(new Rect(8, 8, 8, 8)));
            group.Children.Add(new GeometryDrawing(
                new SolidColorBrush(Color.FromRgb(38, 49, 72)),
                null,
                lightSquares));

            DrawingBrush brush = new DrawingBrush(group);
            brush.Viewport = new Rect(0, 0, 16, 16);
            brush.ViewportUnits = BrushMappingMode.Absolute;
            brush.TileMode = TileMode.Tile;
            brush.Freeze();
            return brush;
        }

        private static string FormatEta(double seconds)
        {
            if (seconds < 1.0) return "<1 sec";
            if (seconds < 60.0) return string.Format(CultureInfo.InvariantCulture, "{0:0} sec", seconds);
            if (seconds < 3600.0)
            {
                int m = (int)(seconds / 60.0);
                int s = (int)(seconds % 60.0);
                return string.Format("{0}m {1}s", m, s);
            }
            int h = (int)(seconds / 3600.0);
            int remM = (int)((seconds % 3600.0) / 60.0);
            return string.Format("{0}h {1}m", h, remM);
        }
    }
}
