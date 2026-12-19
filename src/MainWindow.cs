using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace VideoSplitterTool
{
    public sealed class QueuedVideoItem
    {
        public string FilePath;
        public string FileName;
        public string FolderPath;
        public double DurationSeconds;
        public int Width;
        public int Height;
        public bool Probed;
        public string StatusLabel;
        public string LastOutputDir;
    }

    public sealed class SplitterWindow : Window
    {
        private static readonly Brush BgWindow = BrushHex("#0F172A");
        private static readonly Brush BgCard = BrushHex("#1E293B");
        private static readonly Brush BgDropIdle = BrushHex("#162033");
        private static readonly Brush BgDropHover = BrushHex("#1E3A5F");
        private static readonly Brush BgRow = BrushHex("#131C2E");
        private static readonly Brush BorderSubtle = BrushHex("#334155");
        private static readonly Brush BorderAccent = BrushHex("#3B82F6");
        private static readonly Brush TextMain = BrushHex("#F8FAFC");
        private static readonly Brush TextMuted = BrushHex("#94A3B8");
        private static readonly Brush PillBlueBg = BrushHex("#1D4ED8");
        private static readonly Brush PillGreenBg = BrushHex("#065F46");
        private static readonly Brush PillGreenFg = BrushHex("#6EE7B7");
        private static readonly Brush BtnPrimary = BrushHex("#2563EB");
        private static readonly Brush BtnPrimaryHover = BrushHex("#3B82F6");
        private static readonly Brush BtnSecondary = BrushHex("#334155");
        private static readonly Brush BtnDanger = BrushHex("#B91C1C");

        private readonly List<QueuedVideoItem> _items = new List<QueuedVideoItem>();
        private bool _isRunning;
        private volatile bool _cancelRequested;
        private Process _activeFfmpeg;
        private string _customOutputRoot = string.Empty;
        private string _lastCompletedDir = string.Empty;

        private Border _dropZoneCard;
        private Rectangle _dropDashedRect;
        private StackPanel _emptyDropPrompt;
        private DockPanel _populatedHeaderBar;
        private ScrollViewer _queueScroll;
        private StackPanel _queueStack;
        private TextBlock _envBadgeText;
        private TextBox _secondsBox;
        private TextBlock _totalSummaryText;
        private RadioButton _rbPrecise;
        private RadioButton _rbLossless;
        private CheckBox _chkKeepTail;
        private CheckBox _chkMergeNumbering;
        private CheckBox _chkAutoOpen;
        private TextBlock _outDirLabel;
        private Button _btnResetOutDir;
        private Border _progressFill;
        private Grid _progressTrack;
        private double _currentProgressRatio;
        private TextBlock _footerStatusText;
        private Button _btnStart;
        private Button _btnCancel;
        private Button _btnOpenOut;

        public SplitterWindow(string[] startupFiles)
        {
            Title = "视频批量切片工具";
            Width = 860;
            Height = 670;
            MinWidth = 740;
            MinHeight = 580;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = BgWindow;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            AllowDrop = true;

            TryLoadWindowIcon();
            BuildLayout();

            DragEnter += OnWindowDragEnter;
            DragOver += OnWindowDragOver;
            DragLeave += OnWindowDragLeave;
            Drop += OnWindowDrop;
            Closing += OnWindowClosing;

            Loaded += async (s, e) =>
            {
                await Task.Run(() => FfmpegEngine.InitializeEnvironment());
                UpdateEnvironmentBadge();
                if (startupFiles != null && startupFiles.Length > 0)
                {
                    await AddPathsAsync(startupFiles);
                }
            };
        }

        private void TryLoadWindowIcon()
        {
            try
            {
                using (Stream resStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("VideoSplitter.app.ico"))
                {
                    if (resStream != null)
                    {
                        Icon = BitmapFrame.Create(resStream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                        return;
                    }
                }
                string icoPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "src", "app.ico");
                if (File.Exists(icoPath))
                {
                    Icon = BitmapFrame.Create(new Uri(icoPath, UriKind.Absolute));
                }
            }
            catch { }
        }

        private void BuildLayout()
        {
            Grid root = new Grid { Margin = new Thickness(22, 18, 22, 18) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // 1. Header
            DockPanel header = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            Border envBadge = new Border
            {
                Background = BrushHex("#172554"),
                BorderBrush = BrushHex("#1E40AF"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(12, 5, 12, 5),
                VerticalAlignment = VerticalAlignment.Center
            };
            _envBadgeText = new TextBlock
            {
                Text = "正在检测 FFmpeg 环境...",
                Foreground = BrushHex("#93C5FD"),
                FontSize = 12
            };
            envBadge.Child = _envBadgeText;
            DockPanel.SetDock(envBadge, Dock.Right);
            header.Children.Add(envBadge);

            StackPanel titleStack = new StackPanel();
            titleStack.Children.Add(new TextBlock
            {
                Text = "视频批量切片工具",
                Foreground = TextMain,
                FontSize = 21,
                FontWeight = FontWeights.Bold
            });
            titleStack.Children.Add(new TextBlock
            {
                Text = "拖入一个或多个视频文件 → 输入每段秒数 → 批量生成 01, 02, 03... 视频片段",
                Foreground = TextMuted,
                FontSize = 12.5,
                Margin = new Thickness(0, 3, 0, 0)
            });
            header.Children.Add(titleStack);
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            // 2. Dropzone + Video Queue Area
            _dropZoneCard = new Border
            {
                Background = BgDropIdle,
                CornerRadius = new CornerRadius(12),
                Margin = new Thickness(0, 0, 0, 14)
            };
            Grid dropGrid = new Grid();
            _dropDashedRect = new Rectangle
            {
                Stroke = BorderSubtle,
                StrokeThickness = 1.6,
                StrokeDashArray = new DoubleCollection(new double[] { 5, 4 }),
                RadiusX = 12,
                RadiusY = 12,
                IsHitTestVisible = false
            };
            dropGrid.Children.Add(_dropDashedRect);

            // Empty prompt
            _emptyDropPrompt = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
                Margin = new Thickness(20)
            };
            Border iconCircle = new Border
            {
                Width = 54,
                Height = 54,
                CornerRadius = new CornerRadius(27),
                Background = BrushHex("#1E3A8A"),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 12),
                Child = new TextBlock
                {
                    Text = "＋",
                    Foreground = BrushHex("#93C5FD"),
                    FontSize = 26,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            _emptyDropPrompt.Children.Add(iconCircle);
            _emptyDropPrompt.Children.Add(new TextBlock
            {
                Text = "把视频文件（或文件夹）直接拖到这里",
                Foreground = TextMain,
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            _emptyDropPrompt.Children.Add(new TextBlock
            {
                Text = "或点击此处选择文件 · 支持 MP4 / MOV / MKV / AVI / WEBM / TS / FLV 等常见格式",
                Foreground = TextMuted,
                FontSize = 12.5,
                Margin = new Thickness(0, 6, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            _dropZoneCard.MouseLeftButtonUp += (s, e) =>
            {
                if (_items.Count == 0 && !_isRunning) BrowseAndAddVideos();
            };
            dropGrid.Children.Add(_emptyDropPrompt);

            // Populated queue view
            Grid queueLayout = new Grid { Margin = new Thickness(14, 10, 14, 10) };
            queueLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            queueLayout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _populatedHeaderBar = new DockPanel
            {
                Margin = new Thickness(0, 0, 0, 8),
                Visibility = Visibility.Collapsed
            };
            StackPanel rightQueueBtns = new StackPanel { Orientation = Orientation.Horizontal };
            Button btnAddMore = MakeActionButton("+ 添加视频", BtnSecondary, TextMain, 10, 4);
            btnAddMore.Margin = new Thickness(0, 0, 8, 0);
            btnAddMore.Click += (s, e) => { if (!_isRunning) BrowseAndAddVideos(); };
            Button btnClearAll = MakeActionButton("清空列表", BrushHex("#3F1D29"), BrushHex("#FCA5A5"), 10, 4);
            btnClearAll.Click += (s, e) =>
            {
                if (_isRunning) return;
                _items.Clear();
                RefreshQueueVisuals();
            };
            rightQueueBtns.Children.Add(btnAddMore);
            rightQueueBtns.Children.Add(btnClearAll);
            DockPanel.SetDock(rightQueueBtns, Dock.Right);
            _populatedHeaderBar.Children.Add(rightQueueBtns);
            _populatedHeaderBar.Children.Add(new TextBlock
            {
                Text = "待切分视频列表（可继续拖入新视频）",
                Foreground = TextMuted,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center
            });
            Grid.SetRow(_populatedHeaderBar, 0);
            queueLayout.Children.Add(_populatedHeaderBar);

            _queueStack = new StackPanel();
            _queueScroll = new ScrollViewer
            {
                Content = _queueStack,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Visibility = Visibility.Collapsed
            };
            Grid.SetRow(_queueScroll, 1);
            queueLayout.Children.Add(_queueScroll);
            dropGrid.Children.Add(queueLayout);

            _dropZoneCard.Child = dropGrid;
            Grid.SetRow(_dropZoneCard, 1);
            root.Children.Add(_dropZoneCard);

            // 3. Settings Card
            Border settingsCard = new Border
            {
                Background = BgCard,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(16, 14, 16, 14),
                Margin = new Thickness(0, 0, 0, 14)
            };
            StackPanel settingsStack = new StackPanel();

            // Row A: Duration input + presets + total summary
            DockPanel durationRow = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            _totalSummaryText = new TextBlock
            {
                Text = "预计生成：0 段",
                Foreground = BrushHex("#60A5FA"),
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(_totalSummaryText, Dock.Right);
            durationRow.Children.Add(_totalSummaryText);

            WrapPanel durLeft = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            durLeft.Children.Add(new TextBlock
            {
                Text = "每段切分时长：",
                Foreground = TextMain,
                FontSize = 14.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            });

            Border inputWrap = new Border
            {
                Background = BrushHex("#0F172A"),
                BorderBrush = BorderAccent,
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(0, 0, 6, 0)
            };
            _secondsBox = new TextBox
            {
                Text = "10",
                Width = 76,
                Background = Brushes.Transparent,
                Foreground = TextMain,
                CaretBrush = TextMain,
                BorderThickness = new Thickness(0),
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _secondsBox.TextChanged += (s, e) => RefreshPreviewsOnly();
            inputWrap.Child = _secondsBox;
            durLeft.Children.Add(inputWrap);

            durLeft.Children.Add(new TextBlock
            {
                Text = "秒",
                Foreground = TextMain,
                FontSize = 14.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 14, 0)
            });

            int[] presets = new int[] { 3, 5, 10, 15, 30, 60 };
            foreach (int p in presets)
            {
                int captured = p;
                Button pill = MakeActionButton(captured.ToString(CultureInfo.InvariantCulture) + "秒", BtnSecondary, TextMain, 10, 4);
                pill.Margin = new Thickness(0, 0, 6, 0);
                pill.Click += (s, e) =>
                {
                    if (!_isRunning) _secondsBox.Text = captured.ToString(CultureInfo.InvariantCulture);
                };
                durLeft.Children.Add(pill);
            }
            durationRow.Children.Add(durLeft);
            settingsStack.Children.Add(durationRow);

            // Row B: Mode selection
            WrapPanel modeRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            modeRow.Children.Add(new TextBlock
            {
                Text = "切分方式：",
                Foreground = TextMuted,
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            });
            _rbPrecise = new RadioButton
            {
                Content = "精准切分（推荐 · 秒数精准无黑屏，自动GPU硬件加速）",
                Foreground = TextMain,
                FontSize = 13,
                IsChecked = true,
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 20, 0)
            };
            _rbLossless = new RadioButton
            {
                Content = "极速无损（不重编码，秒切大视频，按最近关键帧切分）",
                Foreground = TextMain,
                FontSize = 13,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            modeRow.Children.Add(_rbPrecise);
            modeRow.Children.Add(_rbLossless);
            settingsStack.Children.Add(modeRow);

            // Row C: Checkboxes
            WrapPanel optsRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            _chkKeepTail = MakeOptionCheck("保留末尾不足设定秒数的片段", true);
            _chkKeepTail.Checked += (s, e) => RefreshPreviewsOnly();
            _chkKeepTail.Unchecked += (s, e) => RefreshPreviewsOnly();

            _chkMergeNumbering = MakeOptionCheck("多视频合并到同一文件夹连续编号 (01, 02...N)", false);
            _chkMergeNumbering.Checked += (s, e) => RefreshPreviewsOnly();
            _chkMergeNumbering.Unchecked += (s, e) => RefreshPreviewsOnly();

            _chkAutoOpen = MakeOptionCheck("切完自动打开输出文件夹", true);

            optsRow.Children.Add(_chkKeepTail);
            optsRow.Children.Add(_chkMergeNumbering);
            optsRow.Children.Add(_chkAutoOpen);
            settingsStack.Children.Add(optsRow);

            // Row D: Output folder selector
            DockPanel outRow = new DockPanel();
            StackPanel outBtns = new StackPanel { Orientation = Orientation.Horizontal };
            Button btnPickOut = MakeActionButton("选择输出目录...", BtnSecondary, TextMain, 10, 4);
            btnPickOut.Click += (s, e) => PickCustomOutputDirectory();
            _btnResetOutDir = MakeActionButton("恢复默认", BrushHex("#1E293B"), BrushHex("#93C5FD"), 8, 4);
            _btnResetOutDir.Margin = new Thickness(6, 0, 0, 0);
            _btnResetOutDir.Visibility = Visibility.Collapsed;
            _btnResetOutDir.Click += (s, e) =>
            {
                _customOutputRoot = string.Empty;
                UpdateOutDirDisplay();
            };
            outBtns.Children.Add(btnPickOut);
            outBtns.Children.Add(_btnResetOutDir);
            DockPanel.SetDock(outBtns, Dock.Right);
            outRow.Children.Add(outBtns);

            _outDirLabel = new TextBlock
            {
                Text = "输出位置：默认（在原视频同目录下自动新建 \"<视频名>_切片\" 文件夹，文件名从 01 开始）",
                Foreground = TextMuted,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 10, 0)
            };
            outRow.Children.Add(_outDirLabel);
            settingsStack.Children.Add(outRow);

            settingsCard.Child = settingsStack;
            Grid.SetRow(settingsCard, 2);
            root.Children.Add(settingsCard);

            // 4. Footer Progress + Primary Buttons
            Grid footer = new Grid();
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel progPanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
            _footerStatusText = new TextBlock
            {
                Text = "就绪：请拖入视频文件",
                Foreground = TextMain,
                FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 0, 6)
            };
            progPanel.Children.Add(_footerStatusText);

            Border trackBorder = new Border
            {
                Height = 10,
                Background = BrushHex("#1E293B"),
                CornerRadius = new CornerRadius(5),
                ClipToBounds = true
            };
            _progressTrack = new Grid();
            _progressFill = new Border
            {
                Background = BrushHex("#3B82F6"),
                CornerRadius = new CornerRadius(5),
                HorizontalAlignment = HorizontalAlignment.Left,
                Width = 0
            };
            _progressTrack.SizeChanged += (s, e) => UpdateProgressBarWidth(_currentProgressRatio);
            _progressTrack.Children.Add(_progressFill);
            trackBorder.Child = _progressTrack;
            progPanel.Children.Add(trackBorder);

            Grid.SetColumn(progPanel, 0);
            footer.Children.Add(progPanel);

            StackPanel actionBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _btnOpenOut = MakeActionButton("打开输出文件夹", BtnSecondary, TextMain, 14, 10);
            _btnOpenOut.Margin = new Thickness(0, 0, 10, 0);
            _btnOpenOut.Visibility = Visibility.Collapsed;
            _btnOpenOut.Click += (s, e) => OpenDirectoryInExplorer(_lastCompletedDir);

            _btnCancel = MakeActionButton("取消切分", BtnDanger, TextMain, 14, 10);
            _btnCancel.Margin = new Thickness(0, 0, 10, 0);
            _btnCancel.Visibility = Visibility.Collapsed;
            _btnCancel.Click += (s, e) => RequestCancel();

            _btnStart = MakeActionButton("开始批量切视频", BtnPrimary, Brushes.White, 22, 10);
            _btnStart.FontSize = 15;
            _btnStart.FontWeight = FontWeights.Bold;
            _btnStart.MouseEnter += (s, e) => { if (!_isRunning) _btnStart.Background = BtnPrimaryHover; };
            _btnStart.MouseLeave += (s, e) => { if (!_isRunning) _btnStart.Background = BtnPrimary; };
            _btnStart.Click += async (s, e) => await StartBatchSplittingAsync();

            actionBtns.Children.Add(_btnOpenOut);
            actionBtns.Children.Add(_btnCancel);
            actionBtns.Children.Add(_btnStart);
            Grid.SetColumn(actionBtns, 1);
            footer.Children.Add(actionBtns);

            Grid.SetRow(footer, 3);
            root.Children.Add(footer);

            Content = root;
        }

        private void UpdateEnvironmentBadge()
        {
            if (string.IsNullOrEmpty(FfmpegEngine.FfmpegPath))
            {
                _envBadgeText.Text = "⚠ 未检测到 FFmpeg（可放至同目录或安装 FFmpeg）";
                _envBadgeText.Foreground = BrushHex("#FCA5A5");
            }
            else if (FfmpegEngine.NvencAvailable)
            {
                _envBadgeText.Text = "✓ FFmpeg 已就绪 · NVIDIA GPU 硬件加速可用";
                _envBadgeText.Foreground = BrushHex("#6EE7B7");
            }
            else
            {
                _envBadgeText.Text = "✓ FFmpeg 已就绪";
                _envBadgeText.Foreground = BrushHex("#93C5FD");
            }
        }

        private void OnWindowDragEnter(object sender, DragEventArgs e)
        {
            if (!_isRunning && e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                SetDropHighlight(true);
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void OnWindowDragOver(object sender, DragEventArgs e)
        {
            e.Effects = (!_isRunning && e.Data.GetDataPresent(DataFormats.FileDrop))
                ? DragDropEffects.Copy
                : DragDropEffects.None;
            e.Handled = true;
        }

        private void OnWindowDragLeave(object sender, DragEventArgs e)
        {
            SetDropHighlight(false);
        }

        private async void OnWindowDrop(object sender, DragEventArgs e)
        {
            SetDropHighlight(false);
            if (_isRunning || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            string[] dropped = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (dropped != null && dropped.Length > 0)
            {
                await AddPathsAsync(dropped);
            }
        }

        private void SetDropHighlight(bool active)
        {
            _dropZoneCard.Background = active ? BgDropHover : BgDropIdle;
            _dropDashedRect.Stroke = active ? BorderAccent : BorderSubtle;
            _dropDashedRect.StrokeThickness = active ? 2.2 : 1.6;
        }

        private async void BrowseAndAddVideos()
        {
            OpenFileDialog dlg = new OpenFileDialog
            {
                Title = "选择一个或多个视频文件",
                Multiselect = true,
                Filter = "视频文件|*.mp4;*.mov;*.mkv;*.avi;*.webm;*.wmv;*.flv;*.ts;*.mts;*.m2ts;*.m4v;*.mpg;*.mpeg;*.3gp|所有文件|*.*"
            };
            if (dlg.ShowDialog(this) == true && dlg.FileNames.Length > 0)
            {
                await AddPathsAsync(dlg.FileNames);
            }
        }

        private async Task AddPathsAsync(IEnumerable<string> rawPaths)
        {
            List<string> discovered = new List<string>();
            foreach (string p in rawPaths)
            {
                if (string.IsNullOrWhiteSpace(p)) continue;
                if (File.Exists(p) && FfmpegEngine.IsSupportedVideoFile(p))
                {
                    discovered.Add(System.IO.Path.GetFullPath(p));
                }
                else if (Directory.Exists(p))
                {
                    try
                    {
                        foreach (string sub in Directory.GetFiles(p, "*.*", SearchOption.TopDirectoryOnly))
                        {
                            if (FfmpegEngine.IsSupportedVideoFile(sub))
                            {
                                discovered.Add(System.IO.Path.GetFullPath(sub));
                            }
                        }
                    }
                    catch { }
                }
            }

            if (discovered.Count == 0)
            {
                _footerStatusText.Text = "未识别到支持的视频格式（支持 MP4/MOV/MKV/AVI/WEBM/TS/FLV 等）";
                return;
            }

            HashSet<string> existing = new HashSet<string>(_items.Select(x => x.FilePath), StringComparer.OrdinalIgnoreCase);
            List<QueuedVideoItem> newlyAdded = new List<QueuedVideoItem>();

            foreach (string full in discovered)
            {
                if (existing.Contains(full)) continue;
                existing.Add(full);
                QueuedVideoItem item = new QueuedVideoItem
                {
                    FilePath = full,
                    FileName = System.IO.Path.GetFileName(full),
                    FolderPath = System.IO.Path.GetDirectoryName(full),
                    StatusLabel = "读取时长中..."
                };
                _items.Add(item);
                newlyAdded.Add(item);
            }

            RefreshQueueVisuals();
            _footerStatusText.Text = string.Format(CultureInfo.InvariantCulture, "已列表加载 {0} 个视频，正在读取视频信息...", _items.Count);

            foreach (QueuedVideoItem item in newlyAdded)
            {
                QueuedVideoItem target = item;
                VideoProbeResult probe = await Task.Run(() => FfmpegEngine.ProbeVideo(target.FilePath));
                target.DurationSeconds = probe.DurationSeconds;
                target.Width = probe.Width;
                target.Height = probe.Height;
                target.Probed = probe.IsValid;
                target.StatusLabel = probe.IsValid ? "待切分" : "时长未知";
            }

            RefreshQueueVisuals();
            _footerStatusText.Text = string.Format(CultureInfo.InvariantCulture, "已就绪：共 {0} 个视频待切分", _items.Count);
        }

        private bool TryReadSegmentSeconds(out double seconds)
        {
            seconds = 0;
            if (_secondsBox == null) return false;
            string raw = (_secondsBox.Text ?? string.Empty).Trim()
                .Replace('。', '.')
                .Replace('，', '.')
                .Replace(',', '.');
            StringBuilder normalized = new StringBuilder(raw.Length);
            foreach (char c in raw)
            {
                if (c >= '０' && c <= '９')
                {
                    normalized.Append((char)('0' + (c - '０')));
                }
                else
                {
                    normalized.Append(c);
                }
            }
            double val;
            if (double.TryParse(normalized.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out val) && val >= 0.2 && val <= 86400)
            {
                seconds = val;
                return true;
            }
            return false;
        }

        private void RefreshPreviewsOnly()
        {
            RefreshQueueVisuals();
        }

        private void RefreshQueueVisuals()
        {
            if (_queueStack == null) return;

            bool hasItems = _items.Count > 0;
            _emptyDropPrompt.Visibility = hasItems ? Visibility.Collapsed : Visibility.Visible;
            _populatedHeaderBar.Visibility = hasItems ? Visibility.Visible : Visibility.Collapsed;
            _queueScroll.Visibility = hasItems ? Visibility.Visible : Visibility.Collapsed;

            _queueStack.Children.Clear();

            double segSec;
            bool validSec = TryReadSegmentSeconds(out segSec);
            bool keepTail = _chkKeepTail != null && _chkKeepTail.IsChecked == true;
            bool mergeContinuous = _chkMergeNumbering != null && _chkMergeNumbering.IsChecked == true;

            int runningStart = 1;
            int totalClips = 0;

            for (int i = 0; i < _items.Count; i++)
            {
                QueuedVideoItem item = _items[i];
                int estCount = (validSec && item.DurationSeconds > 0)
                    ? FfmpegEngine.EstimateSegmentCount(item.DurationSeconds, segSec, keepTail)
                    : 0;
                totalClips += estCount;

                int clipFrom = mergeContinuous ? runningStart : 1;
                int clipTo = clipFrom + Math.Max(0, estCount - 1);
                if (mergeContinuous) runningStart += estCount;

                string previewBadge;
                if (!validSec)
                {
                    previewBadge = "请输入有效秒数 (≥ 0.2)";
                }
                else if (item.DurationSeconds <= 0)
                {
                    previewBadge = "从 01 开始切分";
                }
                else if (estCount == 0)
                {
                    previewBadge = "不足单段秒数(将跳过)";
                }
                else
                {
                    string ext = (_rbPrecise == null || _rbPrecise.IsChecked == true)
                        ? ".mp4"
                        : System.IO.Path.GetExtension(item.FilePath).ToLowerInvariant();
                    previewBadge = string.Format(
                        CultureInfo.InvariantCulture,
                        "预计 {0} 段 ({1:00}{3} ~ {2:00}{3})",
                        estCount,
                        clipFrom,
                        clipTo,
                        ext);
                }

                _queueStack.Children.Add(BuildVideoRow(i, item, previewBadge));
            }

            if (_totalSummaryText != null)
            {
                _totalSummaryText.Text = validSec
                    ? string.Format(CultureInfo.InvariantCulture, "总计预计生成：{0} 个片段", totalClips)
                    : "请输入有效的秒数";
            }
        }

        private UIElement BuildVideoRow(int index, QueuedVideoItem item, string previewBadge)
        {
            Border row = new Border
            {
                Background = BgRow,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 0, 0, 7)
            };

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Index badge
            Border idxPill = new Border
            {
                Background = BrushHex("#1E293B"),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = (index + 1).ToString("00", CultureInfo.InvariantCulture),
                    Foreground = TextMuted,
                    FontWeight = FontWeights.Bold,
                    FontSize = 12
                }
            };
            Grid.SetColumn(idxPill, 0);
            g.Children.Add(idxPill);

            // File info
            StackPanel infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            infoStack.Children.Add(new TextBlock
            {
                Text = item.FileName,
                Foreground = TextMain,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            string metaLine = FormatDurationText(item.DurationSeconds);
            if (item.Width > 0 && item.Height > 0)
            {
                metaLine += string.Format(CultureInfo.InvariantCulture, " · {0}×{1}", item.Width, item.Height);
            }
            metaLine += " · " + item.StatusLabel;
            infoStack.Children.Add(new TextBlock
            {
                Text = metaLine,
                Foreground = TextMuted,
                FontSize = 11.5,
                Margin = new Thickness(0, 2, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(infoStack, 1);
            g.Children.Add(infoStack);

            // Preview / open folder pill
            StackPanel rightInfo = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            bool done = !string.IsNullOrEmpty(item.LastOutputDir) && Directory.Exists(item.LastOutputDir);
            Border estPill = new Border
            {
                Background = done ? PillGreenBg : PillBlueBg,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = previewBadge,
                    Foreground = done ? PillGreenFg : Brushes.White,
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold
                }
            };
            rightInfo.Children.Add(estPill);

            if (done)
            {
                string targetDir = item.LastOutputDir;
                Button btnRowOpen = MakeActionButton("打开目录", BtnSecondary, BrushHex("#93C5FD"), 8, 4);
                btnRowOpen.Margin = new Thickness(0, 0, 6, 0);
                btnRowOpen.Click += (s, e) => OpenDirectoryInExplorer(targetDir);
                rightInfo.Children.Add(btnRowOpen);
            }
            Grid.SetColumn(rightInfo, 2);
            g.Children.Add(rightInfo);

            // Remove button
            QueuedVideoItem captured = item;
            Button btnRemove = MakeActionButton("✕", Brushes.Transparent, TextMuted, 8, 4);
            btnRemove.ToolTip = "从列表中移除";
            btnRemove.Click += (s, e) =>
            {
                if (_isRunning) return;
                _items.Remove(captured);
                RefreshQueueVisuals();
            };
            Grid.SetColumn(btnRemove, 3);
            g.Children.Add(btnRemove);

            row.Child = g;
            return row;
        }

        private void PickCustomOutputDirectory()
        {
            if (_isRunning) return;
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "选择切分后视频片段的保存根目录";
                dlg.ShowNewFolderButton = true;
                if (!string.IsNullOrEmpty(_customOutputRoot) && Directory.Exists(_customOutputRoot))
                {
                    dlg.SelectedPath = _customOutputRoot;
                }
                else if (_items.Count > 0 && Directory.Exists(_items[0].FolderPath))
                {
                    dlg.SelectedPath = _items[0].FolderPath;
                }
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
                {
                    _customOutputRoot = dlg.SelectedPath;
                    UpdateOutDirDisplay();
                }
            }
        }

        private void UpdateOutDirDisplay()
        {
            if (string.IsNullOrEmpty(_customOutputRoot))
            {
                _outDirLabel.Text = "输出位置：默认（在原视频同目录下自动新建 \"<视频名>_切片\" 文件夹，文件名从 01 开始）";
                _btnResetOutDir.Visibility = Visibility.Collapsed;
            }
            else
            {
                _outDirLabel.Text = "输出位置：" + _customOutputRoot;
                _btnResetOutDir.Visibility = Visibility.Visible;
            }
        }

        private async Task StartBatchSplittingAsync()
        {
            if (_isRunning) return;

            if (string.IsNullOrEmpty(FfmpegEngine.FfmpegPath))
            {
                MessageBox.Show(
                    this,
                    "未检测到 ffmpeg.exe / ffprobe.exe。\n\n解决方法（任选其一）：\n1. 在终端运行：winget install Gyan.FFmpeg\n2. 或将 ffmpeg.exe 与 ffprobe.exe 放到本程序同一文件夹下。",
                    "缺少 FFmpeg",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            if (_items.Count == 0)
            {
                MessageBox.Show(this, "请先拖入或选择至少一个视频文件！", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            double segSeconds;
            if (!TryReadSegmentSeconds(out segSeconds))
            {
                MessageBox.Show(this, "请输入有效的每段切分秒数（例如 5、10、15 或 2.5，最小 0.2 秒）。", "秒数格式有误", MessageBoxButton.OK, MessageBoxImage.Warning);
                _secondsBox.Focus();
                _secondsBox.SelectAll();
                return;
            }

            bool preciseMode = _rbPrecise.IsChecked == true;
            bool keepTail = _chkKeepTail.IsChecked == true;
            bool mergeContinuous = _chkMergeNumbering.IsChecked == true;
            bool autoOpen = _chkAutoOpen.IsChecked == true;
            string secTag = segSeconds.ToString("0.##", CultureInfo.InvariantCulture) + "s";

            _isRunning = true;
            _cancelRequested = false;
            SetControlsBusyState(true);
            UpdateProgressBarWidth(0);

            string sharedDir = null;
            if (mergeContinuous)
            {
                string baseRoot = !string.IsNullOrEmpty(_customOutputRoot)
                    ? _customOutputRoot
                    : _items[0].FolderPath;
                string folderLabel = _items.Count == 1
                    ? System.IO.Path.GetFileNameWithoutExtension(_items[0].FileName) + "_切片_" + secTag
                    : "批量合并切片_" + secTag;
                sharedDir = FfmpegEngine.CreateUniqueCleanFolder(baseRoot, folderLabel);
            }

            int nextNumber = 1;
            int totalGenerated = 0;
            string lastFolder = null;
            Stopwatch batchWatch = Stopwatch.StartNew();

            try
            {
                for (int i = 0; i < _items.Count; i++)
                {
                    if (_cancelRequested) break;
                    QueuedVideoItem current = _items[i];
                    int itemIndex = i;

                    string targetOutDir;
                    int startNum;
                    if (mergeContinuous)
                    {
                        targetOutDir = sharedDir;
                        startNum = nextNumber;
                    }
                    else
                    {
                        string parentRoot = !string.IsNullOrEmpty(_customOutputRoot)
                            ? _customOutputRoot
                            : current.FolderPath;
                        string subName = System.IO.Path.GetFileNameWithoutExtension(current.FileName) + "_切片_" + secTag;
                        targetOutDir = FfmpegEngine.CreateUniqueCleanFolder(parentRoot, subName);
                        startNum = 1;
                    }

                    current.StatusLabel = "正在切分...";
                    current.LastOutputDir = null;
                    RefreshQueueVisuals();

                    SplitJobOptions jobOpts = new SplitJobOptions
                    {
                        SegmentSeconds = segSeconds,
                        PreciseReencode = preciseMode,
                        UseGpuWhenAvailable = true,
                        KeepShortTail = keepTail,
                        StartNumber = startNum,
                        OutputDirectory = targetOutDir
                    };

                    int totalItems = _items.Count;
                    SplitJobOutcome res = await Task.Run(() =>
                        FfmpegEngine.SplitSingleVideo(
                            current.FilePath,
                            current.DurationSeconds,
                            jobOpts,
                            ratio =>
                            {
                                double overall = (itemIndex + ratio) / totalItems;
                                Dispatcher.BeginInvoke(new Action(() =>
                                {
                                    UpdateProgressBarWidth(overall);
                                    _footerStatusText.Text = string.Format(
                                        CultureInfo.InvariantCulture,
                                        "正在切分 [{0}/{1}] {2} — {3:0}%",
                                        itemIndex + 1,
                                        totalItems,
                                        current.FileName,
                                        ratio * 100.0);
                                }));
                            },
                            () => _cancelRequested,
                            proc => { _activeFfmpeg = proc; }));

                    if (res.Cancelled || _cancelRequested)
                    {
                        current.StatusLabel = "已取消";
                        break;
                    }

                    if (!res.Success)
                    {
                        current.StatusLabel = "切分失败";
                        RefreshQueueVisuals();
                        MessageBox.Show(
                            this,
                            string.Format(CultureInfo.InvariantCulture, "切分 {0} 时出错：\n{1}", current.FileName, res.ErrorMessage),
                            "切分出错",
                            MessageBoxButton.OK,
                            MessageBoxImage.Error);
                        break;
                    }

                    totalGenerated += res.GeneratedCount;
                    nextNumber = res.NextStartNumber;
                    lastFolder = res.OutputDirectory;
                    current.LastOutputDir = res.OutputDirectory;
                    current.StatusLabel = string.Format(
                        CultureInfo.InvariantCulture,
                        "✓ 已生成 {0} 段 ({1})",
                        res.GeneratedCount,
                        res.UsedEncoder);
                    RefreshQueueVisuals();
                }

                batchWatch.Stop();
                if (_cancelRequested)
                {
                    UpdateProgressBarWidth(0);
                    _footerStatusText.Text = "已取消切分操作";
                }
                else if (lastFolder != null)
                {
                    _lastCompletedDir = lastFolder;
                    _btnOpenOut.Visibility = Visibility.Visible;
                    UpdateProgressBarWidth(1.0);
                    _footerStatusText.Text = string.Format(
                        CultureInfo.InvariantCulture,
                        "✓ 全部完成！共生成 {0} 个视频片段（从 01 开始命名），耗时 {1:0.0} 秒",
                        totalGenerated,
                        batchWatch.Elapsed.TotalSeconds);

                    if (autoOpen && totalGenerated > 0)
                    {
                        OpenDirectoryInExplorer(lastFolder);
                    }
                }
            }
            finally
            {
                _activeFfmpeg = null;
                _isRunning = false;
                SetControlsBusyState(false);
            }
        }

        private void RequestCancel()
        {
            if (!_isRunning) return;
            _cancelRequested = true;
            _footerStatusText.Text = "正在终止当前 FFmpeg 任务...";
            Process p = _activeFfmpeg;
            if (p != null)
            {
                try { if (!p.HasExited) p.Kill(); } catch { }
            }
        }

        private void SetControlsBusyState(bool busy)
        {
            _secondsBox.IsEnabled = !busy;
            _rbPrecise.IsEnabled = !busy;
            _rbLossless.IsEnabled = !busy;
            _chkKeepTail.IsEnabled = !busy;
            _chkMergeNumbering.IsEnabled = !busy;
            _btnStart.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
            _btnCancel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdateProgressBarWidth(double ratio)
        {
            if (ratio < 0) ratio = 0;
            if (ratio > 1) ratio = 1;
            _currentProgressRatio = ratio;
            if (_progressTrack != null && _progressFill != null)
            {
                _progressFill.Width = _progressTrack.ActualWidth * ratio;
            }
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_isRunning)
            {
                RequestCancel();
            }
        }

        private static void OpenDirectoryInExplorer(string dirPath)
        {
            if (string.IsNullOrEmpty(dirPath) || !Directory.Exists(dirPath)) return;
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = "\"" + dirPath + "\"",
                    UseShellExecute = true
                });
            }
            catch { }
        }

        private static string FormatDurationText(double sec)
        {
            if (sec <= 0) return "时长读取中";
            TimeSpan ts = TimeSpan.FromSeconds(sec);
            if (ts.TotalHours >= 1)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}.{3:0} ({4:0.#}秒)", (int)ts.TotalHours, ts.Minutes, ts.Seconds, ts.Milliseconds / 100, sec);
            }
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}.{2:0} ({3:0.#}秒)", ts.Minutes, ts.Seconds, ts.Milliseconds / 100, sec);
        }

        private static CheckBox MakeOptionCheck(string label, bool defaultChecked)
        {
            return new CheckBox
            {
                Content = label,
                Foreground = TextMain,
                FontSize = 12.5,
                IsChecked = defaultChecked,
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 18, 0)
            };
        }

        private static Button MakeActionButton(string text, Brush bg, Brush fg, double padX, double padY)
        {
            Button btn = new Button
            {
                Content = text,
                Background = bg,
                Foreground = fg,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(padX, padY, padX, padY),
                Cursor = Cursors.Hand,
                FontSize = 12.5
            };

            FrameworkElementFactory borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            borderFactory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

            FrameworkElementFactory contentFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            contentFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            contentFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            borderFactory.AppendChild(contentFactory);

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            tpl.VisualTree = borderFactory;
            btn.Template = tpl;
            return btn;
        }

        private static Brush BrushHex(string hex)
        {
            SolidColorBrush b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            b.Freeze();
            return b;
        }
    }

    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args != null && args.Length >= 4 && string.Equals(args[0], "--cli-test", StringComparison.OrdinalIgnoreCase))
            {
                return RunHeadlessSelfTest(args[1], args[2], args[3]);
            }

            Application app = new Application();
            SplitterWindow win = new SplitterWindow(args);
            app.Run(win);
            return 0;
        }

        private static int RunHeadlessSelfTest(string inputVideo, string secText, string outDir)
        {
            FfmpegEngine.InitializeEnvironment();
            double sec;
            if (!double.TryParse(secText, NumberStyles.Float, CultureInfo.InvariantCulture, out sec) || sec <= 0)
            {
                Console.Error.WriteLine("Invalid seconds");
                return 2;
            }
            VideoProbeResult probe = FfmpegEngine.ProbeVideo(inputVideo);
            SplitJobOptions opts = new SplitJobOptions
            {
                SegmentSeconds = sec,
                PreciseReencode = true,
                UseGpuWhenAvailable = true,
                KeepShortTail = true,
                StartNumber = 1,
                OutputDirectory = outDir
            };
            SplitJobOutcome res = FfmpegEngine.SplitSingleVideo(inputVideo, probe.DurationSeconds, opts, null, null, null);
            if (!res.Success)
            {
                Console.Error.WriteLine(res.ErrorMessage);
                return 1;
            }
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "OK count={0} encoder={1}", res.GeneratedCount, res.UsedEncoder));
            return 0;
        }
    }
}
