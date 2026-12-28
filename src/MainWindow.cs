using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

namespace MediaForge
{
    public sealed class MainWindow : Window
    {
        private readonly ObservableCollection<QueueItem> _items = new ObservableCollection<QueueItem>();
        private readonly HashSet<string> _knownPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private ICollectionView _itemsView;

        // Runtime batch state
        private bool _isRunning;
        private bool _isPaused;
        private CancellationTokenSource _batchCts;
        private ManualResetEventSlim _pauseGate;
        private Stopwatch _batchWatch;
        private string _activeFilter = "All";

        // Header & status badges
        private Border _gpuBadge;
        private TextBlock _gpuBadgeText;
        private TextBlock _queueSummaryHeader;

        // Filter tabs & search
        private TextBox _searchBox;
        private Button _tabAll, _tabPhotos, _tabVideos, _tabDone, _tabSkipped, _tabFailed;

        // Queue UI
        private ListView _queueList;
        private Border _dropPlaceholder;

        // Sidebar controls
        private CheckBox _chkProcessPhotos;
        private CheckBox _chkIgnoreAlphaNoise;
        private CheckBox _chkProcessVideos;
        private ComboBox _cmbVideoCodec;
        private CheckBox _chkPreferGpu;
        private CheckBox _chkLosslessRemux;

        private ComboBox _cmbCompMode;
        private StackPanel _panelPercent;
        private Slider _sliderPercent;
        private TextBlock _txtPercentValue;

        private StackPanel _panelPerFile;
        private TextBox _txtPhotoMaxVal;
        private ComboBox _cmbPhotoMaxUnit;
        private TextBox _txtVideoMaxVal;
        private ComboBox _cmbVideoMaxUnit;
        private CheckBox _chkSkipUnderTarget;

        private StackPanel _panelBatchBudget;
        private TextBox _txtBatchBudgetVal;
        private ComboBox _cmbBatchBudgetUnit;
        private TextBlock _txtBatchBudgetReadout;

        private StackPanel _panelSmartQuality;
        private ComboBox _cmbQualityPreset;

        private ComboBox _cmbMaxPhotoRes;
        private ComboBox _cmbMaxVideoRes;
        private CheckBox _chkPreserveTimestamps;
        private CheckBox _chkStripMetadata;
        private CheckBox _chkCrashSafeResume;

        private ComboBox _cmbOutputMode;
        private Grid _panelOutputFolder;
        private TextBox _txtOutputFolder;
        private TextBlock _txtOutputModeHint;

        // Bottom execution bar
        private TextBlock _txtProgressStats;
        private ProgressBar _progressBar;
        private Button _btnStart;
        private Button _btnPause;
        private Button _btnCancel;
        private Button _btnOpenOut;
        private Button _btnPreview;
        private Button _btnClearDone;
        private Button _btnClearAll;

        public MainWindow(string[] startupArgs)
        {
            Title = "MediaForge — Batch Photo & Video Converter + Smart Compressor";
            Width = 1280;
            Height = 800;
            MinWidth = 1020;
            MinHeight = 660;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Theme.Bg;
            Foreground = Theme.TextPrimary;
            FontFamily = new FontFamily("Segoe UI");
            AllowDrop = true;

            BuildUi();
            SetupCollectionView();
            WireEvents();

            Loaded += delegate
            {
                BeginHardwareProbe();
                if (startupArgs != null && startupArgs.Length > 0)
                {
                    AddPathsAsync(startupArgs);
                }
            };

            Closing += delegate(object sender, CancelEventArgs e)
            {
                if (_isRunning)
                {
                    MessageBoxResult res = MessageBox.Show(
                        this,
                        "A batch job is currently running. Stop it and close MediaForge?",
                        "MediaForge",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Warning);
                    if (res != MessageBoxResult.Yes)
                    {
                        e.Cancel = true;
                        return;
                    }
                    CancelBatch();
                }
                FfmpegRuntime.KillAllActiveProcesses();
            };
        }

        private void BuildUi()
        {
            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Body
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Bottom execution bar

            // === TOP HEADER BAR ===
            Border header = new Border();
            header.Background = Theme.Surface;
            header.BorderBrush = Theme.Border;
            header.BorderThickness = new Thickness(0, 0, 0, 1);
            header.Padding = new Thickness(18, 11, 18, 11);

            DockPanel headerDock = new DockPanel();
            headerDock.LastChildFill = true;

            // Left Brand + GPU Pill
            StackPanel brandPanel = new StackPanel();
            brandPanel.Orientation = Orientation.Horizontal;
            brandPanel.VerticalAlignment = VerticalAlignment.Center;

            Border logoBox = new Border();
            logoBox.Width = 32;
            logoBox.Height = 32;
            logoBox.CornerRadius = new CornerRadius(8);
            logoBox.Background = Theme.Primary;
            logoBox.Margin = new Thickness(0, 0, 10, 0);
            logoBox.Child = Theme.CreateIcon(IconKind.Sparkle, 18, Brushes.White);
            brandPanel.Children.Add(logoBox);

            StackPanel titleText = new StackPanel();
            titleText.VerticalAlignment = VerticalAlignment.Center;
            TextBlock appTitle = new TextBlock();
            appTitle.Text = "MediaForge";
            appTitle.FontSize = 16.5;
            appTitle.FontWeight = FontWeights.Bold;
            appTitle.Foreground = Theme.TextPrimary;
            titleText.Children.Add(appTitle);

            TextBlock appSub = new TextBlock();
            appSub.Text = "Smart Batch Photo (JPG/PNG Alpha) & Video (MP4) Compressor";
            appSub.FontSize = 11.2;
            appSub.Foreground = Theme.TextMuted;
            titleText.Children.Add(appSub);
            brandPanel.Children.Add(titleText);

            _gpuBadge = new Border();
            _gpuBadge.Background = Theme.Elevated;
            _gpuBadge.BorderBrush = Theme.Border;
            _gpuBadge.BorderThickness = new Thickness(1);
            _gpuBadge.CornerRadius = new CornerRadius(12);
            _gpuBadge.Padding = new Thickness(10, 4, 10, 4);
            _gpuBadge.Margin = new Thickness(16, 0, 0, 0);
            _gpuBadge.VerticalAlignment = VerticalAlignment.Center;

            StackPanel gpuInner = new StackPanel();
            gpuInner.Orientation = Orientation.Horizontal;
            gpuInner.Children.Add(Theme.CreateIcon(IconKind.Bolt, 13, Theme.Warning));
            _gpuBadgeText = new TextBlock();
            _gpuBadgeText.Text = "Probing GPU encoders...";
            _gpuBadgeText.FontSize = 11.5;
            _gpuBadgeText.Foreground = Theme.TextSecondary;
            _gpuBadgeText.Margin = new Thickness(6, 0, 0, 0);
            gpuInner.Children.Add(_gpuBadgeText);
            _gpuBadge.Child = gpuInner;
            brandPanel.Children.Add(_gpuBadge);

            headerDock.Children.Add(brandPanel);

            // Right Toolbar Buttons
            StackPanel toolBtns = new StackPanel();
            toolBtns.Orientation = Orientation.Horizontal;
            toolBtns.HorizontalAlignment = HorizontalAlignment.Right;
            toolBtns.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(toolBtns, Dock.Right);

            Button btnAddFiles = MakeIconButton(IconKind.Plus, "Add Files", Theme.TextPrimary);
            btnAddFiles.Margin = new Thickness(0, 0, 8, 0);
            btnAddFiles.Click += OnAddFilesClick;
            toolBtns.Children.Add(btnAddFiles);

            Button btnAddFolder = MakeIconButton(IconKind.Folder, "Add Folder Tree", Theme.TextPrimary);
            btnAddFolder.Margin = new Thickness(0, 0, 8, 0);
            btnAddFolder.Click += OnAddFolderClick;
            toolBtns.Children.Add(btnAddFolder);

            _btnPreview = MakeIconButton(IconKind.Eye, "Test Sample Preview", Theme.Primary);
            _btnPreview.Margin = new Thickness(0, 0, 8, 0);
            _btnPreview.ToolTip = "Convert 1 selected file into a temporary preview to compare Before/After quality & estimate total batch size";
            _btnPreview.Click += OnSamplePreviewClick;
            toolBtns.Children.Add(_btnPreview);

            _btnClearDone = new Button();
            _btnClearDone.Content = "Clear Done";
            _btnClearDone.Margin = new Thickness(0, 0, 6, 0);
            _btnClearDone.Click += OnClearDoneClick;
            toolBtns.Children.Add(_btnClearDone);

            _btnClearAll = MakeIconButton(IconKind.Trash, "Clear All", Theme.TextMuted);
            _btnClearAll.Click += OnClearAllClick;
            toolBtns.Children.Add(_btnClearAll);

            headerDock.Children.Add(toolBtns);
            header.Child = headerDock;
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            // === MAIN WORKSPACE ===
            Grid body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(390) });

            // Left: Filter Bar + Virtualized Queue
            Grid leftPane = new Grid();
            leftPane.Margin = new Thickness(16, 14, 12, 12);
            leftPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            leftPane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Filter & Search Row
            DockPanel filterRow = new DockPanel();
            filterRow.Margin = new Thickness(0, 0, 0, 10);

            StackPanel tabs = new StackPanel();
            tabs.Orientation = Orientation.Horizontal;
            _tabAll = MakeFilterTab("All (0)", "All", true);
            _tabPhotos = MakeFilterTab("Photos (0)", "Photos", false);
            _tabVideos = MakeFilterTab("Videos (0)", "Videos", false);
            _tabDone = MakeFilterTab("Done (0)", "Done", false);
            _tabSkipped = MakeFilterTab("Skipped (0)", "Skipped", false);
            _tabFailed = MakeFilterTab("Failed (0)", "Failed", false);
            tabs.Children.Add(_tabAll);
            tabs.Children.Add(_tabPhotos);
            tabs.Children.Add(_tabVideos);
            tabs.Children.Add(_tabDone);
            tabs.Children.Add(_tabSkipped);
            tabs.Children.Add(_tabFailed);
            filterRow.Children.Add(tabs);

            StackPanel rightSearch = new StackPanel();
            rightSearch.Orientation = Orientation.Horizontal;
            rightSearch.HorizontalAlignment = HorizontalAlignment.Right;
            DockPanel.SetDock(rightSearch, Dock.Right);

            _queueSummaryHeader = new TextBlock();
            _queueSummaryHeader.Text = "0 files • 0 B";
            _queueSummaryHeader.Foreground = Theme.TextMuted;
            _queueSummaryHeader.FontSize = 11.8;
            _queueSummaryHeader.VerticalAlignment = VerticalAlignment.Center;
            _queueSummaryHeader.Margin = new Thickness(0, 0, 10, 0);
            rightSearch.Children.Add(_queueSummaryHeader);

            _searchBox = new TextBox();
            _searchBox.Width = 175;
            _searchBox.Height = 28;
            _searchBox.ToolTip = "Filter queue by filename or subfolder";
            _searchBox.TextChanged += delegate { if (_itemsView != null) _itemsView.Refresh(); };
            rightSearch.Children.Add(_searchBox);

            filterRow.Children.Add(rightSearch);
            Grid.SetRow(filterRow, 0);
            leftPane.Children.Add(filterRow);

            // Virtualized Queue Container
            Border queueHost = new Border();
            queueHost.Background = Theme.Surface;
            queueHost.BorderBrush = Theme.Border;
            queueHost.BorderThickness = new Thickness(1);
            queueHost.CornerRadius = new CornerRadius(10);
            queueHost.ClipToBounds = true;

            Grid queueGrid = new Grid();
            _queueList = BuildVirtualizedQueueListView();
            queueGrid.Children.Add(_queueList);

            // Empty Drop Placeholder
            _dropPlaceholder = new Border();
            _dropPlaceholder.Background = Theme.Surface;
            _dropPlaceholder.Margin = new Thickness(24);
            _dropPlaceholder.BorderBrush = Theme.Border;
            _dropPlaceholder.BorderThickness = new Thickness(1.5);
            _dropPlaceholder.CornerRadius = new CornerRadius(12);
            _dropPlaceholder.Cursor = Cursors.Hand;
            _dropPlaceholder.MouseLeftButtonUp += delegate { OnAddFolderClick(null, null); };

            StackPanel dropStack = new StackPanel();
            dropStack.HorizontalAlignment = HorizontalAlignment.Center;
            dropStack.VerticalAlignment = VerticalAlignment.Center;
            dropStack.Margin = new Thickness(24);

            Border dropIconBg = new Border();
            dropIconBg.Width = 56;
            dropIconBg.Height = 56;
            dropIconBg.CornerRadius = new CornerRadius(16);
            dropIconBg.Background = Theme.AccentSoft;
            dropIconBg.Margin = new Thickness(0, 0, 0, 14);
            dropIconBg.HorizontalAlignment = HorizontalAlignment.Center;
            dropIconBg.Child = Theme.CreateIcon(IconKind.Folder, 28, Theme.Primary);
            dropStack.Children.Add(dropIconBg);

            TextBlock dropTitle = new TextBlock();
            dropTitle.Text = "Drop thousands of Photos, Videos, or Folder Trees here";
            dropTitle.FontSize = 16;
            dropTitle.FontWeight = FontWeights.SemiBold;
            dropTitle.Foreground = Theme.TextPrimary;
            dropTitle.HorizontalAlignment = HorizontalAlignment.Center;
            dropStack.Children.Add(dropTitle);

            TextBlock dropSub = new TextBlock();
            dropSub.Text = "Opaque photos → JPG  •  Transparent photos → PNG (8-bit alpha quant)  •  All videos → MP4 (GPU accelerated)";
            dropSub.FontSize = 12.2;
            dropSub.Foreground = Theme.TextMuted;
            dropSub.Margin = new Thickness(0, 6, 0, 14);
            dropSub.HorizontalAlignment = HorizontalAlignment.Center;
            dropStack.Children.Add(dropSub);

            TextBlock dropHint = new TextBlock();
            dropHint.Text = "Supports JPG, PNG, WebP, HEIC, AVIF, JXL, BMP, TIFF, GIF, PSD, SVG, MP4, MKV, MOV, AVI, WebM, FLV, TS, WMV...";
            dropHint.FontSize = 11.2;
            dropHint.Foreground = Theme.TextMuted;
            dropHint.Opacity = 0.8;
            dropHint.HorizontalAlignment = HorizontalAlignment.Center;
            dropStack.Children.Add(dropHint);

            _dropPlaceholder.Child = dropStack;
            queueGrid.Children.Add(_dropPlaceholder);

            queueHost.Child = queueGrid;
            Grid.SetRow(queueHost, 1);
            leftPane.Children.Add(queueHost);

            Grid.SetColumn(leftPane, 0);
            body.Children.Add(leftPane);

            // Right: Scrollable Settings Sidebar
            ScrollViewer sidebarScroll = new ScrollViewer();
            sidebarScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sidebarScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            sidebarScroll.Margin = new Thickness(0, 14, 16, 12);

            StackPanel sideStack = new StackPanel();
            sideStack.Children.Add(BuildMediaFormatCard());
            sideStack.Children.Add(BuildCompressionTargetCard());
            sideStack.Children.Add(BuildResolutionMetadataCard());
            sideStack.Children.Add(BuildOutputDestinationCard());

            sidebarScroll.Content = sideStack;
            Grid.SetColumn(sidebarScroll, 1);
            body.Children.Add(sidebarScroll);

            Grid.SetRow(body, 1);
            root.Children.Add(body);

            // === BOTTOM EXECUTION BAR ===
            Border footer = new Border();
            footer.Background = Theme.Surface;
            footer.BorderBrush = Theme.Border;
            footer.BorderThickness = new Thickness(0, 1, 0, 0);
            footer.Padding = new Thickness(18, 12, 18, 12);

            Grid footGrid = new Grid();
            footGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel progStack = new StackPanel();
            progStack.VerticalAlignment = VerticalAlignment.Center;
            progStack.Margin = new Thickness(0, 0, 18, 0);

            _txtProgressStats = new TextBlock();
            _txtProgressStats.Text = "Ready — Drop files or folders to begin.";
            _txtProgressStats.FontSize = 12.2;
            _txtProgressStats.Foreground = Theme.TextSecondary;
            _txtProgressStats.Margin = new Thickness(0, 0, 0, 6);
            progStack.Children.Add(_txtProgressStats);

            _progressBar = new ProgressBar();
            _progressBar.Minimum = 0;
            _progressBar.Maximum = 100;
            _progressBar.Value = 0;
            _progressBar.Height = 8;
            progStack.Children.Add(_progressBar);

            Grid.SetColumn(progStack, 0);
            footGrid.Children.Add(progStack);

            StackPanel actionBtns = new StackPanel();
            actionBtns.Orientation = Orientation.Horizontal;
            actionBtns.VerticalAlignment = VerticalAlignment.Center;

            _btnOpenOut = MakeIconButton(IconKind.External, "Open Output", Theme.TextSecondary);
            _btnOpenOut.Margin = new Thickness(0, 0, 8, 0);
            _btnOpenOut.Click += OnOpenOutputFolderClick;
            actionBtns.Children.Add(_btnOpenOut);

            _btnPause = MakeIconButton(IconKind.Pause, "Pause", Theme.TextPrimary);
            _btnPause.Margin = new Thickness(0, 0, 8, 0);
            _btnPause.IsEnabled = false;
            _btnPause.Click += OnPauseResumeClick;
            actionBtns.Children.Add(_btnPause);

            _btnCancel = new Button();
            _btnCancel.Content = "Cancel";
            _btnCancel.Style = (Style)Application.Current.FindResource("DangerButton");
            _btnCancel.Margin = new Thickness(0, 0, 8, 0);
            _btnCancel.IsEnabled = false;
            _btnCancel.Click += OnCancelClick;
            actionBtns.Children.Add(_btnCancel);

            _btnStart = new Button();
            _btnStart.Style = (Style)Application.Current.FindResource("PrimaryButton");
            _btnStart.MinWidth = 148;
            StackPanel startContent = new StackPanel();
            startContent.Orientation = Orientation.Horizontal;
            startContent.Children.Add(Theme.CreateIcon(IconKind.Play, 13, Brushes.White));
            TextBlock startTxt = new TextBlock();
            startTxt.Text = "Start Batch";
            startTxt.Margin = new Thickness(7, 0, 0, 0);
            startContent.Children.Add(startTxt);
            _btnStart.Content = startContent;
            _btnStart.Click += OnStartBatchClick;
            actionBtns.Children.Add(_btnStart);

            Grid.SetColumn(actionBtns, 1);
            footGrid.Children.Add(actionBtns);

            footer.Child = footGrid;
            Grid.SetRow(footer, 2);
            root.Children.Add(footer);

            Content = root;
        }

        private ListView BuildVirtualizedQueueListView()
        {
            ListView lv = new ListView();
            lv.Background = Brushes.Transparent;
            lv.BorderThickness = new Thickness(0);
            lv.Foreground = Theme.TextPrimary;
            lv.SelectionMode = SelectionMode.Extended;
            VirtualizingStackPanel.SetIsVirtualizing(lv, true);
            VirtualizingStackPanel.SetVirtualizationMode(lv, VirtualizationMode.Recycling);
            ScrollViewer.SetIsDeferredScrollingEnabled(lv, true);

            GridView gv = new GridView();

            GridViewColumn cType = new GridViewColumn();
            cType.Header = "Type";
            cType.Width = 66;
            cType.CellTemplate = ParseTemplate(@"
                <DataTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"">
                    <Border Background=""#1C2436"" BorderBrush=""{Binding KindBrush}"" BorderThickness=""1"" CornerRadius=""4"" Padding=""5,1"" HorizontalAlignment=""Left"">
                        <TextBlock Text=""{Binding KindBadge}"" Foreground=""{Binding KindBrush}"" FontSize=""10"" FontWeight=""Bold""/>
                    </Border>
                </DataTemplate>");
            gv.Columns.Add(cType);

            GridViewColumn cFile = new GridViewColumn();
            cFile.Header = "File & Relative Subfolder";
            cFile.Width = 225;
            cFile.CellTemplate = ParseTemplate(@"
                <DataTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"">
                    <TextBlock Text=""{Binding DisplayLocation}"" ToolTip=""{Binding SourcePath}"" Foreground=""#F8FAFC"" FontSize=""12"" TextTrimming=""CharacterEllipsis""/>
                </DataTemplate>");
            gv.Columns.Add(cFile);

            GridViewColumn cOrig = new GridViewColumn();
            cOrig.Header = "Original";
            cOrig.Width = 80;
            cOrig.CellTemplate = ParseTemplate(@"
                <DataTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"">
                    <TextBlock Text=""{Binding OriginalSizeText}"" Foreground=""#CBD5E1"" FontSize=""11.8""/>
                </DataTemplate>");
            gv.Columns.Add(cOrig);

            GridViewColumn cTarget = new GridViewColumn();
            cTarget.Header = "Target";
            cTarget.Width = 104;
            cTarget.CellTemplate = ParseTemplate(@"
                <DataTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"">
                    <TextBlock Text=""{Binding TargetText}"" Foreground=""#94A3B8"" FontSize=""11.5"" TextTrimming=""CharacterEllipsis""/>
                </DataTemplate>");
            gv.Columns.Add(cTarget);

            GridViewColumn cStatus = new GridViewColumn();
            cStatus.Header = "Status";
            cStatus.Width = 108;
            cStatus.CellTemplate = ParseTemplate(@"
                <DataTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"">
                    <TextBlock Text=""{Binding StatusText}"" Foreground=""{Binding StatusBrush}"" FontSize=""11.8"" FontWeight=""SemiBold""/>
                </DataTemplate>");
            gv.Columns.Add(cStatus);

            GridViewColumn cOut = new GridViewColumn();
            cOut.Header = "Output & Size";
            cOut.Width = 215;
            cOut.CellTemplate = ParseTemplate(@"
                <DataTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"">
                    <StackPanel Orientation=""Horizontal"">
                        <TextBlock Text=""{Binding OutputSizeText}"" Foreground=""#F8FAFC"" FontWeight=""SemiBold"" FontSize=""11.8"" Margin=""0,0,6,0""/>
                        <TextBlock Text=""{Binding OutputSummary}"" ToolTip=""{Binding OutputSummary}"" Foreground=""#94A3B8"" FontSize=""11.2"" TextTrimming=""CharacterEllipsis""/>
                    </StackPanel>
                </DataTemplate>");
            gv.Columns.Add(cOut);

            GridViewColumn cSaved = new GridViewColumn();
            cSaved.Header = "Saved";
            cSaved.Width = 68;
            cSaved.CellTemplate = ParseTemplate(@"
                <DataTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"">
                    <TextBlock Text=""{Binding SavingsText}"" Foreground=""{Binding SavingsBrush}"" FontWeight=""SemiBold"" FontSize=""11.8""/>
                </DataTemplate>");
            gv.Columns.Add(cSaved);

            lv.View = gv;
            lv.MouseDoubleClick += delegate
            {
                QueueItem sel = lv.SelectedItem as QueueItem;
                if (sel != null && !string.IsNullOrEmpty(sel.OutputPath) && File.Exists(sel.OutputPath))
                {
                    try { Process.Start(new ProcessStartInfo(sel.OutputPath) { UseShellExecute = true }); } catch { }
                }
            };
            return lv;
        }

        private Border BuildMediaFormatCard()
        {
            StackPanel sp = new StackPanel();

            _chkProcessPhotos = new CheckBox();
            _chkProcessPhotos.Content = "Process Photos (Opaque → JPG, Alpha → PNG)";
            _chkProcessPhotos.IsChecked = true;
            _chkProcessPhotos.FontWeight = FontWeights.SemiBold;
            sp.Children.Add(_chkProcessPhotos);

            _chkIgnoreAlphaNoise = new CheckBox();
            _chkIgnoreAlphaNoise.Content = "Treat near-opaque alpha noise (α ≥ 253) as JPG";
            _chkIgnoreAlphaNoise.IsChecked = true;
            _chkIgnoreAlphaNoise.Margin = new Thickness(20, 2, 0, 8);
            _chkIgnoreAlphaNoise.ToolTip = "Converts exported RGBA PNG/WebP files with invisible 99% opacity noise cleanly into compact JPGs";
            sp.Children.Add(_chkIgnoreAlphaNoise);

            _chkProcessVideos = new CheckBox();
            _chkProcessVideos.Content = "Process Videos (All formats → MP4)";
            _chkProcessVideos.IsChecked = true;
            _chkProcessVideos.FontWeight = FontWeights.SemiBold;
            sp.Children.Add(_chkProcessVideos);

            Grid codecRow = new Grid();
            codecRow.Margin = new Thickness(20, 4, 0, 4);
            codecRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            codecRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            TextBlock lblCodec = new TextBlock();
            lblCodec.Text = "Video Codec:";
            lblCodec.Foreground = Theme.TextMuted;
            lblCodec.FontSize = 11.8;
            lblCodec.VerticalAlignment = VerticalAlignment.Center;
            lblCodec.Margin = new Thickness(0, 0, 8, 0);
            Grid.SetColumn(lblCodec, 0);
            codecRow.Children.Add(lblCodec);

            _cmbVideoCodec = new ComboBox();
            _cmbVideoCodec.Items.Add("H.264 / AVC (Universal MP4)");
            _cmbVideoCodec.Items.Add("H.265 / HEVC (50% Smaller MP4)");
            _cmbVideoCodec.SelectedIndex = 0;
            Grid.SetColumn(_cmbVideoCodec, 1);
            codecRow.Children.Add(_cmbVideoCodec);
            sp.Children.Add(codecRow);

            _chkPreferGpu = new CheckBox();
            _chkPreferGpu.Content = "GPU Hardware Acceleration (with CPU fallback)";
            _chkPreferGpu.IsChecked = true;
            _chkPreferGpu.Margin = new Thickness(20, 3, 0, 2);
            sp.Children.Add(_chkPreferGpu);

            _chkLosslessRemux = new CheckBox();
            _chkLosslessRemux.Content = "Instant Lossless Remux (H.264 & under target)";
            _chkLosslessRemux.IsChecked = true;
            _chkLosslessRemux.Margin = new Thickness(20, 2, 0, 0);
            sp.Children.Add(_chkLosslessRemux);

            return MakeSettingsCard("1. FORMAT ROUTING & ENCODING", sp);
        }

        private Border BuildCompressionTargetCard()
        {
            StackPanel sp = new StackPanel();

            _cmbCompMode = new ComboBox();
            _cmbCompMode.Items.Add("Target Percentage (% of original)");
            _cmbCompMode.Items.Add("Per-File Max Size (Photo KB & Video MB)");
            _cmbCompMode.Items.Add("Total Batch Budget (Fit all files into size)");
            _cmbCompMode.Items.Add("Smart Visual Quality (No strict byte cap)");
            _cmbCompMode.SelectedIndex = 0;
            _cmbCompMode.Margin = new Thickness(0, 0, 0, 8);
            sp.Children.Add(_cmbCompMode);

            // Panel 0: Percentage
            _panelPercent = new StackPanel();
            DockPanel pctHeader = new DockPanel();
            TextBlock pctLbl = new TextBlock();
            pctLbl.Text = "Target size ratio:";
            pctLbl.Foreground = Theme.TextMuted;
            pctLbl.FontSize = 11.8;
            pctHeader.Children.Add(pctLbl);

            _txtPercentValue = new TextBlock();
            _txtPercentValue.Text = "50% of original";
            _txtPercentValue.Foreground = Theme.Primary;
            _txtPercentValue.FontWeight = FontWeights.SemiBold;
            _txtPercentValue.FontSize = 12;
            _txtPercentValue.HorizontalAlignment = HorizontalAlignment.Right;
            DockPanel.SetDock(_txtPercentValue, Dock.Right);
            pctHeader.Children.Add(_txtPercentValue);
            _panelPercent.Children.Add(pctHeader);

            _sliderPercent = new Slider();
            _sliderPercent.Minimum = 10;
            _sliderPercent.Maximum = 95;
            _sliderPercent.Value = 50;
            _sliderPercent.TickFrequency = 5;
            _sliderPercent.IsSnapToTickEnabled = true;
            _sliderPercent.Margin = new Thickness(0, 6, 0, 2);
            _panelPercent.Children.Add(_sliderPercent);
            sp.Children.Add(_panelPercent);

            // Panel 1: Per-File Max Size
            _panelPerFile = new StackPanel();
            _panelPerFile.Visibility = Visibility.Collapsed;

            Grid pfGrid = new Grid();
            pfGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
            pfGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            pfGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
            pfGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            pfGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(6) });
            pfGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            TextBlock lblPhMax = new TextBlock { Text = "Photo Max:", Foreground = Theme.TextMuted, VerticalAlignment = VerticalAlignment.Center, FontSize = 11.8 };
            Grid.SetRow(lblPhMax, 0); Grid.SetColumn(lblPhMax, 0); pfGrid.Children.Add(lblPhMax);

            _txtPhotoMaxVal = new TextBox { Text = "500", Margin = new Thickness(0, 0, 6, 0) };
            Grid.SetRow(_txtPhotoMaxVal, 0); Grid.SetColumn(_txtPhotoMaxVal, 1); pfGrid.Children.Add(_txtPhotoMaxVal);

            _cmbPhotoMaxUnit = new ComboBox();
            _cmbPhotoMaxUnit.Items.Add("KB");
            _cmbPhotoMaxUnit.Items.Add("MB");
            _cmbPhotoMaxUnit.SelectedIndex = 0;
            Grid.SetRow(_cmbPhotoMaxUnit, 0); Grid.SetColumn(_cmbPhotoMaxUnit, 2); pfGrid.Children.Add(_cmbPhotoMaxUnit);

            TextBlock lblVidMax = new TextBlock { Text = "Video Max:", Foreground = Theme.TextMuted, VerticalAlignment = VerticalAlignment.Center, FontSize = 11.8 };
            Grid.SetRow(lblVidMax, 2); Grid.SetColumn(lblVidMax, 0); pfGrid.Children.Add(lblVidMax);

            _txtVideoMaxVal = new TextBox { Text = "25", Margin = new Thickness(0, 0, 6, 0) };
            Grid.SetRow(_txtVideoMaxVal, 2); Grid.SetColumn(_txtVideoMaxVal, 1); pfGrid.Children.Add(_txtVideoMaxVal);

            _cmbVideoMaxUnit = new ComboBox();
            _cmbVideoMaxUnit.Items.Add("MB");
            _cmbVideoMaxUnit.Items.Add("GB");
            _cmbVideoMaxUnit.SelectedIndex = 0;
            Grid.SetRow(_cmbVideoMaxUnit, 2); Grid.SetColumn(_cmbVideoMaxUnit, 2); pfGrid.Children.Add(_cmbVideoMaxUnit);

            _panelPerFile.Children.Add(pfGrid);

            _chkSkipUnderTarget = new CheckBox();
            _chkSkipUnderTarget.Content = "Skip re-encoding files already under target & format";
            _chkSkipUnderTarget.IsChecked = true;
            _chkSkipUnderTarget.Margin = new Thickness(0, 8, 0, 0);
            _panelPerFile.Children.Add(_chkSkipUnderTarget);
            sp.Children.Add(_panelPerFile);

            // Panel 2: Total Batch Budget
            _panelBatchBudget = new StackPanel();
            _panelBatchBudget.Visibility = Visibility.Collapsed;

            Grid bbGrid = new Grid();
            bbGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
            bbGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bbGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });

            TextBlock lblBb = new TextBlock { Text = "Total Limit:", Foreground = Theme.TextMuted, VerticalAlignment = VerticalAlignment.Center, FontSize = 11.8 };
            Grid.SetColumn(lblBb, 0); bbGrid.Children.Add(lblBb);

            _txtBatchBudgetVal = new TextBox { Text = "500", Margin = new Thickness(0, 0, 6, 0) };
            Grid.SetColumn(_txtBatchBudgetVal, 1); bbGrid.Children.Add(_txtBatchBudgetVal);

            _cmbBatchBudgetUnit = new ComboBox();
            _cmbBatchBudgetUnit.Items.Add("MB");
            _cmbBatchBudgetUnit.Items.Add("GB");
            _cmbBatchBudgetUnit.SelectedIndex = 0;
            Grid.SetColumn(_cmbBatchBudgetUnit, 2); bbGrid.Children.Add(_cmbBatchBudgetUnit);

            _panelBatchBudget.Children.Add(bbGrid);

            _txtBatchBudgetReadout = new TextBlock();
            _txtBatchBudgetReadout.Text = "Distributes budget proportionally with live slack recycling.";
            _txtBatchBudgetReadout.Foreground = Theme.TextMuted;
            _txtBatchBudgetReadout.FontSize = 11.2;
            _txtBatchBudgetReadout.TextWrapping = TextWrapping.Wrap;
            _txtBatchBudgetReadout.Margin = new Thickness(0, 6, 0, 0);
            _panelBatchBudget.Children.Add(_txtBatchBudgetReadout);
            sp.Children.Add(_panelBatchBudget);

            // Panel 3: Smart Quality
            _panelSmartQuality = new StackPanel();
            _panelSmartQuality.Visibility = Visibility.Collapsed;

            _cmbQualityPreset = new ComboBox();
            _cmbQualityPreset.Items.Add("Visually Lossless (JPG Q88 / Video CRF 20)");
            _cmbQualityPreset.Items.Add("Balanced (JPG Q80 / Video CRF 23)");
            _cmbQualityPreset.Items.Add("Compact (JPG Q72 / Video CRF 27)");
            _cmbQualityPreset.SelectedIndex = 1;
            _panelSmartQuality.Children.Add(_cmbQualityPreset);
            sp.Children.Add(_panelSmartQuality);

            return MakeSettingsCard("2. COMPRESSION TARGET", sp);
        }

        private Border BuildResolutionMetadataCard()
        {
            StackPanel sp = new StackPanel();

            Grid resGrid = new Grid();
            resGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(104) });
            resGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            resGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            resGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(6) });
            resGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            TextBlock lblPhRes = new TextBlock { Text = "Photo Max Edge:", Foreground = Theme.TextMuted, VerticalAlignment = VerticalAlignment.Center, FontSize = 11.8 };
            Grid.SetRow(lblPhRes, 0); Grid.SetColumn(lblPhRes, 0); resGrid.Children.Add(lblPhRes);

            _cmbMaxPhotoRes = new ComboBox();
            _cmbMaxPhotoRes.Items.Add("Original (No Limit)");
            _cmbMaxPhotoRes.Items.Add("4K (3840 px)");
            _cmbMaxPhotoRes.Items.Add("2K (2560 px)");
            _cmbMaxPhotoRes.Items.Add("Full HD (1920 px)");
            _cmbMaxPhotoRes.Items.Add("1600 px");
            _cmbMaxPhotoRes.Items.Add("1280 px");
            _cmbMaxPhotoRes.SelectedIndex = 0;
            Grid.SetRow(_cmbMaxPhotoRes, 0); Grid.SetColumn(_cmbMaxPhotoRes, 1); resGrid.Children.Add(_cmbMaxPhotoRes);

            TextBlock lblVidRes = new TextBlock { Text = "Video Max Res:", Foreground = Theme.TextMuted, VerticalAlignment = VerticalAlignment.Center, FontSize = 11.8 };
            Grid.SetRow(lblVidRes, 2); Grid.SetColumn(lblVidRes, 0); resGrid.Children.Add(lblVidRes);

            _cmbMaxVideoRes = new ComboBox();
            _cmbMaxVideoRes.Items.Add("Original (No Limit)");
            _cmbMaxVideoRes.Items.Add("4K (2160p)");
            _cmbMaxVideoRes.Items.Add("1440p");
            _cmbMaxVideoRes.Items.Add("1080p");
            _cmbMaxVideoRes.Items.Add("720p");
            _cmbMaxVideoRes.Items.Add("480p");
            _cmbMaxVideoRes.SelectedIndex = 0;
            Grid.SetRow(_cmbMaxVideoRes, 2); Grid.SetColumn(_cmbMaxVideoRes, 1); resGrid.Children.Add(_cmbMaxVideoRes);

            sp.Children.Add(resGrid);

            _chkPreserveTimestamps = new CheckBox();
            _chkPreserveTimestamps.Content = "Preserve original Date Created / Modified timestamps";
            _chkPreserveTimestamps.IsChecked = true;
            _chkPreserveTimestamps.Margin = new Thickness(0, 9, 0, 2);
            sp.Children.Add(_chkPreserveTimestamps);

            _chkStripMetadata = new CheckBox();
            _chkStripMetadata.Content = "Strip EXIF & GPS metadata (auto-rotates first)";
            _chkStripMetadata.IsChecked = true;
            sp.Children.Add(_chkStripMetadata);

            _chkCrashSafeResume = new CheckBox();
            _chkCrashSafeResume.Content = "Crash-Safe Resume (skip already completed files)";
            _chkCrashSafeResume.IsChecked = true;
            sp.Children.Add(_chkCrashSafeResume);

            return MakeSettingsCard("3. RESOLUTION, METADATA & RESUME", sp);
        }

        private Border BuildOutputDestinationCard()
        {
            StackPanel sp = new StackPanel();

            _cmbOutputMode = new ComboBox();
            _cmbOutputMode.Items.Add("Separate Output Folder (Mirror Subfolders)");
            _cmbOutputMode.Items.Add("Save Next to Originals");
            _cmbOutputMode.Items.Add("Replace Originals (Move to Recycle Bin)");
            _cmbOutputMode.SelectedIndex = 0;
            _cmbOutputMode.Margin = new Thickness(0, 0, 0, 8);
            sp.Children.Add(_cmbOutputMode);

            _panelOutputFolder = new Grid();
            _panelOutputFolder.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _panelOutputFolder.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _txtOutputFolder = new TextBox();
            _txtOutputFolder.Text = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                "MediaForge_Output");
            _txtOutputFolder.Margin = new Thickness(0, 0, 6, 0);
            Grid.SetColumn(_txtOutputFolder, 0);
            _panelOutputFolder.Children.Add(_txtOutputFolder);

            Button btnBrowse = new Button();
            btnBrowse.Content = "Browse...";
            btnBrowse.Click += OnBrowseOutputFolderClick;
            Grid.SetColumn(btnBrowse, 1);
            _panelOutputFolder.Children.Add(btnBrowse);

            sp.Children.Add(_panelOutputFolder);

            _txtOutputModeHint = new TextBlock();
            _txtOutputModeHint.Text = "Originals stay untouched; nested subfolders are mirrored cleanly.";
            _txtOutputModeHint.Foreground = Theme.TextMuted;
            _txtOutputModeHint.FontSize = 11.2;
            _txtOutputModeHint.TextWrapping = TextWrapping.Wrap;
            _txtOutputModeHint.Margin = new Thickness(0, 6, 0, 0);
            sp.Children.Add(_txtOutputModeHint);

            return MakeSettingsCard("4. OUTPUT & ORIGINALS", sp);
        }

        private void SetupCollectionView()
        {
            _itemsView = CollectionViewSource.GetDefaultView(_items);
            _itemsView.Filter = delegate(object obj)
            {
                QueueItem it = obj as QueueItem;
                if (it == null) return false;

                if (_activeFilter == "Photos" && it.Kind != MediaKind.Photo) return false;
                if (_activeFilter == "Videos" && it.Kind != MediaKind.Video) return false;
                if (_activeFilter == "Done" && it.Status != ItemStatus.Done) return false;
                if (_activeFilter == "Skipped" && it.Status != ItemStatus.Skipped) return false;
                if (_activeFilter == "Failed" && it.Status != ItemStatus.Failed) return false;

                string q = _searchBox != null ? (_searchBox.Text ?? string.Empty).Trim() : string.Empty;
                if (q.Length > 0)
                {
                    if (it.DisplayLocation.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                        && (it.OutputSummary == null || it.OutputSummary.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0))
                    {
                        return false;
                    }
                }
                return true;
            };
            _queueList.ItemsSource = _itemsView;
        }

        private void WireEvents()
        {
            PreviewDragOver += delegate(object s, DragEventArgs e)
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    e.Effects = DragDropEffects.Copy;
                    e.Handled = true;
                }
            };

            Drop += delegate(object s, DragEventArgs e)
            {
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                string[] paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (paths != null && paths.Length > 0)
                {
                    AddPathsAsync(paths);
                }
            };

            _cmbCompMode.SelectionChanged += delegate
            {
                int idx = _cmbCompMode.SelectedIndex;
                _panelPercent.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;
                _panelPerFile.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
                _panelBatchBudget.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
                _panelSmartQuality.Visibility = idx == 3 ? Visibility.Visible : Visibility.Collapsed;
                RefreshTargetLabels();
            };

            _sliderPercent.ValueChanged += delegate
            {
                _txtPercentValue.Text = string.Format("{0:0}% of original", _sliderPercent.Value);
                RefreshTargetLabels();
            };

            _txtPhotoMaxVal.TextChanged += delegate { RefreshTargetLabels(); };
            _cmbPhotoMaxUnit.SelectionChanged += delegate { RefreshTargetLabels(); };
            _txtVideoMaxVal.TextChanged += delegate { RefreshTargetLabels(); };
            _cmbVideoMaxUnit.SelectionChanged += delegate { RefreshTargetLabels(); };
            _txtBatchBudgetVal.TextChanged += delegate { RefreshTargetLabels(); };
            _cmbBatchBudgetUnit.SelectionChanged += delegate { RefreshTargetLabels(); };
            _cmbQualityPreset.SelectionChanged += delegate { RefreshTargetLabels(); };

            _cmbOutputMode.SelectionChanged += delegate
            {
                int idx = _cmbOutputMode.SelectedIndex;
                _panelOutputFolder.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (idx == 0)
                {
                    _txtOutputModeHint.Text = "Originals stay untouched; nested subfolders are mirrored cleanly.";
                    _txtOutputModeHint.Foreground = Theme.TextMuted;
                }
                else if (idx == 1)
                {
                    _txtOutputModeHint.Text = "Writes beside source files (appends _compressed if filename matches).";
                    _txtOutputModeHint.Foreground = Theme.TextMuted;
                }
                else
                {
                    _txtOutputModeHint.Text = "Verifies output first, then moves original files safely to Windows Recycle Bin.";
                    _txtOutputModeHint.Foreground = Theme.Warning;
                }
            };
        }

        private void BeginHardwareProbe()
        {
            Task.Run(delegate
            {
                try
                {
                    GpuCapabilities caps = FfmpegRuntime.ProbeCapabilities();
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _gpuBadgeText.Text = caps.FriendlySummary;
                        if (caps.HasAnyHardwareEncoder)
                        {
                            _gpuBadge.Background = Theme.SuccessSoft;
                            _gpuBadge.BorderBrush = Theme.Success;
                            _gpuBadgeText.Foreground = Theme.Success;
                        }
                        else
                        {
                            _gpuBadge.Background = Theme.Elevated;
                            _gpuBadge.BorderBrush = Theme.Border;
                            _gpuBadgeText.Foreground = Theme.TextSecondary;
                        }
                    }));
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _gpuBadgeText.Text = "FFmpeg init error: " + ex.Message;
                        _gpuBadge.Background = Theme.DangerSoft;
                        _gpuBadge.BorderBrush = Theme.Danger;
                    }));
                }
            });
        }

        private void AddPathsAsync(string[] rawPaths)
        {
            if (rawPaths == null || rawPaths.Length == 0) return;

            // Sensible default output folder when dropping a folder for the first time
            if (_items.Count == 0 && rawPaths.Length == 1 && Directory.Exists(rawPaths[0]))
            {
                string defaultOut = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                    "MediaForge_Output");
                if (string.Equals(_txtOutputFolder.Text, defaultOut, StringComparison.OrdinalIgnoreCase))
                {
                    _txtOutputFolder.Text = rawPaths[0].TrimEnd('\\', '/') + "_MediaForge";
                }
            }

            _txtProgressStats.Text = "Scanning files & folders...";
            HashSet<string> snapshot = new HashSet<string>(_knownPaths, StringComparer.OrdinalIgnoreCase);

            Task.Run(delegate
            {
                List<QueueItem> found = BatchCoordinator.ScanInputs(rawPaths, snapshot, delegate(int count)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _txtProgressStats.Text = string.Format("Scanning... {0:N0} media files found", count);
                    }));
                }, CancellationToken.None);

                // Batch insert into ObservableCollection in chunks of 250 so 10,000+ files stay silky smooth
                const int chunkSize = 250;
                for (int offset = 0; offset < found.Count; offset += chunkSize)
                {
                    int end = Math.Min(found.Count, offset + chunkSize);
                    int startCopy = offset;
                    Dispatcher.Invoke(new Action(delegate
                    {
                        for (int i = startCopy; i < end; i++)
                        {
                            if (_knownPaths.Add(found[i].SourcePath))
                            {
                                _items.Add(found[i]);
                            }
                        }
                    }));
                }

                Dispatcher.BeginInvoke(new Action(delegate
                {
                    UpdateQueueCounters();
                    RefreshTargetLabels();
                    _txtProgressStats.Text = string.Format(
                        "Added {0:N0} files ({1:N0} total queued) — Ready to start.",
                        found.Count, _items.Count);
                }));
            });
        }

        private void OnAddFilesClick(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dlg = new OpenFileDialog();
            dlg.Title = "Select Photos & Videos";
            dlg.Multiselect = true;
            dlg.Filter = "All Media|*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.gif;*.tif;*.tiff;*.heic;*.heif;*.avif;*.jxl;*.ico;*.tga;*.psd;*.svg;*.mp4;*.mkv;*.mov;*.avi;*.webm;*.wmv;*.flv;*.ts;*.m4v;*.mts;*.m2ts;*.3gp;*.mpg;*.mpeg|All Files|*.*";
            if (dlg.ShowDialog(this) == true && dlg.FileNames.Length > 0)
            {
                AddPathsAsync(dlg.FileNames);
            }
        }

        private void OnAddFolderClick(object sender, RoutedEventArgs e)
        {
            using (System.Windows.Forms.FolderBrowserDialog fbd = new System.Windows.Forms.FolderBrowserDialog())
            {
                fbd.Description = "Select a folder containing photos and/or videos (subfolders are scanned recursively)";
                fbd.ShowNewFolderButton = false;
                if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(fbd.SelectedPath))
                {
                    AddPathsAsync(new string[] { fbd.SelectedPath });
                }
            }
        }

        private void OnBrowseOutputFolderClick(object sender, RoutedEventArgs e)
        {
            using (System.Windows.Forms.FolderBrowserDialog fbd = new System.Windows.Forms.FolderBrowserDialog())
            {
                fbd.Description = "Choose output destination folder (subfolder structure will be mirrored here)";
                fbd.SelectedPath = _txtOutputFolder.Text;
                if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(fbd.SelectedPath))
                {
                    _txtOutputFolder.Text = fbd.SelectedPath;
                }
            }
        }

        private void OnSamplePreviewClick(object sender, RoutedEventArgs e)
        {
            if (_items.Count == 0)
            {
                MessageBox.Show(this, "Add at least one photo or video first to run a Sample Before/After Preview.", "MediaForge", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            QueueItem sample = _queueList.SelectedItem as QueueItem;
            if (sample == null)
            {
                sample = _items[0];
            }

            BatchSettings settings = ReadCurrentSettings();
            List<QueueItem> queueSnap = new List<QueueItem>(_items);

            _btnPreview.IsEnabled = false;
            _txtProgressStats.Text = "Rendering Sample Preview for " + sample.FileName + "...";

            Task.Run(delegate
            {
                try
                {
                    SamplePreviewReport report = BatchCoordinator.RunSamplePreview(sample, queueSnap, settings, CancellationToken.None);
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _btnPreview.IsEnabled = true;
                        _txtProgressStats.Text = "Sample Preview ready.";
                        PreviewDialog dlg = new PreviewDialog(report);
                        dlg.Owner = this;
                        dlg.ShowDialog();
                        try
                        {
                            if (!string.IsNullOrEmpty(report.TempDir) && Directory.Exists(report.TempDir))
                            {
                                Directory.Delete(report.TempDir, true);
                            }
                        }
                        catch { }
                    }));
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _btnPreview.IsEnabled = true;
                        _txtProgressStats.Text = "Sample preview failed.";
                        MessageBox.Show(this, "Sample preview failed:\n" + ex.Message, "MediaForge", MessageBoxButton.OK, MessageBoxImage.Error);
                    }));
                }
            });
        }

        private void OnStartBatchClick(object sender, RoutedEventArgs e)
        {
            if (_isRunning) return;
            if (_items.Count == 0)
            {
                MessageBox.Show(this, "Drop photos, videos, or folders into the queue first.", "MediaForge", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            BatchSettings settings = ReadCurrentSettings();
            if (!settings.ProcessPhotos && !settings.ProcessVideos)
            {
                MessageBox.Show(this, "Enable at least one media type (Photos or Videos) in the sidebar.", "MediaForge", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (settings.OutputMode == OutputMode.ReplaceOriginals)
            {
                MessageBoxResult confirm = MessageBox.Show(
                    this,
                    "Replace Originals mode is active.\n\nEach converted file will be verified first, and the original file will be moved to the Windows Recycle Bin.\n\nContinue?",
                    "Confirm Replace Originals",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (confirm != MessageBoxResult.Yes) return;
            }

            // Reset non-skipped items (or all items if resume is disabled)
            List<QueueItem> runList = new List<QueueItem>(_items);
            for (int i = 0; i < runList.Count; i++)
            {
                runList[i].ResetForRun();
            }
            RefreshTargetLabels();

            _isRunning = true;
            _isPaused = false;
            _batchCts = new CancellationTokenSource();
            _pauseGate = new ManualResetEventSlim(true);
            _batchWatch = Stopwatch.StartNew();

            SetControlsForRunningState(true);
            _progressBar.Value = 0;
            _txtProgressStats.Text = string.Format("Starting batch ({0:N0} items)...", runList.Count);

            long lastUiStatsTick = 0;

            Task.Run(delegate
            {
                BatchRunSummary summary = BatchCoordinator.ExecuteBatch(
                    runList,
                    settings,
                    _pauseGate,
                    _batchCts.Token,
                    delegate(QueueItem item, bool stateChanged)
                    {
                        if (stateChanged)
                        {
                            long now = Environment.TickCount;
                            if (now - lastUiStatsTick >= 220)
                            {
                                lastUiStatsTick = now;
                                Dispatcher.BeginInvoke(new Action(delegate { UpdateQueueCounters(); }));
                            }
                        }
                    },
                    delegate(int done, int total, long origBytes, long outBytes)
                    {
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            double pct = total > 0 ? ((double)done / total) * 100.0 : 0.0;
                            _progressBar.Value = pct;

                            double elapsed = _batchWatch != null ? Math.Max(0.1, _batchWatch.Elapsed.TotalSeconds) : 1.0;
                            double etaSec = done > 0 ? (elapsed / done) * (total - done) : 0.0;
                            long savedBytes = origBytes - outBytes;
                            double savedPct = origBytes > 0 ? ((double)savedBytes / origBytes) * 100.0 : 0.0;

                            _txtProgressStats.Text = string.Format(
                                CultureInfo.InvariantCulture,
                                "{0} {1:N0} / {2:N0}  •  {3} → {4} (Saved {5} / {6:0.0}%)  •  ETA ~{7}",
                                _isPaused ? "[PAUSED]" : "Processing",
                                done, total,
                                QueueItem.FormatBytes(origBytes),
                                QueueItem.FormatBytes(outBytes),
                                QueueItem.FormatBytes(Math.Max(0L, savedBytes)),
                                savedPct,
                                FormatDuration(etaSec));
                        }));
                    });

                Dispatcher.BeginInvoke(new Action(delegate
                {
                    _isRunning = false;
                    _isPaused = false;
                    if (_batchWatch != null) _batchWatch.Stop();
                    SetControlsForRunningState(false);
                    UpdateQueueCounters();
                    if (_itemsView != null) _itemsView.Refresh();
                    _progressBar.Value = summary.CancelledCount > 0 ? _progressBar.Value : 100;

                    long saved = summary.TotalOriginalBytes - summary.TotalOutputBytes;
                    double savedPct = summary.TotalOriginalBytes > 0 ? ((double)saved / summary.TotalOriginalBytes) * 100.0 : 0.0;
                    _txtProgressStats.Text = string.Format(
                        CultureInfo.InvariantCulture,
                        "{0}: {1:N0} done, {2:N0} skipped, {3:N0} failed in {4}  •  {5} → {6} (Saved {7} / {8:0.0}%)",
                        summary.CancelledCount > 0 ? "Cancelled" : "Batch Complete",
                        summary.SucceededCount,
                        summary.SkippedCount,
                        summary.FailedCount,
                        FormatDuration(summary.ElapsedSeconds),
                        QueueItem.FormatBytes(summary.TotalOriginalBytes),
                        QueueItem.FormatBytes(summary.TotalOutputBytes),
                        QueueItem.FormatBytes(Math.Max(0L, saved)),
                        savedPct);
                }));
            });
        }

        private void OnPauseResumeClick(object sender, RoutedEventArgs e)
        {
            if (!_isRunning || _pauseGate == null) return;
            if (!_isPaused)
            {
                _isPaused = true;
                _pauseGate.Reset();
                FfmpegRuntime.SuspendActiveProcesses();
                _btnPause.Content = BuildIconLabel(IconKind.Play, "Resume", Theme.Warning);
                _txtProgressStats.Text = "[PAUSED] Workers & active FFmpeg encodes suspended cleanly.";
            }
            else
            {
                _isPaused = false;
                FfmpegRuntime.ResumeActiveProcesses();
                _pauseGate.Set();
                _btnPause.Content = BuildIconLabel(IconKind.Pause, "Pause", Theme.TextPrimary);
            }
        }

        private void OnCancelClick(object sender, RoutedEventArgs e)
        {
            CancelBatch();
        }

        private void CancelBatch()
        {
            if (!_isRunning) return;
            try
            {
                if (_batchCts != null) _batchCts.Cancel();
                FfmpegRuntime.KillAllActiveProcesses();
                if (_pauseGate != null) _pauseGate.Set();
            }
            catch { }
        }

        private void OnOpenOutputFolderClick(object sender, RoutedEventArgs e)
        {
            string dir = _txtOutputFolder.Text;
            if (_cmbOutputMode.SelectedIndex != 0 && _items.Count > 0)
            {
                dir = Path.GetDirectoryName(_items[0].SourcePath);
            }
            if (!string.IsNullOrWhiteSpace(dir))
            {
                if (!Directory.Exists(dir))
                {
                    try { Directory.CreateDirectory(dir); } catch { }
                }
                if (Directory.Exists(dir))
                {
                    try { Process.Start("explorer.exe", "\"" + dir + "\""); } catch { }
                }
            }
        }

        private void OnClearDoneClick(object sender, RoutedEventArgs e)
        {
            if (_isRunning) return;
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                if (_items[i].Status == ItemStatus.Done || _items[i].Status == ItemStatus.Skipped)
                {
                    _knownPaths.Remove(_items[i].SourcePath);
                    _items.RemoveAt(i);
                }
            }
            UpdateQueueCounters();
            RefreshTargetLabels();
        }

        private void OnClearAllClick(object sender, RoutedEventArgs e)
        {
            if (_isRunning) return;
            _items.Clear();
            _knownPaths.Clear();
            UpdateQueueCounters();
            RefreshTargetLabels();
            _progressBar.Value = 0;
            _txtProgressStats.Text = "Queue cleared — Drop files or folders to begin.";
        }

        private void SetControlsForRunningState(bool running)
        {
            _btnStart.IsEnabled = !running;
            _btnPause.IsEnabled = running;
            _btnCancel.IsEnabled = running;
            _btnPreview.IsEnabled = !running;
            _btnClearDone.IsEnabled = !running;
            _btnClearAll.IsEnabled = !running;
            if (!running)
            {
                _btnPause.Content = BuildIconLabel(IconKind.Pause, "Pause", Theme.TextPrimary);
            }
        }

        private BatchSettings ReadCurrentSettings()
        {
            BatchSettings s = new BatchSettings();
            s.ProcessPhotos = _chkProcessPhotos.IsChecked == true;
            s.IgnoreNearOpaqueNoise = _chkIgnoreAlphaNoise.IsChecked == true;
            s.ProcessVideos = _chkProcessVideos.IsChecked == true;
            s.UseHevc = _cmbVideoCodec.SelectedIndex == 1;
            s.PreferGpu = _chkPreferGpu.IsChecked == true;
            s.AllowLosslessRemux = _chkLosslessRemux.IsChecked == true;

            int cm = _cmbCompMode.SelectedIndex;
            if (cm == 0) s.Mode = CompressionMode.Percentage;
            else if (cm == 1) s.Mode = CompressionMode.PerFileMaxSize;
            else if (cm == 2) s.Mode = CompressionMode.TotalBatchBudget;
            else s.Mode = CompressionMode.SmartQuality;

            s.TargetPercentage = (int)Math.Round(_sliderPercent.Value);
            s.PhotoMaxBytes = ParseSizeBytes(_txtPhotoMaxVal.Text, _cmbPhotoMaxUnit.SelectedIndex == 1 ? 1024L * 1024L : 1024L, 500L * 1024L);
            s.VideoMaxBytes = ParseSizeBytes(_txtVideoMaxVal.Text, _cmbVideoMaxUnit.SelectedIndex == 1 ? 1024L * 1024L * 1024L : 1024L * 1024L, 25L * 1024L * 1024L);
            s.TotalBatchBudgetBytes = ParseSizeBytes(_txtBatchBudgetVal.Text, _cmbBatchBudgetUnit.SelectedIndex == 1 ? 1024L * 1024L * 1024L : 1024L * 1024L, 500L * 1024L * 1024L);
            s.SkipIfAlreadyUnderTarget = _chkSkipUnderTarget.IsChecked == true;

            int qp = _cmbQualityPreset.SelectedIndex;
            s.QualityPreset = qp == 0 ? QualityPreset.VisuallyLossless : qp == 1 ? QualityPreset.Balanced : QualityPreset.Compact;

            int[] photoCaps = new int[] { 0, 3840, 2560, 1920, 1600, 1280 };
            int pIdx = Math.Max(0, Math.Min(photoCaps.Length - 1, _cmbMaxPhotoRes.SelectedIndex));
            s.MaxPhotoDimensionPx = photoCaps[pIdx];

            int[] videoCaps = new int[] { 0, 2160, 1440, 1080, 720, 480 };
            int vIdx = Math.Max(0, Math.Min(videoCaps.Length - 1, _cmbMaxVideoRes.SelectedIndex));
            s.MaxVideoHeightPx = videoCaps[vIdx];

            s.PreserveTimestamps = _chkPreserveTimestamps.IsChecked == true;
            s.StripMetadata = _chkStripMetadata.IsChecked == true;
            s.EnableCrashSafeResume = _chkCrashSafeResume.IsChecked == true;

            int om = _cmbOutputMode.SelectedIndex;
            s.OutputMode = om == 0 ? OutputMode.SeparateFolder : om == 1 ? OutputMode.NextToOriginals : OutputMode.ReplaceOriginals;
            s.OutputRootFolder = (_txtOutputFolder.Text ?? string.Empty).Trim();
            return s;
        }

        private void RefreshTargetLabels()
        {
            if (_items.Count == 0) return;
            BatchSettings s = ReadCurrentSettings();
            long totalOrig = 0;
            for (int i = 0; i < _items.Count; i++) totalOrig += _items[i].OriginalBytes;

            if (_txtBatchBudgetReadout != null)
            {
                _txtBatchBudgetReadout.Text = string.Format(
                    "Queued Total: {0}  →  Target Budget: {1}",
                    QueueItem.FormatBytes(totalOrig),
                    QueueItem.FormatBytes(s.TotalBatchBudgetBytes));
            }

            // Update visible target description smoothly (cap immediate loop for 20k+ queues cleanly)
            for (int i = 0; i < _items.Count; i++)
            {
                _items[i].TargetText = BatchCoordinator.DescribeTargetForItem(_items[i], s, totalOrig);
            }
        }

        private void UpdateQueueCounters()
        {
            int photos = 0, videos = 0, done = 0, skipped = 0, failed = 0;
            long totalOrig = 0;
            for (int i = 0; i < _items.Count; i++)
            {
                QueueItem it = _items[i];
                totalOrig += it.OriginalBytes;
                if (it.Kind == MediaKind.Photo) photos++; else videos++;
                if (it.Status == ItemStatus.Done) done++;
                else if (it.Status == ItemStatus.Skipped) skipped++;
                else if (it.Status == ItemStatus.Failed) failed++;
            }

            _tabAll.Content = string.Format("All ({0:N0})", _items.Count);
            _tabPhotos.Content = string.Format("Photos ({0:N0})", photos);
            _tabVideos.Content = string.Format("Videos ({0:N0})", videos);
            _tabDone.Content = string.Format("Done ({0:N0})", done);
            _tabSkipped.Content = string.Format("Skipped ({0:N0})", skipped);
            _tabFailed.Content = string.Format("Failed ({0:N0})", failed);

            _queueSummaryHeader.Text = string.Format("{0:N0} files • {1}", _items.Count, QueueItem.FormatBytes(totalOrig));
            _dropPlaceholder.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private Button MakeFilterTab(string text, string filterKey, bool active)
        {
            Button b = new Button();
            b.Content = text;
            b.Padding = new Thickness(9, 4, 9, 4);
            b.Margin = new Thickness(0, 0, 5, 0);
            b.FontSize = 11.5;
            b.Background = active ? Theme.AccentSoft : Theme.Surface;
            b.BorderBrush = active ? Theme.Primary : Theme.Border;
            b.Foreground = active ? Theme.TextPrimary : Theme.TextMuted;
            b.Click += delegate
            {
                _activeFilter = filterKey;
                UpdateFilterTabVisuals();
                if (_itemsView != null) _itemsView.Refresh();
            };
            return b;
        }

        private void UpdateFilterTabVisuals()
        {
            Button[] all = new Button[] { _tabAll, _tabPhotos, _tabVideos, _tabDone, _tabSkipped, _tabFailed };
            string[] keys = new string[] { "All", "Photos", "Videos", "Done", "Skipped", "Failed" };
            for (int i = 0; i < all.Length; i++)
            {
                bool active = keys[i] == _activeFilter;
                all[i].Background = active ? Theme.AccentSoft : Theme.Surface;
                all[i].BorderBrush = active ? Theme.Primary : Theme.Border;
                all[i].Foreground = active ? Theme.TextPrimary : Theme.TextMuted;
            }
        }

        private static Border MakeSettingsCard(string heading, UIElement body)
        {
            Border card = new Border();
            card.Background = Theme.Surface;
            card.BorderBrush = Theme.Border;
            card.BorderThickness = new Thickness(1);
            card.CornerRadius = new CornerRadius(10);
            card.Padding = new Thickness(13, 11, 13, 12);
            card.Margin = new Thickness(0, 0, 0, 10);

            StackPanel outer = new StackPanel();
            TextBlock hdr = new TextBlock();
            hdr.Text = heading;
            hdr.FontSize = 10.5;
            hdr.FontWeight = FontWeights.Bold;
            hdr.Foreground = Theme.TextMuted;
            hdr.Margin = new Thickness(0, 0, 0, 8);
            outer.Children.Add(hdr);
            outer.Children.Add(body);

            card.Child = outer;
            return card;
        }

        private static Button MakeIconButton(IconKind icon, string text, Brush iconBrush)
        {
            Button b = new Button();
            b.Content = BuildIconLabel(icon, text, iconBrush);
            return b;
        }

        private static UIElement BuildIconLabel(IconKind icon, string text, Brush iconBrush)
        {
            StackPanel sp = new StackPanel();
            sp.Orientation = Orientation.Horizontal;
            sp.Children.Add(Theme.CreateIcon(icon, 13.5, iconBrush));
            TextBlock tb = new TextBlock();
            tb.Text = text;
            tb.Margin = new Thickness(6, 0, 0, 0);
            tb.VerticalAlignment = VerticalAlignment.Center;
            sp.Children.Add(tb);
            return sp;
        }

        private static DataTemplate ParseTemplate(string xaml)
        {
            return (DataTemplate)XamlReader.Parse(xaml);
        }

        private static long ParseSizeBytes(string text, long unitMultiplier, long fallback)
        {
            double val;
            if (double.TryParse((text ?? string.Empty).Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out val) && val > 0)
            {
                return Math.Max(4096L, (long)(val * unitMultiplier));
            }
            return fallback;
        }

        private static string FormatDuration(double sec)
        {
            if (sec < 1.0) return "<1s";
            if (sec < 60.0) return string.Format(CultureInfo.InvariantCulture, "{0:0.0}s", sec);
            int m = (int)(sec / 60.0);
            int s = (int)(sec % 60.0);
            if (m < 60) return string.Format("{0}m {1:00}s", m, s);
            return string.Format("{0}h {1:00}m", m / 60, m % 60);
        }

        internal void PopulateShowcaseDemoState()
        {
            _gpuBadgeText.Text = "GPU Ready: Intel QuickSync (QSV)";
            _gpuBadge.Background = Theme.SuccessSoft;
            _gpuBadge.BorderBrush = Theme.Success;
            _gpuBadgeText.Foreground = Theme.Success;

            _items.Clear();
            _knownPaths.Clear();

            AddDemoRow(@"D:\Media\Vacation2026\RAW\sunset_hdr.webp", @"Vacation2026\RAW", MediaKind.Photo,
                9240000L, "50% (~4.4 MB)", ItemStatus.Done, "Done", Theme.Success,
                1420000L, "JPG (Opaque) • Q86", "-84.6%", Theme.Success);

            AddDemoRow(@"D:\Media\BrandKit\Logos\app_badge_alpha.png", @"BrandKit\Logos", MediaKind.Photo,
                3580000L, "50% (~1.7 MB)", ItemStatus.Done, "Done", Theme.Success,
                218000L, "PNG (Alpha) • 8-bit 256c", "-93.9%", Theme.Success);

            AddDemoRow(@"D:\Media\Screenshots\dashboard_rgba.png", @"Screenshots", MediaKind.Photo,
                4860000L, "50% (~2.3 MB)", ItemStatus.Done, "Done", Theme.Success,
                612000L, "JPG (Cleaned α≥253) • Q88", "-87.4%", Theme.Success);

            AddDemoRow(@"D:\Media\Recordings\keynote_4k.mkv", @"Recordings", MediaKind.Video,
                482000000L, "50% (~229.8 MB)", ItemStatus.Done, "Remuxed", Theme.Success,
                481400000L, "MP4 (Lossless Remux)", "-0.1%", Theme.Success);

            AddDemoRow(@"D:\Media\Drone\coastline_60fps.mov", @"Drone", MediaKind.Video,
                842000000L, "50% (~401.5 MB)", ItemStatus.Done, "Done", Theme.Success,
                268500000L, "MP4 (H.264 QSV GPU, 1920×1080)", "-68.1%", Theme.Success);

            AddDemoRow(@"D:\Media\Clips\tutorial_demo.avi", @"Clips", MediaKind.Video,
                318000000L, "50% (~151.6 MB)", ItemStatus.Processing, "Encoding 68%", Theme.Primary,
                0L, "MP4 (H.264 QSV GPU)...", "—", Theme.TextMuted);

            AddDemoRow(@"D:\Media\Social\story_vertical.webm", @"Social", MediaKind.Video,
                164000000L, "50% (~78.2 MB)", ItemStatus.Done, "Done", Theme.Success,
                52400000L, "MP4 (H.264 QSV GPU, 1080×1920)", "-68.0%", Theme.Success);

            AddDemoRow(@"D:\Media\Archive\scan_page01.tiff", @"Archive", MediaKind.Photo,
                18900000L, "50% (~9.0 MB)", ItemStatus.Skipped, "Skipped (Resume)", Theme.Warning,
                1840000L, "JPG (Opaque) • Resumed", "-90.3%", Theme.Success);

            UpdateQueueCounters();
            _txtOutputFolder.Text = @"D:\Media\Converted_MediaForge";
            _progressBar.Value = 75;
            _txtProgressStats.Text = "Processing 6 / 8  •  1.84 GB → 806.4 MB (Saved 1.04 GB / 56.2%)  •  ETA ~14s";
            _btnStart.IsEnabled = false;
            _btnPause.IsEnabled = true;
            _btnCancel.IsEnabled = true;
        }

        private void AddDemoRow(
            string srcPath, string relFolder, MediaKind kind,
            long origBytes, string targetTxt, ItemStatus status, string statusTxt, Brush statusBrush,
            long outBytes, string outSummary, string savingsTxt, Brush savingsBrush)
        {
            QueueItem q = new QueueItem(srcPath, @"D:\Media", relFolder, kind, origBytes, DateTime.UtcNow.Ticks);
            q.TargetText = targetTxt;
            q.Status = status;
            q.StatusText = statusTxt;
            q.StatusBrush = statusBrush;
            q.OutputBytes = outBytes;
            q.OutputSizeText = outBytes > 0 ? QueueItem.FormatBytes(outBytes) : "—";
            q.OutputSummary = outSummary;
            q.SavingsText = savingsTxt;
            q.SavingsBrush = savingsBrush;
            _items.Add(q);
            _knownPaths.Add(srcPath);
        }
    }
}
