using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;

namespace AtsHelper
{
    public class MainWindow : Window
    {
        // Win32 Global Hotkey Alt+Q, Foreground & Layered Transparency
        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);
        private const int WM_SETICON = 0x0080;
        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
        [DllImport("user32.dll")]
        private static extern bool SetLayeredWindowAttributes(IntPtr hWnd, uint crKey, byte bAlpha, uint dwFlags);
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);
        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }
        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        private static bool TryGetNormalizedCursorInWindow(IntPtr hwnd, out double nx, out double ny)
        {
            nx = 0; ny = 0;
            if (hwnd == IntPtr.Zero) return false;
            POINT pt;
            RECT r;
            if (!GetCursorPos(out pt) || !GetWindowRect(hwnd, out r)) return false;
            int w = r.Right - r.Left;
            int h = r.Bottom - r.Top;
            if (w <= 0 || h <= 0) return false;
            nx = (pt.X - r.Left) / (double)w;
            ny = (pt.Y - r.Top) / (double)h;
            return nx >= 0.0 && nx <= 1.0 && ny >= 0.0 && ny <= 1.0;
        }

        private class PendingAutoPick
        {
            public RecognizedDialogKind Kind;
            public string CardId;
            public string TitleZh;
            public string TitleEn;
            public string PreSignature;
            public DateTime TimeUtc;
        }

        private const int HOTKEY_ID = 9001;
        private const uint MOD_ALT = 0x0001;
        private const uint VK_Q = 0x51;
        private const int VK_LBUTTON = 0x01;
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_LAYERED = 0x00080000;
        private const uint LWA_ALPHA = 0x02;

        // Theme palette: danmaku-style overlay. Background brushes are MUTABLE so the slider only changes
        // background alpha while text stays 100% opaque and crisp (like Bilibili 直播姬 弹幕窗).
        private static readonly SolidColorBrush BgDark = MutableBrush("#0B0F16");
        private static readonly SolidColorBrush BgPanel = MutableBrush("#18202D");
        private static readonly SolidColorBrush BgCard = MutableBrush("#26324A");
        private static readonly SolidColorBrush BgInput = MutableBrush("#121822");
        private static readonly Brush BorderSubtle = MakeBrush("#55657F");
        private static readonly Brush AccentGold = MakeBrush("#FFD36B");
        private static readonly Brush AccentGreen = MakeBrush("#5CF29A");
        private static readonly Brush AccentYellow = MakeBrush("#FFC04D");
        private static readonly Brush AccentRed = MakeBrush("#FF6F61");
        private static readonly Brush AccentBlue = MakeBrush("#5DB8FF");
        private static readonly Brush TextPrimary = MakeBrush("#FFFFFF");
        private static readonly Brush TextMuted = MakeBrush("#D2DCEB");
        private static readonly System.Windows.Media.Effects.DropShadowEffect TextShadow = CreateTextShadow();

        private static SolidColorBrush MutableBrush(string hex)
        {
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        }

        private static System.Windows.Media.Effects.DropShadowEffect CreateTextShadow()
        {
            var e = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 3,
                ShadowDepth = 1,
                Direction = 315,
                Opacity = 0.95
            };
            e.Freeze();
            return e;
        }

        private readonly GameDatabase _db;
        private readonly DecisionEngine _engine;
        private GameStateContext _ctx;
        private string _activeSavePath;
        private FileSystemWatcher _watcher;
        private DispatcherTimer _debounceTimer;
        private DispatcherTimer _gameLifecycleTimer;
        private DispatcherTimer _screenScanTimer;
        private DispatcherTimer _inputWatchTimer;
        private DispatcherTimer _clickScanDelayTimer;
        private DispatcherTimer _clickSettleTimer;
        private bool _wasLeftMouseDown = false;
        private IntPtr _cachedGameHwnd = IntPtr.Zero;
        private DateTime _lastHwndLookupUtc = DateTime.MinValue;
        private DateTime _gameStartUtc = DateTime.MinValue;
        private int _saveReloadSeq = 0;
        private bool _fullUiDirty = true;
        private readonly LiveScreenRecognizer _screenRecognizer = new LiveScreenRecognizer();
        private int _isScanningScreen = 0;
        private string _lastOcrSignature = "";
        private string _liveSyncLabel = "";
        private DateTime _lastSaveWriteTime = DateTime.MinValue;
        private bool _hasOcrBlueprintOverride = false;
        private bool _hasOcrCornerstoneOverride = false;
        private readonly List<string> _prevOcrBlueprints = new List<string>();
        private readonly HashSet<string> _sessionTempBuildings = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _sessionTempCornerstones = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _sessionTempOrders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private RecognizeResult _activeOcrDialog = null;
        private PendingAutoPick _pendingAutoPick = null;
        private PendingAutoPick _lastCommittedAutoPick = null;
        private string _autoPickBannerText = "";
        private DateTime _autoPickBannerUntilUtc = DateTime.MinValue;
        private bool _hasMouseDownPos = false;
        private double _mouseDownNormX = 0, _mouseDownNormY = 0;
        private HwndSource _hwndSource;
        private UserSettings _settings;
        private System.Drawing.Icon _nativeIconSmall;
        private System.Drawing.Icon _nativeIconBig;

        private bool _autoLaunched = false;
        private bool _hasSeenGameRunning = false;
        private int _gameAbsentCount = 0;

        // View modes: 0=Full, 1=MiniHud, 2=Capsule
        private bool _isMiniHud = true;
        private bool _isCapsule = false;
        private int _miniTabIndex = 0; // 0=Blueprints, 1=Effects, 2=Orders

        // Candidate pools
        private readonly List<string> _bpCandidates = new List<string>();
        private readonly List<string> _effCandidates = new List<string>();
        private readonly List<string> _orderCandidates = new List<string>();

        // Shared Topbar controls
        private Slider _opacitySlider;
        private TextBlock _opacityLabel;
        private ToggleButton _hoverOpaqueBtn;
        private ToggleButton _topmostBtn;
        private ToggleButton _autoToggleBtn;
        private Button _modeSwitchBtn;
        private TextBlock _gameLinkText;

        // Containers for 3 modes
        private Border _outerBorder;
        private DockPanel _fullContainer;
        private DockPanel _miniContainer;
        private Border _capsuleContainer;

        // Full Mode controls
        private TextBlock _statusText;
        private WrapPanel _contextSummaryPanel;
        private Border _alertBannerBorder;
        private WrapPanel _alertBannerPanel;
        private TabControl _tabs;
        private TextBox _bpSearchBox;
        private ListBox _bpSearchResults;
        private Panel _bpCardsPanel;
        private TextBlock _bpHintText;
        private TextBox _effSearchBox;
        private ListBox _effSearchResults;
        private Panel _effCardsPanel;
        private Panel _traderPanel;
        private TextBox _orderSearchBox;
        private ListBox _orderSearchResults;
        private Panel _orderCardsPanel;
        private ChainFlowchartView _flowchartView;
        private StackPanel _healthPanel;

        // Mini HUD controls
        private TextBlock _miniStatusText;
        private Border _miniPrevPickBar;
        private WrapPanel _miniPrevPickPanel;
        private Button _miniTabBp;
        private Button _miniTabEff;
        private Button _miniTabOrd;
        private TextBox _miniSearchBox;
        private ListBox _miniSearchResults;
        private StackPanel _miniCardsPanel;

        // Saved bounds for toggling
        private double _fullWidth = 1280, _fullHeight = 860;
        private double _miniWidth = 378, _miniHeight = 520;

        public MainWindow(GameDatabase db, string savePath, bool autoLaunched)
        {
            _db = db;
            _engine = new DecisionEngine(db);
            _activeSavePath = savePath;
            _ctx = new GameStateContext();
            _settings = LifecycleManager.LoadSettings();
            _autoLaunched = autoLaunched;
            _hasSeenGameRunning = autoLaunched || LifecycleManager.IsGameRunning();
            _isMiniHud = _settings.MiniHudMode;
            if (_autoLaunched) this.ShowActivated = false;

            Title = Loc.Pick("风暴之城 决策助手 v" + _db.GameVersion + " (Alt+Q 呼出/隐藏)", "Against the Storm Helper v" + _db.GameVersion + " (Alt+Q Toggle)");
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            Background = BgDark;
            Foreground = TextPrimary;
            FontFamily = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI");
            Topmost = _settings.Topmost;

            // True per-pixel transparent window: background alpha adjustable, text stays opaque
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextHintingMode(this, TextHintingMode.Fixed);

            ApplyWindowIcon();
            BuildUI();
            ApplyWindowMode(false);
            InitSaveAndWatcher();
            StartGameLifecycleTimer();
            StartScreenScanTimer();

            SourceInitialized += OnSourceInitialized;
            Loaded += OnLoaded;
            Closed += OnClosed;
            MouseEnter += (s, e) => { if (_settings.HoverOpaque && !_isCapsule) ApplyOpacity(Math.Max(_settings.WindowOpacity, 0.92)); };
            MouseLeave += (s, e) => { if (_settings.HoverOpaque && !_isCapsule) ApplyOpacity(_settings.WindowOpacity); };
        }

        private void ApplyWindowIcon()
        {
            try
            {
                string icoPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "assets", "app.ico");
                if (File.Exists(icoPath))
                {
                    this.Icon = BitmapFrame.Create(new Uri(icoPath, UriKind.Absolute));
                    try { _nativeIconSmall = new System.Drawing.Icon(icoPath, 24, 24); } catch { }
                    try { _nativeIconBig = new System.Drawing.Icon(icoPath, 48, 48); } catch { }
                    return;
                }
            }
            catch { }

            try
            {
                string exePath = System.Reflection.Assembly.GetExecutingAssembly().Location;
                using (var assoc = System.Drawing.Icon.ExtractAssociatedIcon(exePath))
                {
                    if (assoc != null)
                    {
                        this.Icon = Imaging.CreateBitmapSourceFromHIcon(assoc.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    }
                }
            }
            catch { }
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    if (_nativeIconSmall != null) SendMessage(hwnd, WM_SETICON, (IntPtr)0, _nativeIconSmall.Handle);
                    if (_nativeIconBig != null) SendMessage(hwnd, WM_SETICON, (IntPtr)1, _nativeIconBig.Handle);
                }
            }
            catch { }
            ApplyOpacity(_settings.WindowOpacity);
        }

        // Slider controls BACKGROUND alpha only (text never fades). Keep a tiny min alpha so clicks are not passed through.
        private void ApplyOpacity(double val)
        {
            double clamped = Math.Max(0.08, Math.Min(1.0, val));
            SetBrushAlpha(BgDark, clamped);
            SetBrushAlpha(BgPanel, Math.Min(1.0, clamped * 0.95 + 0.04));
            SetBrushAlpha(BgCard, Math.Min(1.0, clamped * 0.95 + 0.06));
            SetBrushAlpha(BgInput, Math.Min(1.0, clamped + 0.10));
            this.Opacity = 1.0;
        }

        private static void SetBrushAlpha(SolidColorBrush b, double a)
        {
            if (b == null || b.IsFrozen) return;
            var c = b.Color;
            b.Color = Color.FromArgb((byte)Math.Round(Math.Max(0.0, Math.Min(1.0, a)) * 255.0), c.R, c.G, c.B);
        }

        private static void ApplyTextShadowDeep(DependencyObject root)
        {
            if (root == null) return;
            var tb = root as TextBlock;
            if (tb != null) { tb.Effect = TextShadow; return; }
            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                var d = child as DependencyObject;
                if (d != null) ApplyTextShadowDeep(d);
            }
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            try
            {
                var helper = new WindowInteropHelper(this);
                _hwndSource = HwndSource.FromHwnd(helper.Handle);
                if (_hwndSource != null)
                {
                    _hwndSource.AddHook(WndProc);
                    RegisterHotKey(helper.Handle, HOTKEY_ID, MOD_ALT, VK_Q);
                }
            }
            catch { }
            ApplyOpacity(_settings.WindowOpacity);

            if (_autoLaunched)
                this.Topmost = _settings.Topmost; // Never steal focus from Unity DX11 swapchain during boot
        }

        private void OnClosed(object sender, EventArgs e)
        {
            try
            {
                if (_watcher != null) _watcher.Dispose();
                if (_debounceTimer != null) _debounceTimer.Stop();
                if (_gameLifecycleTimer != null) _gameLifecycleTimer.Stop();
                if (_screenScanTimer != null) _screenScanTimer.Stop();
                if (_inputWatchTimer != null) _inputWatchTimer.Stop();
                if (_clickScanDelayTimer != null) _clickScanDelayTimer.Stop();
                if (_clickSettleTimer != null) _clickSettleTimer.Stop();
                if (_nativeIconSmall != null) { _nativeIconSmall.Dispose(); _nativeIconSmall = null; }
                if (_nativeIconBig != null) { _nativeIconBig.Dispose(); _nativeIconBig = null; }
                var helper = new WindowInteropHelper(this);
                UnregisterHotKey(helper.Handle, HOTKEY_ID);
            }
            catch { }
        }

        private void BringToFrontOverGame()
        {
            try
            {
                this.Show();
                if (this.WindowState == WindowState.Minimized)
                    this.WindowState = WindowState.Normal;

                bool keepTop = (_topmostBtn != null && _topmostBtn.IsChecked == true);
                this.Topmost = true;
                this.Activate();
                IntPtr myHwnd = new WindowInteropHelper(this).Handle;
                if (myHwnd != IntPtr.Zero) SetForegroundWindow(myHwnd);

                if (!keepTop)
                {
                    var dropTop = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
                    dropTop.Tick += (s, e) =>
                    {
                        dropTop.Stop();
                        if (_topmostBtn == null || _topmostBtn.IsChecked != true)
                            this.Topmost = false;
                    };
                    dropTop.Start();
                }
            }
            catch { }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_HOTKEY = 0x0312;
            if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID)
            {
                IntPtr fg = GetForegroundWindow();
                IntPtr myHwnd = new WindowInteropHelper(this).Handle;
                if (_isCapsule)
                {
                    _isCapsule = false;
                    ApplyWindowMode(true);
                    BringToFrontOverGame();
                }
                else if (this.IsVisible && this.WindowState != WindowState.Minimized && fg == myHwnd)
                {
                    this.Hide();
                }
                else
                {
                    BringToFrontOverGame();
                }
                handled = true;
            }
            return IntPtr.Zero;
        }

        private void BuildUI()
        {
            _outerBorder = new Border
            {
                Background = BgDark,
                BorderBrush = AccentGold,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5)
            };
            Content = _outerBorder;

            var rootStack = new DockPanel { LastChildFill = true };
            _outerBorder.Child = rootStack;
            ApplyTextShadowDeep(_outerBorder);

            // Capsule Bar (only visible when collapsed)
            _capsuleContainer = BuildCapsuleBar();
            DockPanel.SetDock(_capsuleContainer, Dock.Top);
            rootStack.Children.Add(_capsuleContainer);

            // Custom Draggable Title Bar (visible in Mini & Full modes)
            var titleBar = BuildTitleBar();
            DockPanel.SetDock(titleBar, Dock.Top);
            rootStack.Children.Add(titleBar);

            // Mode Bodies
            var bodyHost = new Grid();
            _miniContainer = BuildMiniHudBody();
            _fullContainer = BuildFullBody();
            bodyHost.Children.Add(_miniContainer);
            bodyHost.Children.Add(_fullContainer);
            rootStack.Children.Add(bodyHost);
        }

        private Border BuildCapsuleBar()
        {
            var brd = new Border
            {
                Background = MakeBrush("#18202E"),
                Padding = new Thickness(8, 5, 6, 5),
                Visibility = Visibility.Collapsed
            };
            brd.MouseLeftButtonDown += (s, e) =>
            {
                if (e.LeftButton == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
            };
            var dp = new DockPanel();
            var expandBtn = MakeButton(Loc.Pick("展开", "Open"), MakeBrush("#2C2618"), AccentGold);
            expandBtn.FontSize = 11;
            expandBtn.Padding = new Thickness(8, 2, 8, 2);
            expandBtn.Click += (s, e) => { _isCapsule = false; ApplyWindowMode(true); };
            DockPanel.SetDock(expandBtn, Dock.Right);
            dp.Children.Add(expandBtn);
            var capLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (this.Icon != null)
            {
                var capImg = new Image { Source = this.Icon, Width = 16, Height = 16, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
                RenderOptions.SetBitmapScalingMode(capImg, BitmapScalingMode.HighQuality);
                capLeft.Children.Add(capImg);
            }
            capLeft.Children.Add(new TextBlock
            {
                Text = this.Icon != null
                    ? Loc.Pick("风暴助手 (Alt+Q)", "AtS Helper (Alt+Q)")
                    : Loc.Pick("⚡ 风暴助手 (Alt+Q)", "⚡ AtS Helper (Alt+Q)"),
                Foreground = AccentGold,
                FontWeight = FontWeights.Bold,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            });
            dp.Children.Add(capLeft);
            brd.Child = dp;
            return brd;
        }

        private void SwitchLanguage(string newLang)
        {
            Loc.CurrentLang = Loc.Normalize(newLang);
            _settings.Language = Loc.CurrentLang;
            LifecycleManager.SaveSettings(_settings);

            double prevL = Left, prevT = Top, prevW = Width, prevH = Height;
            int prevTab = _tabs != null ? _tabs.SelectedIndex : 0;
            string prevFocusType = _flowchartView != null ? _flowchartView.FocusType : "Good";
            string prevFocusId = _flowchartView != null ? _flowchartView.FocusId : "[Crafting] Flour";
            bool prevRetVis = _flowchartView != null && _flowchartView.IsReturnButtonVisible;
            if (!_isCapsule && prevW >= 300 && prevH >= 300)
            {
                if (_isMiniHud) { _miniWidth = prevW; _miniHeight = prevH; }
                else { _fullWidth = prevW; _fullHeight = prevH; }
            }

            Title = Loc.Pick("风暴之城 决策助手 v" + _db.GameVersion + " (Alt+Q 呼出/隐藏)", "Against the Storm Helper v" + _db.GameVersion + " (Alt+Q Toggle)");
            BuildUI();
            if (_flowchartView != null)
            {
                _flowchartView.SetReturnButtonVisible(prevRetVis);
                _flowchartView.FocusOn(prevFocusType, prevFocusId, _ctx);
            }
            if (_tabs != null && prevTab >= 0 && prevTab < _tabs.Items.Count)
                _tabs.SelectedIndex = prevTab;

            ApplyWindowMode(false);
            Left = prevL;
            Top = prevT;

            if (_activeOcrDialog != null && _activeOcrDialog.Cards.Count > 0)
            {
                string names = string.Join(" / ", _activeOcrDialog.Cards.Select(c => c.DisplayTitle));
                _liveSyncLabel = Loc.Pick("👁️ 画面实时同步: ", "👁️ Live OCR: ") + names;
            }
            if (_lastCommittedAutoPick != null && DateTime.UtcNow < _autoPickBannerUntilUtc)
            {
                string kindName = _lastCommittedAutoPick.Kind == RecognizedDialogKind.Blueprints ? Loc.Pick("蓝图", "Blueprint")
                    : (_lastCommittedAutoPick.Kind == RecognizedDialogKind.Cornerstones ? Loc.Pick("基石", "Cornerstone") : Loc.Pick("指令", "Order"));
                string pickName = Loc.Pick(_lastCommittedAutoPick.TitleZh, !string.IsNullOrEmpty(_lastCommittedAutoPick.TitleEn) ? _lastCommittedAutoPick.TitleEn : _lastCommittedAutoPick.TitleZh);
                _autoPickBannerText = Loc.Pick("✅ 已自动记入" + kindName + "：【" + pickName + "】", "✅ Auto-picked " + kindName + ": [" + pickName + "]");
            }
            if (_statusText != null)
            {
                if (!string.IsNullOrEmpty(_liveSyncLabel))
                {
                    _statusText.Text = _liveSyncLabel;
                    _statusText.Foreground = AccentGold;
                }
                else if (_ctx != null && _ctx.IsFromSave)
                {
                    _statusText.Text = Loc.Pick("🟢 已同步 Save.save · ", "🟢 Synced Save.save · ") + _ctx.SyncTime.ToString("HH:mm:ss");
                    _statusText.Foreground = AccentGreen;
                }
            }

            UpdateGameLinkBadge();
            RenderAll();
            ApplyTextShadowDeep(_outerBorder);
        }

        private Border BuildTitleBar()
        {
            var bar = new Border
            {
                Background = BgPanel,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(8, 5, 6, 5)
            };
            bar.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount == 2)
                {
                    _isMiniHud = !_isMiniHud;
                    _settings.MiniHudMode = _isMiniHud;
                    LifecycleManager.SaveSettings(_settings);
                    ApplyWindowMode(true);
                }
                else if (e.LeftButton == MouseButtonState.Pressed)
                {
                    try { DragMove(); } catch { }
                }
            };

            var dp = new DockPanel();

            // Right window buttons
            var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(rightBtns, Dock.Right);

            // Opacity slider + label
            rightBtns.Children.Add(new TextBlock { Text = Loc.Pick("背景", "BG"), FontSize = 11, Foreground = TextMuted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 2, 0) });
            _opacitySlider = new Slider
            {
                Minimum = 0.08,
                Maximum = 1.0,
                Value = Math.Max(0.08, Math.Min(1.0, _settings.WindowOpacity)),
                Width = 58,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = Loc.Pick("拖动调整背景不透明度（文字始终保持清晰，类似直播姬弹幕窗）", "Adjust background opacity (text remains 100% opaque & crisp)")
            };
            _opacitySlider.ValueChanged += (s, e) =>
            {
                _settings.WindowOpacity = _opacitySlider.Value;
                if (_opacityLabel != null) _opacityLabel.Text = Math.Round(_opacitySlider.Value * 100) + "%";
                ApplyOpacity(_settings.WindowOpacity);
                LifecycleManager.SaveSettings(_settings);
            };
            rightBtns.Children.Add(_opacitySlider);

            _opacityLabel = new TextBlock
            {
                Text = Math.Round(_settings.WindowOpacity * 100) + "%",
                FontSize = 10.5,
                Foreground = AccentGold,
                Width = 31,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 3, 0)
            };
            rightBtns.Children.Add(_opacityLabel);

            var langBtn = MakeButton(Loc.IsEn ? "中" : "EN", BgCard, AccentGold);
            langBtn.FontSize = 10;
            langBtn.FontWeight = FontWeights.Bold;
            langBtn.Padding = new Thickness(5, 2, 5, 2);
            langBtn.Margin = new Thickness(2, 0, 0, 0);
            langBtn.ToolTip = Loc.Pick("切换界面语言为英文 (Switch to English)", "Switch UI language to Simplified Chinese (切换中文)");
            langBtn.Click += (s, e) => SwitchLanguage(Loc.IsEn ? "zh" : "en");
            rightBtns.Children.Add(langBtn);

            _hoverOpaqueBtn = MakeIconToggle("👁", _settings.HoverOpaque, Loc.Pick("悬停高清：鼠标移开自动半透，移入自动变清晰", "Hover Opaque: semi-transparent until hovered"));
            _hoverOpaqueBtn.Click += (s, e) =>
            {
                _settings.HoverOpaque = _hoverOpaqueBtn.IsChecked == true;
                LifecycleManager.SaveSettings(_settings);
            };
            rightBtns.Children.Add(_hoverOpaqueBtn);

            _topmostBtn = MakeIconToggle("📌", _settings.Topmost, Loc.Pick("窗口始终置顶悬浮在游戏上方 (Alt+Q 呼出/隐藏)", "Keep window always on top (Alt+Q to toggle)"));
            _topmostBtn.Click += (s, e) =>
            {
                this.Topmost = _topmostBtn.IsChecked == true;
                _settings.Topmost = this.Topmost;
                LifecycleManager.SaveSettings(_settings);
            };
            rightBtns.Children.Add(_topmostBtn);

            _modeSwitchBtn = MakeButton(_isMiniHud ? "🖥" : "🎯", BgCard, AccentGold);
            _modeSwitchBtn.FontSize = 11.5;
            _modeSwitchBtn.Padding = new Thickness(6, 2, 6, 2);
            _modeSwitchBtn.Margin = new Thickness(3, 0, 0, 0);
            _modeSwitchBtn.ToolTip = Loc.Pick("一键切换：极简悬浮 HUD ↔ 完整工作台（含思维导图/全景体检）", "Switch mode: Mini HUD ↔ Full Workbench (Flowchart & Settlement Health)");
            _modeSwitchBtn.Click += (s, e) =>
            {
                _isMiniHud = !_isMiniHud;
                _flowchartView.SetReturnButtonVisible(false);
                _settings.MiniHudMode = _isMiniHud;
                LifecycleManager.SaveSettings(_settings);
                ApplyWindowMode(true);
            };
            rightBtns.Children.Add(_modeSwitchBtn);

            var capBtn = MakeButton("➖", BgCard, TextMuted);
            capBtn.FontSize = 11;
            capBtn.Padding = new Thickness(6, 2, 6, 2);
            capBtn.Margin = new Thickness(3, 0, 0, 0);
            capBtn.ToolTip = Loc.Pick("折叠为顶角迷你小胶囊", "Collapse to mini capsule");
            capBtn.Click += (s, e) => { _isCapsule = true; ApplyWindowMode(true); };
            rightBtns.Children.Add(capBtn);

            var closeBtn = MakeButton("✕", BgCard, AccentRed);
            closeBtn.FontSize = 11;
            closeBtn.Padding = new Thickness(6, 2, 6, 2);
            closeBtn.Margin = new Thickness(3, 0, 0, 0);
            closeBtn.ToolTip = Loc.Pick("关闭助手", "Close Helper");
            closeBtn.Click += (s, e) => { LifecycleManager.SaveSettings(_settings); Close(); };
            rightBtns.Children.Add(closeBtn);

            dp.Children.Add(rightBtns);

            var leftInfo = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (this.Icon != null)
            {
                var titleImg = new Image { Source = this.Icon, Width = 16, Height = 16, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
                RenderOptions.SetBitmapScalingMode(titleImg, BitmapScalingMode.HighQuality);
                leftInfo.Children.Add(titleImg);
            }
            leftInfo.Children.Add(new TextBlock
            {
                Text = this.Icon != null ? Loc.Pick("风暴助手", "AtS Helper") : Loc.Pick("⚡ 风暴助手", "⚡ AtS Helper"),
                FontSize = 12.5,
                FontWeight = FontWeights.Bold,
                Foreground = AccentGold,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            _gameLinkText = new TextBlock { Text = "", FontSize = 10.5, Foreground = TextMuted, VerticalAlignment = VerticalAlignment.Center };
            leftInfo.Children.Add(_gameLinkText);
            dp.Children.Add(leftInfo);

            bar.Child = dp;
            return bar;
        }

        private void ApplyWindowMode(bool reposition)
        {
            var wa = SystemParameters.WorkArea;
            if (_isCapsule)
            {
                _capsuleContainer.Visibility = Visibility.Visible;
                _miniContainer.Visibility = Visibility.Collapsed;
                _fullContainer.Visibility = Visibility.Collapsed;
                MinWidth = 220;
                MinHeight = 36;
                Width = 228;
                Height = 36;
                if (reposition)
                {
                    Left = wa.Right - Width - 12;
                    Top = wa.Top + 12;
                }
                ApplyOpacity(Math.Max(0.75, _settings.WindowOpacity));
            }
            else if (_isMiniHud)
            {
                _capsuleContainer.Visibility = Visibility.Collapsed;
                _miniContainer.Visibility = Visibility.Visible;
                _fullContainer.Visibility = Visibility.Collapsed;
                MinWidth = 320;
                MinHeight = 360;
                Width = _miniWidth;
                Height = _miniHeight;
                if (reposition || Left > wa.Right - 100 || Left < wa.Left - 50)
                {
                    Left = wa.Right - Width - 14;
                    Top = wa.Top + 16;
                }
                if (_modeSwitchBtn != null) _modeSwitchBtn.Content = "🖥";
                ApplyOpacity(_settings.WindowOpacity);
                RenderMiniHud();
            }
            else
            {
                _capsuleContainer.Visibility = Visibility.Collapsed;
                _miniContainer.Visibility = Visibility.Collapsed;
                _fullContainer.Visibility = Visibility.Visible;
                MinWidth = 760;
                MinHeight = 560;
                Width = Math.Min(_fullWidth, wa.Width - 20);
                Height = Math.Min(_fullHeight, wa.Height - 20);
                Left = wa.Left + (wa.Width - Width) / 2.0;
                Top = wa.Top + Math.Max(10, (wa.Height - Height) / 2.0);
                if (_modeSwitchBtn != null) _modeSwitchBtn.Content = "🎯";
                ApplyOpacity(_settings.WindowOpacity);
                if (_fullUiDirty)
                {
                    _fullUiDirty = false;
                    RenderFullWorkbench();
                }
            }
        }

        // =================== MINI HUD MODE ===================
        private DockPanel BuildMiniHudBody()
        {
            var dock = new DockPanel { Margin = new Thickness(7, 5, 7, 7), LastChildFill = true };

            // Top mini status line
            var statRow = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
            DockPanel.SetDock(statRow, Dock.Top);
            var refBtn = MakeButton("🔄", BgCard, TextPrimary);
            refBtn.FontSize = 11;
            refBtn.Padding = new Thickness(6, 1, 6, 1);
            refBtn.ToolTip = Loc.Pick("立即刷新存档并强制重新识别当前游戏画面", "Refresh save file & force live screen scan");
            refBtn.Click += (s, e) => { ReloadSaveAsync(true); TriggerScreenScan(true); };
            DockPanel.SetDock(refBtn, Dock.Right);
            statRow.Children.Add(refBtn);

            _miniStatusText = new TextBlock { Text = Loc.Pick("加载中...", "Loading..."), FontSize = 11, Foreground = TextMuted, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            statRow.Children.Add(_miniStatusText);
            dock.Children.Add(statRow);

            // 3 Core Decision Tab Pills
            var tabRow = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(tabRow, Dock.Top);
            _miniTabBp = MakeMiniTabButton(Loc.Pick("🏗️ 蓝图", "🏗️ Blueprints"), 0);
            _miniTabEff = MakeMiniTabButton(Loc.Pick("💎 基石/商", "💎 Perks"), 1);
            _miniTabOrd = MakeMiniTabButton(Loc.Pick("📜 指令", "📜 Orders"), 2);
            tabRow.Children.Add(_miniTabBp);
            tabRow.Children.Add(_miniTabEff);
            tabRow.Children.Add(_miniTabOrd);
            dock.Children.Add(tabRow);

            // Compact Search Bar
            var searchStack = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(searchStack, Dock.Top);
            var sr = new DockPanel();
            var clrBtn = MakeButton(Loc.Pick("清空", "Clear"), BgCard, TextMuted);
            clrBtn.FontSize = 10.5;
            clrBtn.Padding = new Thickness(6, 2, 6, 2);
            clrBtn.Margin = new Thickness(4, 0, 0, 0);
            clrBtn.Click += (s, e) =>
            {
                if (_miniTabIndex == 0) _bpCandidates.Clear();
                else if (_miniTabIndex == 1) _effCandidates.Clear();
                else _orderCandidates.Clear();
                RenderAll();
            };
            DockPanel.SetDock(clrBtn, Dock.Right);
            sr.Children.Add(clrBtn);

            _miniSearchBox = MakeSearchBox(Loc.Pick("添加候选项（中文/英文/物资名）...", "Add candidate (name / good)..."));
            _miniSearchBox.FontSize = 11.5;
            _miniSearchBox.Padding = new Thickness(6, 4, 6, 4);
            _miniSearchBox.TextChanged += (s, e) => UpdateMiniSearch();
            sr.Children.Add(_miniSearchBox);
            searchStack.Children.Add(sr);

            _miniSearchResults = new ListBox
            {
                MaxHeight = 120,
                Background = BgPanel,
                BorderBrush = BorderSubtle,
                Foreground = TextPrimary,
                Visibility = Visibility.Collapsed,
                Margin = new Thickness(0, 3, 0, 0),
                FontSize = 11.5
            };
            _miniSearchResults.PreviewMouseLeftButtonUp += (s, e) =>
            {
                var item = _miniSearchResults.SelectedItem as ListBoxItem;
                if (item != null && item.Tag is string)
                {
                    string id = (string)item.Tag;
                    if (_miniTabIndex == 0 && !_bpCandidates.Contains(id)) _bpCandidates.Add(id);
                    else if (_miniTabIndex == 1 && !_effCandidates.Contains(id)) _effCandidates.Add(id);
                    else if (_miniTabIndex == 2 && !_orderCandidates.Contains(id)) _orderCandidates.Add(id);
                    _miniSearchResults.Visibility = Visibility.Collapsed;
                    _miniSearchBox.Text = "";
                    RenderAll();
                }
            };
            searchStack.Children.Add(_miniSearchResults);
            dock.Children.Add(searchStack);

            // Previous-round quick-confirm strip (shown when consecutive blueprint pick screen changes before Save.save flushes)
            _miniPrevPickBar = new Border
            {
                Background = MakeBrush("#252217"),
                BorderBrush = AccentGold,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(0, 0, 0, 5),
                Visibility = Visibility.Collapsed
            };
            DockPanel.SetDock(_miniPrevPickBar, Dock.Top);
            _miniPrevPickPanel = new WrapPanel();
            _miniPrevPickBar.Child = _miniPrevPickPanel;
            dock.Children.Add(_miniPrevPickBar);

            // Cards scroll list
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _miniCardsPanel = new StackPanel();
            sv.Content = _miniCardsPanel;
            dock.Children.Add(sv);
            return dock;
        }

        private Button MakeMiniTabButton(string text, int index)
        {
            var btn = new Button
            {
                Content = text,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(4, 4, 4, 4),
                Margin = new Thickness(index == 0 ? 0 : 2, 0, index == 2 ? 0 : 2, 0),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };
            btn.Click += (s, e) =>
            {
                _miniTabIndex = index;
                _miniSearchResults.Visibility = Visibility.Collapsed;
                RenderMiniHud();
            };
            return btn;
        }

        private void UpdateMiniSearch()
        {
            string q = (_miniSearchBox.Text ?? "").Trim();
            if (q.Length == 0 || q.StartsWith("添加候选项") || q.StartsWith("Add candidate"))
            {
                _miniSearchResults.Visibility = Visibility.Collapsed;
                return;
            }
            string ql = q.ToLowerInvariant();
            _miniSearchResults.Items.Clear();

            if (_miniTabIndex == 0)
            {
                foreach (var b in _db.Buildings.Where(x => x.IsActive && (
                    x.ZhName.ToLowerInvariant().Contains(ql) || x.EnName.ToLowerInvariant().Contains(ql)
                    || x.Recipes.Any(r => _db.GoodZh(r.OutputGoodId).ToLowerInvariant().Contains(ql) || _db.GoodEn(r.OutputGoodId).ToLowerInvariant().Contains(ql))
                )).Take(10))
                {
                    _miniSearchResults.Items.Add(new ListBoxItem { Content = "[" + b.KindName + "] " + b.DisplayName, Tag = b.Id, Foreground = TextPrimary, Padding = new Thickness(5, 3, 5, 3) });
                }
            }
            else if (_miniTabIndex == 1)
            {
                foreach (var ef in _db.Effects.Where(x => (!string.IsNullOrEmpty(x.ZhName) || !string.IsNullOrEmpty(x.EnName)) && (
                    x.ZhName.ToLowerInvariant().Contains(ql) || (x.EnName ?? "").ToLowerInvariant().Contains(ql)
                    || (x.DescZh ?? "").ToLowerInvariant().Contains(ql) || (x.DescEn ?? "").ToLowerInvariant().Contains(ql))).OrderByDescending(x => x.Rarity).Take(10))
                {
                    _miniSearchResults.Items.Add(new ListBoxItem { Content = ef.DisplayName, Tag = ef.Id, Foreground = TextPrimary, Padding = new Thickness(5, 3, 5, 3) });
                }
            }
            else
            {
                foreach (var o in _db.Orders.Where(x => x.ZhName.ToLowerInvariant().Contains(ql) || (x.EnName ?? "").ToLowerInvariant().Contains(ql) || x.Id.ToLowerInvariant().Contains(ql)).Take(10))
                {
                    _miniSearchResults.Items.Add(new ListBoxItem { Content = o.DisplayName, Tag = o.Id, Foreground = TextPrimary, Padding = new Thickness(5, 3, 5, 3) });
                }
            }
            _miniSearchResults.Visibility = _miniSearchResults.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void RenderMiniHud()
        {
            if (_miniCardsPanel == null) return;
            RenderMiniHudCore();
            ApplyTextShadowDeep(_miniContainer);
        }

        private void RenderMiniHudCore()
        {
            // Style active tab pill
            Button[] tabs = { _miniTabBp, _miniTabEff, _miniTabOrd };
            for (int i = 0; i < 3; i++)
            {
                bool active = (i == _miniTabIndex);
                tabs[i].Background = active ? MakeBrush("#2C2618") : BgPanel;
                tabs[i].BorderBrush = active ? AccentGold : BorderSubtle;
                tabs[i].Foreground = active ? AccentGold : TextMuted;
            }

            string baseStatus = _db.BiomeName(_ctx.BiomeId) + " Y" + _ctx.Year + " " + _ctx.SeasonName
                + Loc.Pick(" · 敌意Lv.", " · Hostility ") + _ctx.HostilityLevel
                + (_ctx.ActiveRelics.Count > 0 ? (Loc.Pick(" · 事件", " · Events ") + _ctx.ActiveRelics.Count) : "");
            if (!string.IsNullOrEmpty(_liveSyncLabel))
            {
                _miniStatusText.Text = _liveSyncLabel;
                _miniStatusText.Foreground = AccentGold;
                _miniStatusText.ToolTip = baseStatus;
            }
            else
            {
                _miniStatusText.Text = baseStatus;
                _miniStatusText.Foreground = TextMuted;
                _miniStatusText.ToolTip = null;
            }

            if (_miniPrevPickBar != null && _miniPrevPickPanel != null)
            {
                _miniPrevPickPanel.Children.Clear();
                if (_miniTabIndex == 0 && _prevOcrBlueprints.Count > 0)
                {
                    _miniPrevPickPanel.Children.Add(new TextBlock
                    {
                        Text = Loc.Pick("上轮选了：", "Last pick: "),
                        FontSize = 10.5,
                        Foreground = AccentGold,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 3, 2)
                    });
                    foreach (var prevId in _prevOcrBlueprints.ToList())
                    {
                        string capId = prevId;
                        var pb = MakeButton("+" + _db.BuildingName(capId), MakeBrush("#1E3A2A"), AccentGreen);
                        pb.FontSize = 10;
                        pb.Padding = new Thickness(4, 1, 4, 1);
                        pb.Margin = new Thickness(0, 0, 3, 2);
                        pb.ToolTip = Loc.Pick("记入本局已选蓝图并立即重算本轮评分", "Add to unlocked blueprints and recalculate scores");
                        pb.Click += (s, e) =>
                        {
                            _sessionTempBuildings.Add(capId);
                            _ctx.ManualTempBuildings.Add(capId);
                            _prevOcrBlueprints.Clear();
                            RenderAll();
                        };
                        _miniPrevPickPanel.Children.Add(pb);
                    }
                    var skipBtn = MakeButton(Loc.Pick("跳过", "Skip"), BgCard, TextMuted);
                    skipBtn.FontSize = 10;
                    skipBtn.Padding = new Thickness(4, 1, 4, 1);
                    skipBtn.Margin = new Thickness(0, 0, 0, 2);
                    skipBtn.Click += (s, e) => { _prevOcrBlueprints.Clear(); RenderMiniHud(); };
                    _miniPrevPickPanel.Children.Add(skipBtn);
                    _miniPrevPickBar.Background = MakeBrush("#252217");
                    _miniPrevPickBar.BorderBrush = AccentGold;
                    _miniPrevPickBar.Visibility = Visibility.Visible;
                }
                else if (!string.IsNullOrEmpty(_autoPickBannerText) && DateTime.UtcNow < _autoPickBannerUntilUtc && _lastCommittedAutoPick != null)
                {
                    _miniPrevPickPanel.Children.Add(new TextBlock
                    {
                        Text = _autoPickBannerText,
                        FontSize = 10.5,
                        Foreground = AccentGreen,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 5, 1)
                    });
                    var undoBtn = MakeButton(Loc.Pick("撤销", "Undo"), BgCard, TextMuted);
                    undoBtn.FontSize = 10;
                    undoBtn.Padding = new Thickness(4, 1, 4, 1);
                    undoBtn.Click += (s, e) =>
                    {
                        var pk = _lastCommittedAutoPick;
                        if (pk != null)
                        {
                            if (pk.Kind == RecognizedDialogKind.Blueprints)
                            {
                                _sessionTempBuildings.Remove(pk.CardId);
                                _ctx.ManualTempBuildings.Remove(pk.CardId);
                            }
                            else if (pk.Kind == RecognizedDialogKind.Cornerstones)
                            {
                                _sessionTempCornerstones.Remove(pk.CardId);
                                _ctx.ManualTempCornerstones.Remove(pk.CardId);
                            }
                            else if (pk.Kind == RecognizedDialogKind.Orders)
                            {
                                _sessionTempOrders.Remove(pk.CardId);
                                _ctx.ManualTempOrders.Remove(pk.CardId);
                            }
                        }
                        _lastCommittedAutoPick = null;
                        _autoPickBannerText = "";
                        _autoPickBannerUntilUtc = DateTime.MinValue;
                        RenderAll();
                    };
                    _miniPrevPickPanel.Children.Add(undoBtn);
                    _miniPrevPickBar.Background = MakeBrush("#14281C");
                    _miniPrevPickBar.BorderBrush = AccentGreen;
                    _miniPrevPickBar.Visibility = Visibility.Visible;
                }
                else
                {
                    _miniPrevPickBar.Visibility = Visibility.Collapsed;
                }
            }

            _miniCardsPanel.Children.Clear();
            if (_miniTabIndex == 0)
            {
                var evals = _bpCandidates.Select(id => _engine.EvaluateBuilding(id, _ctx)).OrderByDescending(e => e.TotalScore).ToList();
                if (evals.Count == 0)
                {
                    _miniCardsPanel.Children.Add(MakeMiniEmpty(Loc.Pick("暂无候选蓝图，在上方搜索添加。", "No blueprint candidates. Search above to add.")));
                    return;
                }
                foreach (var ev in evals)
                {
                    _miniCardsPanel.Children.Add(BuildMiniEvalCard(ev, true,
                        () => { _bpCandidates.Remove(ev.ItemId); RenderAll(); },
                        () => { _sessionTempBuildings.Add(ev.ItemId); _ctx.ManualTempBuildings.Add(ev.ItemId); _bpCandidates.Remove(ev.ItemId); RenderAll(); },
                        () => OpenFlowchartFromMini("Building", ev.ItemId)));
                }
            }
            else if (_miniTabIndex == 1)
            {
                if (_ctx.VisitingTrader != null && _ctx.VisitingTrader.IsArrived)
                {
                    var wp = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
                    foreach (var oe in _ctx.VisitingTrader.OfferedEffects.Where(x => !x.Sold))
                    {
                        EffectInfo ei;
                        string lbl = _db.EffectsById.TryGetValue(oe.EffectId, out ei) ? ei.DisplayName : oe.EffectId;
                        string cap = oe.EffectId;
                        var b = MakeButton("🛒" + lbl, MakeBrush("#252217"), AccentGold);
                        b.FontSize = 10.5;
                        b.Padding = new Thickness(5, 2, 5, 2);
                        b.Margin = new Thickness(0, 0, 3, 3);
                        b.Click += (s, e) => { if (!_effCandidates.Contains(cap)) { _effCandidates.Add(cap); RenderAll(); } };
                        wp.Children.Add(b);
                    }
                    if (wp.Children.Count > 0) _miniCardsPanel.Children.Add(wp);
                }

                var evals = _effCandidates.Select(id => _engine.EvaluateEffect(id, _ctx)).OrderByDescending(e => e.TotalScore).ToList();
                if (evals.Count == 0)
                {
                    _miniCardsPanel.Children.Add(MakeMiniEmpty(Loc.Pick("暂无候选基石，上方搜索或点商人特权。", "No cornerstone candidates. Search above or click a trader perk.")));
                    return;
                }
                foreach (var ev in evals)
                {
                    _miniCardsPanel.Children.Add(BuildMiniEvalCard(ev, false,
                        () => { _effCandidates.Remove(ev.ItemId); RenderAll(); },
                        () => { _sessionTempCornerstones.Add(ev.ItemId); _ctx.ManualTempCornerstones.Add(ev.ItemId); _effCandidates.Remove(ev.ItemId); RenderAll(); },
                        null));
                }
            }
            else
            {
                var orderItems = new List<EvaluationResult>();
                if (!_hasOcrOrderOverride)
                {
                    foreach (var slot in _ctx.Orders.Where(o => !o.Picked && !o.Completed && !o.Failed))
                        foreach (var pk in slot.Picks)
                            orderItems.Add(_engine.EvaluateOrder(pk.ModelId, pk.Rewards, _ctx));
                }
                foreach (var oid in _orderCandidates)
                {
                    // Reuse reward info from the save if this pick option is already known
                    List<string> rw = null;
                    foreach (var slot in _ctx.Orders)
                        foreach (var pk in slot.Picks)
                            if (rw == null && string.Equals(pk.ModelId, oid, StringComparison.OrdinalIgnoreCase) && pk.Rewards.Count > 0)
                                rw = pk.Rewards;
                    orderItems.Add(_engine.EvaluateOrder(oid, rw, _ctx));
                }
                if (orderItems.Count == 0)
                {
                    var shownOrderIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var ao in _ctx.Orders.Where(o => o.Picked && !o.Completed && !o.Failed).Take(4))
                    {
                        var ev = _engine.EvaluateOrder(ao.ModelId, ao.Rewards, _ctx);
                        ev.Subtitle = Loc.Pick("进行中", "Active");
                        orderItems.Add(ev);
                        shownOrderIds.Add(ao.ModelId);
                    }
                    foreach (var moid in _ctx.ManualTempOrders)
                    {
                        if (shownOrderIds.Contains(moid)) continue;
                        var ev = _engine.EvaluateOrder(moid, null, _ctx);
                        ev.Subtitle = Loc.Pick("进行中 · 已自动记入", "Active · Auto-picked");
                        orderItems.Add(ev);
                    }
                }
                if (orderItems.Count == 0)
                {
                    _miniCardsPanel.Children.Add(MakeMiniEmpty(Loc.Pick("暂无待选指令，上方搜索指令名。", "No pending orders. Search order name above.")));
                    return;
                }
                foreach (var ev in orderItems.OrderByDescending(x => x.TotalScore))
                {
                    string captured = ev.ItemId;
                    _miniCardsPanel.Children.Add(BuildMiniEvalCard(ev, false,
                        _orderCandidates.Contains(captured) ? (Action)(() => { _orderCandidates.Remove(captured); RenderAll(); }) : null,
                        null, null));
                }
            }
        }

        private void OpenFlowchartFromMini(string focusType, string focusId)
        {
            _isMiniHud = false;
            _flowchartView.SetReturnButtonVisible(true);
            _tabs.SelectedIndex = 3;
            ApplyWindowMode(true);
            _flowchartView.FocusOn(focusType, focusId, _ctx);
        }

        private Border BuildMiniEvalCard(EvaluationResult ev, bool isBuilding, Action onRemove, Action onPick, Action onMap)
        {
            var tierBrush = MakeBrush(ev.TierColorHex ?? "#93A1B8");
            var card = new Border
            {
                Background = BgPanel,
                BorderBrush = ev.IsBrokenChain ? AccentRed : (ev.IsRescueLink ? AccentGold : BorderSubtle),
                BorderThickness = new Thickness(ev.IsBrokenChain || ev.IsRescueLink ? 1.5 : 1),
                CornerRadius = new CornerRadius(6),
                Margin = new Thickness(0, 0, 0, 5),
                Padding = new Thickness(8, 6, 8, 6)
            };

            var sp = new StackPanel();
            var r1 = new DockPanel();

            var rightActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(rightActions, Dock.Right);
            if (isBuilding && onMap != null)
            {
                var mb = MakeButton(Loc.Pick("导图", "Map"), BgCard, AccentGold);
                mb.FontSize = 10; mb.Padding = new Thickness(5, 1, 5, 1); mb.Margin = new Thickness(2, 0, 0, 0);
                mb.ToolTip = Loc.Pick("打开产业链思维导图/流程图", "Open Supply-Chain Flowchart");
                mb.Click += (s, e) => onMap();
                rightActions.Children.Add(mb);
            }
            if (onPick != null)
            {
                var pb = MakeButton(Loc.Pick("选", "Pick"), MakeBrush("#1E3A2A"), AccentGreen);
                pb.FontSize = 10; pb.Padding = new Thickness(5, 1, 5, 1); pb.Margin = new Thickness(2, 0, 0, 0);
                pb.ToolTip = Loc.Pick("选定记入本局并重算", "Record as picked and recalculate");
                pb.Click += (s, e) => onPick();
                rightActions.Children.Add(pb);
            }
            if (onRemove != null)
            {
                var xb = MakeButton("✕", BgCard, TextMuted);
                xb.FontSize = 10; xb.Padding = new Thickness(4, 1, 4, 1); xb.Margin = new Thickness(2, 0, 0, 0);
                xb.Click += (s, e) => onRemove();
                rightActions.Children.Add(xb);
            }
            r1.Children.Add(rightActions);

            var badge = new Border
            {
                Background = tierBrush,
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(badge, Dock.Left);
            badge.Child = new TextBlock { Text = ev.Tier + " " + ev.TotalScore, FontWeight = FontWeights.Bold, FontSize = 11.5, Foreground = MakeBrush("#11151D") };
            r1.Children.Add(badge);

            r1.Children.Add(new TextBlock
            {
                Text = ev.Title + (ev.IsBrokenChain ? Loc.Pick(" (断链)", " (Broken)") : ""),
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                Foreground = TextPrimary,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            sp.Children.Add(r1);

            // Compact Recipe chips row
            if (ev.RecipeDiags.Count > 0)
            {
                var chips = new WrapPanel { Margin = new Thickness(0, 4, 0, 1) };
                foreach (var rd in ev.RecipeDiags)
                {
                    string icon = rd.IsBroken ? "🔴" : (rd.Readiness >= 0.75 ? "🟢" : "🟡");
                    chips.Children.Add(new TextBlock
                    {
                        Text = icon + rd.OutputGoodZh + GameDatabase.StarsStr(rd.Stars) + "  ",
                        FontSize = 11.5,
                        Foreground = rd.IsBroken ? AccentRed : (rd.Readiness >= 0.75 ? AccentGreen : AccentYellow)
                    });
                }
                sp.Children.Add(chips);
            }

            // Top 2-3 decisive reasons (Warnings first, then critical pros)
            int shown = 0;
            foreach (var w in ev.Warnings)
            {
                if (w.StartsWith("   ↳")) continue;
                sp.Children.Add(new TextBlock { Text = w, FontSize = 11.5, Foreground = w.StartsWith("🔴") ? AccentRed : AccentYellow, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) });
                shown++;
                if (shown >= 2) break;
            }
            foreach (var p in ev.Pros)
            {
                if (shown >= 3) break;
                sp.Children.Add(new TextBlock { Text = p, FontSize = 11.5, Foreground = p.StartsWith("🔥") || p.StartsWith("⚡") || p.StartsWith("⛈️") || p.StartsWith("🏆") || p.StartsWith("🚨") ? AccentGold : AccentGreen, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) });
                shown++;
            }

            card.Child = sp;
            return card;
        }

        private Border MakeMiniEmpty(string msg)
        {
            return new Border
            {
                Background = BgPanel,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12),
                Child = new TextBlock { Text = msg, FontSize = 11.5, Foreground = TextMuted, TextWrapping = TextWrapping.Wrap }
            };
        }

        // =================== FULL WORKBENCH MODE ===================
        private DockPanel BuildFullBody()
        {
            var dock = new DockPanel { LastChildFill = true };

            // Top full status strip
            var bar = new Border
            {
                Background = MakeBrush("#151B26"),
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(12, 6, 12, 6)
            };
            DockPanel.SetDock(bar, Dock.Top);
            var barDp = new DockPanel();
            var btns = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(btns, Dock.Right);
            var refBtn = MakeButton(Loc.Pick("🔄 刷新存档", "🔄 Refresh"), BgCard, TextPrimary);
            refBtn.Click += (s, e) => { ReloadSaveAsync(true); TriggerScreenScan(true); };
            btns.Children.Add(refBtn);
            var pickBtn = MakeButton(Loc.Pick("📂 选存档", "📂 Save File"), BgCard, TextMuted);
            pickBtn.Margin = new Thickness(6, 0, 0, 0);
            pickBtn.Click += OnChooseSaveFile;
            btns.Children.Add(pickBtn);
            _autoToggleBtn = MakeToggle(Loc.Pick("⚡ 随游戏启停", "⚡ Auto-Launch"), LifecycleManager.IsAutoStartRegistered());
            _autoToggleBtn.Margin = new Thickness(6, 0, 0, 0);
            _autoToggleBtn.Click += (s, e) =>
            {
                bool en = _autoToggleBtn.IsChecked == true;
                string exePath = System.Reflection.Assembly.GetExecutingAssembly().Location;
                LifecycleManager.SetAutoStart(en, exePath);
                _settings.AutoStartWithGame = en;
                _settings.AutoCloseWithGame = en;
                UpdateGameLinkBadge();
            };
            btns.Children.Add(_autoToggleBtn);
            barDp.Children.Add(btns);

            _statusText = new TextBlock { Text = Loc.Pick("正在初始化...", "Initializing..."), FontSize = 12, Foreground = TextMuted, VerticalAlignment = VerticalAlignment.Center };
            barDp.Children.Add(_statusText);
            bar.Child = barDp;
            dock.Children.Add(bar);

            // Context pills
            var ctxBar = new Border
            {
                Background = MakeBrush("#141923"),
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(12, 5, 12, 5)
            };
            DockPanel.SetDock(ctxBar, Dock.Top);
            _contextSummaryPanel = new WrapPanel();
            ctxBar.Child = _contextSummaryPanel;
            dock.Children.Add(ctxBar);

            // Live Alert Banner
            _alertBannerBorder = new Border
            {
                Background = MakeBrush("#231A1A"),
                BorderBrush = AccentRed,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(12, 4, 12, 4),
                Visibility = Visibility.Collapsed
            };
            DockPanel.SetDock(_alertBannerBorder, Dock.Top);
            _alertBannerPanel = new WrapPanel();
            _alertBannerBorder.Child = _alertBannerPanel;
            dock.Children.Add(_alertBannerBorder);

            // Tabs
            _tabs = new TabControl { Background = BgDark, BorderThickness = new Thickness(0), Margin = new Thickness(8, 6, 8, 8) };
            _tabs.Items.Add(CreateTab(Loc.Pick("🏗️ 蓝图决策", "🏗️ Blueprints"), BuildBlueprintTab()));
            _tabs.Items.Add(CreateTab(Loc.Pick("💎 基石与商人", "💎 Cornerstones & Trader"), BuildEffectTab()));
            _tabs.Items.Add(CreateTab(Loc.Pick("📜 女王指令", "📜 Queen's Orders"), BuildOrderTab()));

            _flowchartView = new ChainFlowchartView(_db, _engine, () =>
            {
                _isMiniHud = true;
                _flowchartView.SetReturnButtonVisible(false);
                _settings.MiniHudMode = true;
                LifecycleManager.SaveSettings(_settings);
                ApplyWindowMode(true);
            });
            _tabs.Items.Add(CreateTab(Loc.Pick("🔗 产业链思维导图", "🔗 Supply-Chain Flowchart"), _flowchartView));
            _tabs.Items.Add(CreateTab(Loc.Pick("🧭 全景局势与体检", "🧭 Settlement Overview"), BuildHealthTab()));
            _tabs.SelectionChanged += (s, e) =>
            {
                if (_isMiniHud || _isCapsule || _ctx == null) return;
                if (_tabs.SelectedIndex == 3 && _flowchartView != null) _flowchartView.RefreshContext(_ctx);
                else if (_tabs.SelectedIndex == 4) RenderHealthReport();
            };
            dock.Children.Add(_tabs);

            return dock;
        }

        private TabItem CreateTab(string header, UIElement content)
        {
            return new TabItem
            {
                Header = new TextBlock { Text = header, FontSize = 13, FontWeight = FontWeights.SemiBold, Padding = new Thickness(8, 4, 8, 4) },
                Content = content,
                Background = BgPanel,
                Foreground = TextPrimary
            };
        }

        private UIElement BuildBlueprintTab()
        {
            var dock = new DockPanel { Margin = new Thickness(4) };
            var top = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };
            DockPanel.SetDock(top, Dock.Top);
            var row = new DockPanel();
            var qBtns = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(qBtns, Dock.Right);
            var clr = MakeButton(Loc.Pick("清空对比", "Clear All"), BgCard, TextMuted);
            clr.Margin = new Thickness(6, 0, 0, 0);
            clr.Click += (s, e) => { _bpCandidates.Clear(); RenderAll(); };
            qBtns.Children.Add(clr);
            var demo = MakeButton(Loc.Pick("示例: 面包店 vs 磨坊", "Demo: Bakery vs Mill"), MakeBrush("#2C2618"), AccentGold);
            demo.Margin = new Thickness(6, 0, 0, 0);
            demo.Click += (s, e) =>
            {
                _bpCandidates.Clear();
                _bpCandidates.AddRange(new[] { "Bakery", "Rain Mill", "Provisioner", "Carpenter" });
                RenderAll();
            };
            qBtns.Children.Add(demo);
            row.Children.Add(qBtns);

            _bpSearchBox = MakeSearchBox(Loc.Pick("搜索建筑名（中文/英文）或产出物资（如：面粉、饼干、木板、工具）...", "Search building name or produced good (e.g., Flour, Biscuits, Planks, Tools)..."));
            _bpSearchBox.TextChanged += (s, e) => UpdateBlueprintSearch();
            row.Children.Add(_bpSearchBox);
            top.Children.Add(row);

            _bpSearchResults = new ListBox { MaxHeight = 140, Background = BgPanel, BorderBrush = BorderSubtle, Foreground = TextPrimary, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 0) };
            _bpSearchResults.PreviewMouseLeftButtonUp += (s, e) =>
            {
                var item = _bpSearchResults.SelectedItem as ListBoxItem;
                if (item != null && item.Tag is string)
                {
                    string bid = (string)item.Tag;
                    if (!_bpCandidates.Contains(bid)) _bpCandidates.Add(bid);
                    _bpSearchResults.Visibility = Visibility.Collapsed;
                    _bpSearchBox.Text = "";
                    RenderAll();
                }
            };
            top.Children.Add(_bpSearchResults);
            _bpHintText = new TextBlock { Text = Loc.Pick("提示：输入物资名（如“面粉”）可搜出所有产面粉建筑；点击「查看产业链思维导图」可直观查看上下游流程图。", "Tip: Type a good name (e.g., Flour) to find all producers; click View Flowchart to inspect chains."), FontSize = 11.5, Foreground = TextMuted, Margin = new Thickness(0, 4, 0, 0) };
            top.Children.Add(_bpHintText);
            dock.Children.Add(top);

            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _bpCardsPanel = new WrapPanel();
            sv.Content = _bpCardsPanel;
            dock.Children.Add(sv);
            return dock;
        }

        private void UpdateBlueprintSearch()
        {
            string q = (_bpSearchBox.Text ?? "").Trim();
            if (q.Length == 0 || q.StartsWith("搜索建筑名") || q.StartsWith("Search building")) { _bpSearchResults.Visibility = Visibility.Collapsed; return; }
            string ql = q.ToLowerInvariant();
            _bpSearchResults.Items.Clear();
            foreach (var b in _db.Buildings.Where(x => x.IsActive && (
                x.ZhName.ToLowerInvariant().Contains(ql) || x.EnName.ToLowerInvariant().Contains(ql)
                || x.Recipes.Any(r => _db.GoodZh(r.OutputGoodId).ToLowerInvariant().Contains(ql) || _db.GoodEn(r.OutputGoodId).ToLowerInvariant().Contains(ql)))).Take(16))
            {
                string label = Loc.IsEn ? ("[" + b.KindEn + "] " + b.EnName) : ("[" + b.KindZh + "] " + b.ZhName + " (" + b.EnName + ")");
                _bpSearchResults.Items.Add(new ListBoxItem { Content = label, Tag = b.Id, Foreground = TextPrimary, Padding = new Thickness(6, 3, 6, 3) });
            }
            _bpSearchResults.Visibility = _bpSearchResults.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void RenderBlueprintCards()
        {
            if (_bpCardsPanel == null) return;
            _bpCardsPanel.Children.Clear();
            var evals = _bpCandidates.Select(id => _engine.EvaluateBuilding(id, _ctx)).OrderByDescending(e => e.TotalScore).ToList();
            foreach (var ev in evals)
            {
                _bpCardsPanel.Children.Add(BuildEvalCard(ev, 395,
                    () => { _bpCandidates.Remove(ev.ItemId); RenderAll(); },
                    () => { _sessionTempBuildings.Add(ev.ItemId); _ctx.ManualTempBuildings.Add(ev.ItemId); _bpCandidates.Remove(ev.ItemId); RenderAll(); },
                    () => { _tabs.SelectedIndex = 3; _flowchartView.FocusOn("Building", ev.ItemId, _ctx); }));
            }
        }

        private UIElement BuildEffectTab()
        {
            var dock = new DockPanel { Margin = new Thickness(4) };
            var top = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };
            DockPanel.SetDock(top, Dock.Top);
            _traderPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
            top.Children.Add(_traderPanel);
            var row = new DockPanel();
            var clr = MakeButton(Loc.Pick("清空对比", "Clear All"), BgCard, TextMuted);
            clr.Margin = new Thickness(6, 0, 0, 0);
            clr.Click += (s, e) => { _effCandidates.Clear(); RenderAll(); };
            DockPanel.SetDock(clr, Dock.Right);
            row.Children.Add(clr);
            _effSearchBox = MakeSearchBox(Loc.Pick("搜索基石/增益中文名、英文名或关键词...", "Search cornerstone/perk name or keyword..."));
            _effSearchBox.TextChanged += (s, e) => UpdateEffectSearch();
            row.Children.Add(_effSearchBox);
            top.Children.Add(row);
            _effSearchResults = new ListBox { MaxHeight = 140, Background = BgPanel, BorderBrush = BorderSubtle, Foreground = TextPrimary, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 0) };
            _effSearchResults.PreviewMouseLeftButtonUp += (s, e) =>
            {
                var item = _effSearchResults.SelectedItem as ListBoxItem;
                if (item != null && item.Tag is string)
                {
                    string eid = (string)item.Tag;
                    if (!_effCandidates.Contains(eid)) _effCandidates.Add(eid);
                    _effSearchResults.Visibility = Visibility.Collapsed;
                    _effSearchBox.Text = "";
                    RenderAll();
                }
            };
            top.Children.Add(_effSearchResults);
            dock.Children.Add(top);
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _effCardsPanel = new WrapPanel();
            sv.Content = _effCardsPanel;
            dock.Children.Add(sv);
            return dock;
        }

        private void UpdateEffectSearch()
        {
            string q = (_effSearchBox.Text ?? "").Trim();
            if (q.Length == 0 || q.StartsWith("搜索基石/") || q.StartsWith("Search cornerstone")) { _effSearchResults.Visibility = Visibility.Collapsed; return; }
            string ql = q.ToLowerInvariant();
            _effSearchResults.Items.Clear();
            foreach (var ef in _db.Effects.Where(x => (!string.IsNullOrEmpty(x.ZhName) || !string.IsNullOrEmpty(x.EnName)) && (
                x.ZhName.ToLowerInvariant().Contains(ql) || (x.EnName ?? "").ToLowerInvariant().Contains(ql)
                || (x.DescZh ?? "").ToLowerInvariant().Contains(ql) || (x.DescEn ?? "").ToLowerInvariant().Contains(ql))).OrderByDescending(x => x.Rarity).Take(16))
            {
                string label = Loc.IsEn ? ef.DisplayName : (ef.ZhName + " (" + ef.EnName + ")");
                _effSearchResults.Items.Add(new ListBoxItem { Content = label, Tag = ef.Id, Foreground = TextPrimary, Padding = new Thickness(6, 3, 6, 3) });
            }
            _effSearchResults.Visibility = _effSearchResults.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void RenderEffectCards()
        {
            if (_traderPanel == null) return;
            _traderPanel.Children.Clear();
            if (_ctx.VisitingTrader != null && _ctx.VisitingTrader.IsArrived)
            {
                var wp = new WrapPanel();
                wp.Children.Add(new TextBlock { Text = "🛒 " + _ctx.VisitingTrader.TraderName + Loc.Pick("：", ": "), Foreground = AccentGold, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
                foreach (var oe in _ctx.VisitingTrader.OfferedEffects.Where(x => !x.Sold))
                {
                    EffectInfo ei;
                    string lbl = _db.EffectsById.TryGetValue(oe.EffectId, out ei) ? ei.DisplayName : oe.EffectId;
                    string cap = oe.EffectId;
                    var b = MakeButton(lbl, BgCard, TextPrimary);
                    b.Margin = new Thickness(0, 0, 5, 3);
                    b.Click += (s, e) => { if (!_effCandidates.Contains(cap)) { _effCandidates.Add(cap); RenderAll(); } };
                    wp.Children.Add(b);
                }
                _traderPanel.Children.Add(wp);
            }
            _effCardsPanel.Children.Clear();
            foreach (var ev in _effCandidates.Select(id => _engine.EvaluateEffect(id, _ctx)).OrderByDescending(e => e.TotalScore))
            {
                _effCardsPanel.Children.Add(BuildEvalCard(ev, 395,
                    () => { _effCandidates.Remove(ev.ItemId); RenderAll(); },
                    () => { _sessionTempCornerstones.Add(ev.ItemId); _ctx.ManualTempCornerstones.Add(ev.ItemId); _effCandidates.Remove(ev.ItemId); RenderAll(); }, null));
            }
        }

        private UIElement BuildOrderTab()
        {
            var dock = new DockPanel { Margin = new Thickness(4) };
            var top = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };
            DockPanel.SetDock(top, Dock.Top);
            _orderSearchBox = MakeSearchBox(Loc.Pick("搜索女王指令名称...", "Search Queen's Order name..."));
            _orderSearchBox.TextChanged += (s, e) =>
            {
                string q = (_orderSearchBox.Text ?? "").Trim();
                if (q.Length == 0 || q.StartsWith("搜索女王指令") || q.StartsWith("Search Queen's Order")) { _orderSearchResults.Visibility = Visibility.Collapsed; return; }
                string ql = q.ToLowerInvariant();
                _orderSearchResults.Items.Clear();
                foreach (var o in _db.Orders.Where(x => x.ZhName.ToLowerInvariant().Contains(ql) || (x.EnName ?? "").ToLowerInvariant().Contains(ql) || x.Id.ToLowerInvariant().Contains(ql)).Take(16))
                {
                    string label = Loc.IsEn ? o.DisplayName : (o.ZhName + " (" + o.Id + ")");
                    _orderSearchResults.Items.Add(new ListBoxItem { Content = label, Tag = o.Id, Foreground = TextPrimary });
                }
                _orderSearchResults.Visibility = _orderSearchResults.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            };
            top.Children.Add(_orderSearchBox);
            _orderSearchResults = new ListBox { MaxHeight = 140, Background = BgPanel, BorderBrush = BorderSubtle, Foreground = TextPrimary, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 0) };
            _orderSearchResults.PreviewMouseLeftButtonUp += (s, e) =>
            {
                var item = _orderSearchResults.SelectedItem as ListBoxItem;
                if (item != null && item.Tag is string)
                {
                    string oid = (string)item.Tag;
                    if (!_orderCandidates.Contains(oid)) _orderCandidates.Add(oid);
                    _orderSearchResults.Visibility = Visibility.Collapsed;
                    _orderSearchBox.Text = "";
                    RenderAll();
                }
            };
            top.Children.Add(_orderSearchResults);
            dock.Children.Add(top);
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _orderCardsPanel = new WrapPanel();
            sv.Content = _orderCardsPanel;
            dock.Children.Add(sv);
            return dock;
        }

        private void RenderOrderCards()
        {
            if (_orderCardsPanel == null) return;
            _orderCardsPanel.Children.Clear();
            foreach (var slot in _ctx.Orders.Where(o => !o.Picked && !o.Completed && !o.Failed))
                foreach (var pk in slot.Picks)
                    _orderCardsPanel.Children.Add(BuildEvalCard(_engine.EvaluateOrder(pk.ModelId, pk.Rewards, _ctx), 395, null, null, null));
            foreach (var oid in _orderCandidates)
                _orderCardsPanel.Children.Add(BuildEvalCard(_engine.EvaluateOrder(oid, null, _ctx), 395, () => { _orderCandidates.Remove(oid); RenderAll(); }, null, null));
            var pickedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var ao in _ctx.Orders.Where(o => o.Picked && !o.Completed && !o.Failed))
            {
                pickedIds.Add(ao.ModelId);
                _orderCardsPanel.Children.Add(BuildEvalCard(_engine.EvaluateOrder(ao.ModelId, ao.Rewards, _ctx), 395, null, null, null));
            }
            foreach (var moid in _ctx.ManualTempOrders)
            {
                if (pickedIds.Contains(moid)) continue;
                var ev = _engine.EvaluateOrder(moid, null, _ctx);
                ev.Subtitle = Loc.Pick("进行中 · 已自动记入", "Active · Auto-picked");
                _orderCardsPanel.Children.Add(BuildEvalCard(ev, 395, null, null, null));
            }
        }

        private UIElement BuildHealthTab()
        {
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(4) };
            _healthPanel = new StackPanel();
            sv.Content = _healthPanel;
            return sv;
        }

        private void RenderHealthReport()
        {
            if (_healthPanel == null) return;
            _healthPanel.Children.Clear();

            BiomeInfo curBiome;
            bool hasBiome = _db.BiomesById.TryGetValue(_ctx.BiomeId ?? "", out curBiome);
            if ((hasBiome && curBiome.BiomeEffects.Count > 0) || _ctx.MapModifierIds.Count > 0)
            {
                _healthPanel.Children.Add(MakeSectionHeader(Loc.Pick("🗺️ 当前地图生态特性与世界地图修正", "🗺️ Biome Effects & World Map Modifiers"), AccentGold));
                if (hasBiome)
                {
                    foreach (var be in curBiome.BiomeEffects)
                        _healthPanel.Children.Add(MakeInfoCard("[" + curBiome.DisplayName + "] " + be.DisplayName, be.DisplayDesc, AccentBlue));
                }
                foreach (var mid in _ctx.MapModifierIds)
                {
                    EffectInfo me;
                    if (_db.EffectsById.TryGetValue(mid, out me))
                        _healthPanel.Children.Add(MakeInfoCard(Loc.Pick("【地图修正】", "[Map Mod] ") + me.DisplayName, me.DisplayDesc, AccentYellow));
                    else
                        _healthPanel.Children.Add(MakeInfoCard(Loc.Pick("【地图修正】", "[Map Mod] ") + mid, "", AccentYellow));
                }
            }

            if (_ctx.ActiveRelics.Count > 0 || _ctx.IsBlightActive || _ctx.EstimatedFuelMinutes < 7.0 || _ctx.FoodPerCapita < 2.2)
            {
                _healthPanel.Children.Add(MakeSectionHeader(Loc.Pick("🚨 突发空地事件 / 废墟 / 生存危机", "🚨 Active Glade Events / Ruins / Crises"), AccentRed));
                if (_ctx.EstimatedFuelMinutes < 7.0)
                    _healthPanel.Children.Add(MakeInfoCard(Loc.Pick("🔥 燃料预警", "🔥 Low Fuel"), Loc.Pick("预计仅够燃烧 " + _ctx.EstimatedFuelMinutes + " 分钟", "Est. ~" + _ctx.EstimatedFuelMinutes + " min remaining"), AccentRed));
                if (_ctx.FoodPerCapita < 2.2)
                    _healthPanel.Children.Add(MakeInfoCard(Loc.Pick("🍖 口粮预警", "🍖 Low Food"), Loc.Pick("人均食物仅 " + _ctx.FoodPerCapita.ToString("0.0") + " 份", "Only " + _ctx.FoodPerCapita.ToString("0.0") + " food per villager"), AccentRed));
                foreach (var ar in _ctx.ActiveRelics)
                {
                    RelicInfo ri;
                    if (_db.RelicsById.TryGetValue(ar.ModelId, out ri))
                    {
                        if (!string.IsNullOrEmpty(ri.RuinBuildingId))
                            _healthPanel.Children.Add(MakeInfoCard(Loc.Pick("🏚️ [可修复废墟] ", "🏚️ [Ruin] ") + ri.DisplayName, Loc.Pick("请勿重复选蓝图，直接修复即可！", "Do not pick blueprint; rebuild directly!"), AccentGold));
                        else
                        {
                            var paths = ri.Decisions.Select(d => d.DisplayLabel + ": " + string.Join(" + ", d.RequiredSlots.Select(sl => (sl.Any(ga => _ctx.GetStorage(ga.GoodId) >= ga.Amount) ? "🟢" : "🔴") + string.Join("/", sl.Select(x => _db.GoodName(x.GoodId) + "×" + x.Amount)))));
                            _healthPanel.Children.Add(MakeInfoCard((ri.DangerLevel >= 2 ? Loc.Pick("[高危] ", "[Danger] ") : Loc.Pick("[事件] ", "[Event] ")) + ri.DisplayName, string.Join("\n", paths), ri.DangerLevel >= 2 ? AccentRed : AccentBlue));
                        }
                    }
                }
            }

            if (_ctx.SeasonalMysteries.Count > 0)
            {
                _healthPanel.Children.Add(MakeSectionHeader(Loc.Pick("⛈️ 天气季节与森林谜团对策（敌意 Lv." + _ctx.HostilityLevel + "）", "⛈️ Forest Mysteries (Hostility Lv." + _ctx.HostilityLevel + ")"), AccentGold));
                foreach (var sm in _ctx.SeasonalMysteries.OrderBy(x => x.IsPositive ? 0 : 1).ThenBy(x => x.EffectiveMinHostility))
                {
                    SeasonalEffectInfo sei;
                    string name = _db.SeasonalEffectsById.TryGetValue(sm.ModelId, out sei) ? sei.DisplayName : sm.ModelId;
                    string desc = sei != null ? sei.DisplayDesc : "";
                    string reqStr = (sei != null && sei.RequiredNeedCategories.Count > 0)
                        ? (Loc.Pick(" | 豁免需：", " | Counter: ") + string.Join(Loc.Pick("、", ", "), sei.RequiredNeedCategories.Select(c => _db.NeedCategoryName(c))))
                        : "";
                    string st = sm.IsPositive ? Loc.Pick("🟢 细雨增益", "🟢 Drizzle Buff")
                        : (sm.Status == "CurrentlyActive" ? Loc.Pick("🔴 风暴生效中", "🔴 Active")
                        : (sm.Status == "WillTriggerInStorm" ? Loc.Pick("🟠 入风暴即触发", "🟠 Storm Trigger") : Loc.Pick("🟢 暂安全", "🟢 Safe")));
                    _healthPanel.Children.Add(MakeInfoCard(st + " · " + name + reqStr, desc, sm.IsPositive ? AccentGreen : (sm.Status == "Safe" ? BorderSubtle : AccentYellow)));
                }
            }

            if (_ctx.RaceStates.Count > 0)
            {
                _healthPanel.Children.Add(MakeSectionHeader(Loc.Pick("👥 种族满意度、阈值与护火者", "👥 Species Resolve, Thresholds & Firekeeper"), AccentBlue));
                foreach (var kv in _ctx.RaceStates.OrderByDescending(x => x.Value.Population))
                {
                    var rs = kv.Value;
                    RaceInfo ri;
                    _db.RacesById.TryGetValue(kv.Key, out ri);
                    string rName = ri != null ? ri.DisplayName : kv.Key;
                    string fk = (ri != null && !string.IsNullOrEmpty(ri.DisplayFirekeeper)) ? ("\n" + ri.DisplayFirekeeper) : "";
                    _healthPanel.Children.Add(MakeInfoCard(
                        rName + " (×" + rs.Population + ")",
                        Loc.Pick(
                            "当前 " + rs.CurrentResolve.ToString("0.0") + " → 目标 " + rs.TargetResolve.ToString("0.0") + " | 阈值 " + rs.NextRepThreshold.ToString("0") + " (差 " + rs.GapToRepThreshold.ToString("0.0") + ") | 风暴预估 " + rs.ProjectedStormResolve.ToString("0.0"),
                            "Current " + rs.CurrentResolve.ToString("0.0") + " → Target " + rs.TargetResolve.ToString("0.0") + " | Threshold " + rs.NextRepThreshold.ToString("0") + " (Gap " + rs.GapToRepThreshold.ToString("0.0") + ") | Storm Est. " + rs.ProjectedStormResolve.ToString("0.0")) + fk,
                        rs.ProjectedStormResolve <= 2 ? AccentRed : AccentGold));
                }
            }

            var items = _engine.BuildHealthReport(_ctx);
            foreach (var grp in items.GroupBy(x => x.Category))
            {
                _healthPanel.Children.Add(MakeSectionHeader("■ " + grp.Key + " (" + grp.Count() + ")", AccentGold));
                foreach (var it in grp)
                    _healthPanel.Children.Add(MakeInfoCard(it.Title, it.Detail, it.Severity == "High" ? AccentRed : AccentYellow));
            }
        }

        private Border BuildEvalCard(EvaluationResult ev, double width, Action onRemove, Action onPick, Action onChain)
        {
            var tierBrush = MakeBrush(ev.TierColorHex ?? "#93A1B8");
            var card = new Border
            {
                Width = width,
                Background = BgPanel,
                BorderBrush = ev.IsBrokenChain ? AccentRed : (ev.IsRescueLink ? AccentGold : BorderSubtle),
                BorderThickness = new Thickness(ev.IsBrokenChain || ev.IsRescueLink ? 2 : 1),
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(0, 0, 10, 10),
                Padding = new Thickness(12)
            };
            var sp = new StackPanel();
            var hdr = new DockPanel();
            var badge = new Border { Background = tierBrush, CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(badge, Dock.Left);
            badge.Child = new TextBlock { Text = ev.Tier + " · " + ev.TotalScore, FontWeight = FontWeights.Bold, FontSize = 14, Foreground = MakeBrush("#11151D") };
            hdr.Children.Add(badge);
            if (onRemove != null)
            {
                var xb = new Button { Content = "✕", Background = Brushes.Transparent, Foreground = TextMuted, BorderThickness = new Thickness(0), Cursor = Cursors.Hand };
                DockPanel.SetDock(xb, Dock.Right);
                xb.Click += (s, e) => onRemove();
                hdr.Children.Add(xb);
            }
            var ts = new StackPanel();
            ts.Children.Add(new TextBlock { Text = ev.Title, FontSize = 15, FontWeight = FontWeights.Bold, Foreground = TextPrimary });
            ts.Children.Add(new TextBlock { Text = ev.Subtitle, FontSize = 11.5, Foreground = TextMuted });
            hdr.Children.Add(ts);
            sp.Children.Add(hdr);

            if (!string.IsNullOrEmpty(ev.TagSummary))
                sp.Children.Add(new TextBlock { Text = ev.TagSummary, FontSize = 11.5, Foreground = AccentGold, Margin = new Thickness(0, 5, 0, 4), TextWrapping = TextWrapping.Wrap });

            foreach (var dim in ev.Dimensions)
            {
                var dg = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                dg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(108) });
                dg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                dg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
                dg.Children.Add(new TextBlock { Text = dim.Name, FontSize = 11, Foreground = TextMuted });
                var bg = new Border { Height = 6, Background = BgInput, CornerRadius = new CornerRadius(3), Margin = new Thickness(4, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
                double pct = dim.MaxScore > 0 ? Math.Max(0, Math.Min(1, dim.Score / dim.MaxScore)) : 0;
                bg.Child = new Border { Height = 6, Background = MakeBrush(dim.ColorHex), CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Width = 185 * pct };
                Grid.SetColumn(bg, 1);
                dg.Children.Add(bg);
                var vt = new TextBlock { Text = dim.Score + "/" + dim.MaxScore, FontSize = 10.5, Foreground = TextMuted, HorizontalAlignment = HorizontalAlignment.Right };
                Grid.SetColumn(vt, 2);
                dg.Children.Add(vt);
                sp.Children.Add(dg);
            }

            foreach (var w in ev.Warnings.Take(5))
                sp.Children.Add(new TextBlock { Text = w, FontSize = 11.5, Foreground = w.StartsWith("🔴") ? AccentRed : AccentYellow, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 1) });
            foreach (var p in ev.Pros.Take(5))
                sp.Children.Add(new TextBlock { Text = p, FontSize = 11.5, Foreground = p.StartsWith("🔥") || p.StartsWith("⚡") || p.StartsWith("⛈️") ? AccentGold : AccentGreen, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 1) });

            if (onPick != null || onChain != null)
            {
                var br = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
                if (onChain != null)
                {
                    var cb = MakeButton(Loc.Pick("🗺️ 查看思维导图", "🗺️ Flowchart"), BgCard, AccentGold);
                    cb.FontSize = 11.5; cb.Margin = new Thickness(0, 0, 6, 0);
                    cb.Click += (s, e) => onChain();
                    br.Children.Add(cb);
                }
                if (onPick != null)
                {
                    var pb = MakeButton(Loc.Pick("✅ 选定记入本局", "✅ Mark Picked"), MakeBrush("#1E3A2A"), AccentGreen);
                    pb.FontSize = 11.5;
                    pb.Click += (s, e) => onPick();
                    br.Children.Add(pb);
                }
                sp.Children.Add(br);
            }
            card.Child = sp;
            return card;
        }

        private void RenderContextBar()
        {
            if (_contextSummaryPanel == null) return;
            _contextSummaryPanel.Children.Clear();
            _contextSummaryPanel.Children.Add(MakePill(_ctx.IsSimulated ? Loc.Pick("🧪 模拟模式", "🧪 Simulated") : "🗺️ " + _db.BiomeName(_ctx.BiomeId), AccentGold));
            _contextSummaryPanel.Children.Add(MakePill(Loc.Pick("第 " + _ctx.Year + " 年 · " + _ctx.SeasonZh, "Year " + _ctx.Year + " · " + _ctx.SeasonName), AccentBlue));
            _contextSummaryPanel.Children.Add(MakePill(Loc.Pick("声望 ", "Rep ") + _ctx.Reputation.ToString("0.0") + "/" + _ctx.ReputationToWin.ToString("0") + Loc.Pick(" · 敌意 Lv.", " · Hostility Lv.") + _ctx.HostilityLevel, _ctx.HostilityLevel >= 3 ? AccentRed : TextPrimary));
            foreach (var kv in _ctx.RacePopulation.OrderByDescending(x => x.Value))
                _contextSummaryPanel.Children.Add(MakePill(_db.RaceName(kv.Key) + " ×" + kv.Value, BgCard));
            _contextSummaryPanel.Children.Add(MakePill(Loc.Pick("肥土 " + _ctx.DiscoveredFertileSoilCount + " 格", "Soil " + _ctx.DiscoveredFertileSoilCount), _ctx.DiscoveredFertileSoilCount >= 6 ? AccentGreen : TextMuted));
            if (_ctx.GrassAmountRatio <= 0.01)
                _contextSummaryPanel.Children.Add(MakePill(Loc.Pick("🚫 无肥沃土壤", "🚫 No Soil"), AccentRed));
            if (_ctx.IsOrdersBlocked)
                _contextSummaryPanel.Children.Add(MakePill(Loc.Pick("🚫 指令已禁用", "🚫 No Orders"), AccentRed));
            if (_ctx.IsSpringsBlocked)
                _contextSummaryPanel.Children.Add(MakePill(Loc.Pick("🏜️ 无间歇泉", "🏜️ No Geysers"), AccentYellow));
            if (_ctx.IsNoGladeHostility)
                _contextSummaryPanel.Children.Add(MakePill(Loc.Pick("🔭 开空地0敌意", "🔭 0 Glade Hostility"), AccentGreen));
            foreach (var mid in _ctx.MapModifierIds.Take(3))
            {
                EffectInfo me;
                string mName = _db.EffectsById.TryGetValue(mid, out me) && !string.IsNullOrEmpty(me.DisplayName) ? me.DisplayName : mid;
                _contextSummaryPanel.Children.Add(MakePill("🧩 " + mName, AccentYellow));
            }

            _alertBannerPanel.Children.Clear();
            foreach (var sm in _ctx.SeasonalMysteries.Where(m => !m.IsPositive && (m.Status == "CurrentlyActive" || m.Status == "WillTriggerInStorm")))
            {
                SeasonalEffectInfo sei;
                string nm = _db.SeasonalEffectsById.TryGetValue(sm.ModelId, out sei) ? sei.DisplayName : sm.ModelId;
                _alertBannerPanel.Children.Add(MakePill(Loc.Pick("⛈️ 风暴谜团【" + nm + "】", "⛈️ Mystery [" + nm + "]"), AccentRed));
            }
            if (_ctx.DiscoveredRuinedBuildings.Count > 0)
                _alertBannerPanel.Children.Add(MakePill(Loc.Pick("🏚️ 可修复废墟 ×", "🏚️ Ruins ×") + _ctx.DiscoveredRuinedBuildings.Count, AccentGold));
            if (_ctx.RawGoodsProductionBonus.Count > 0)
                _alertBannerPanel.Children.Add(MakePill(Loc.Pick("⚡ 加成: ", "⚡ Bonus: ") + string.Join(" ", _ctx.RawGoodsProductionBonus.OrderByDescending(kv => kv.Value).Take(3).Select(kv => _db.GoodName(kv.Key) + "+" + kv.Value)), AccentGreen));
            _alertBannerBorder.Visibility = _alertBannerPanel.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void InitSaveAndWatcher()
        {
            _debounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            _debounceTimer.Tick += (s, e) => { _debounceTimer.Stop(); ReloadSaveAsync(false); };
            if (_miniStatusText != null) _miniStatusText.Text = Loc.Pick("⚡ 正在后台加载存档…", "⚡ Loading Save.save…");
            if (_statusText != null) _statusText.Text = Loc.Pick("⚡ 正在后台加载存档…", "⚡ Loading Save.save…");
            ReloadSaveAsync(false);
            try
            {
                string dir = Path.GetDirectoryName(_activeSavePath);
                string file = Path.GetFileName(_activeSavePath);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    _watcher = new FileSystemWatcher(dir, file);
                    _watcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName;
                    FileSystemEventHandler handler = (s, e) => Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _debounceTimer.Stop();
                        _debounceTimer.Start();
                    }));
                    _watcher.Changed += handler;
                    _watcher.Created += handler;
                    _watcher.Renamed += (s, e) => handler(s, e);
                    _watcher.EnableRaisingEvents = true;
                }
            }
            catch { }
        }

        private void StartGameLifecycleTimer()
        {
            _gameLifecycleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2000) };
            _gameLifecycleTimer.Tick += (s, e) =>
            {
                bool running = LifecycleManager.IsGameRunning();
                if (running) { _hasSeenGameRunning = true; _gameAbsentCount = 0; }
                else if (_hasSeenGameRunning && _settings.AutoCloseWithGame)
                {
                    _gameAbsentCount++;
                    if (_gameAbsentCount >= 2)
                    {
                        _gameLifecycleTimer.Stop();
                        LifecycleManager.SaveSettings(_settings);
                        Application.Current.Shutdown();
                        return;
                    }
                }
                UpdateGameLinkBadge(running);
            };
            _gameLifecycleTimer.Start();
        }

        private void UpdateGameLinkBadge()
        {
            UpdateGameLinkBadge(LifecycleManager.IsGameRunning());
        }

        private void UpdateGameLinkBadge(bool running)
        {
            if (_gameLinkText == null) return;
            if (running)
            {
                _gameLinkText.Text = Loc.Pick("🎮 游戏中", "🎮 In Game");
                _gameLinkText.Foreground = AccentGreen;
            }
            else if (_hasSeenGameRunning)
            {
                _gameLinkText.Text = Loc.Pick("⌛ 退游中…", "⌛ Closing…");
                _gameLinkText.Foreground = AccentYellow;
            }
            else
            {
                _gameLinkText.Text = Loc.Pick("💤 离线", "💤 Offline");
                _gameLinkText.Foreground = TextMuted;
            }
        }

        private IntPtr GetGameHwndCached()
        {
            if (_cachedGameHwnd != IntPtr.Zero && IsWindow(_cachedGameHwnd))
            {
                if (_gameStartUtc == DateTime.MinValue) TryRecordGameStartUtc();
                return _cachedGameHwnd;
            }

            IntPtr fast = LifecycleManager.FindGameWindow();
            if (fast != IntPtr.Zero)
            {
                _cachedGameHwnd = fast;
                if (_gameStartUtc == DateTime.MinValue) TryRecordGameStartUtc();
                return _cachedGameHwnd;
            }

            if ((DateTime.UtcNow - _lastHwndLookupUtc).TotalMilliseconds < 1500)
                return IntPtr.Zero;

            _lastHwndLookupUtc = DateTime.UtcNow;
            _cachedGameHwnd = IntPtr.Zero;
            try
            {
                var procs = Process.GetProcessesByName("Against the Storm");
                if (procs != null && procs.Length > 0)
                {
                    foreach (var p in procs)
                    {
                        try
                        {
                            if (_cachedGameHwnd == IntPtr.Zero && p.MainWindowHandle != IntPtr.Zero)
                            {
                                _cachedGameHwnd = p.MainWindowHandle;
                                try { _gameStartUtc = p.StartTime.ToUniversalTime(); } catch { _gameStartUtc = DateTime.UtcNow; }
                            }
                        }
                        catch { }
                        finally { try { p.Dispose(); } catch { } }
                    }
                }
            }
            catch { }
            return _cachedGameHwnd;
        }

        private void TryRecordGameStartUtc()
        {
            try
            {
                var procs = Process.GetProcessesByName("Against the Storm");
                if (procs != null && procs.Length > 0)
                {
                    bool recorded = false;
                    foreach (var p in procs)
                    {
                        try
                        {
                            if (!recorded)
                            {
                                _gameStartUtc = p.StartTime.ToUniversalTime();
                                recorded = true;
                            }
                        }
                        catch { }
                        finally { try { p.Dispose(); } catch { } }
                    }
                }
            }
            catch { }
            if (_gameStartUtc == DateTime.MinValue) _gameStartUtc = DateTime.UtcNow;
        }

        private void StartScreenScanTimer()
        {
            _screenScanTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1100) };
            _screenScanTimer.Tick += (s, e) => TriggerScreenScan(false);
            _screenScanTimer.Start();

            _clickScanDelayTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
            _clickScanDelayTimer.Tick += (s, e) => { _clickScanDelayTimer.Stop(); TriggerScreenScan(true); };

            _clickSettleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _clickSettleTimer.Tick += (s, e) => { _clickSettleTimer.Stop(); TriggerScreenScan(false); };

            _inputWatchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            _inputWatchTimer.Tick += (s, e) =>
            {
                bool down = (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;
                if (!_wasLeftMouseDown && down)
                {
                    try
                    {
                        IntPtr gameHwnd = _cachedGameHwnd;
                        if (gameHwnd != IntPtr.Zero && IsWindow(gameHwnd) && GetForegroundWindow() == gameHwnd)
                        {
                            _hasMouseDownPos = TryGetNormalizedCursorInWindow(gameHwnd, out _mouseDownNormX, out _mouseDownNormY);
                        }
                        else
                        {
                            _hasMouseDownPos = false;
                        }
                    }
                    catch { _hasMouseDownPos = false; }
                }
                else if (_wasLeftMouseDown && !down)
                {
                    try
                    {
                        IntPtr gameHwnd = _cachedGameHwnd;
                        if (gameHwnd != IntPtr.Zero && IsWindow(gameHwnd))
                        {
                            IntPtr fg = GetForegroundWindow();
                            if (fg == gameHwnd)
                            {
                                double upX, upY;
                                if (_hasMouseDownPos && _activeOcrDialog != null && TryGetNormalizedCursorInWindow(gameHwnd, out upX, out upY))
                                {
                                    var hit = LiveScreenRecognizer.HitTestSelectButton(_activeOcrDialog, _mouseDownNormX, _mouseDownNormY, upX, upY);
                                    if (hit != null)
                                    {
                                        _pendingAutoPick = new PendingAutoPick
                                        {
                                            Kind = _activeOcrDialog.DialogKind,
                                            CardId = hit.Id,
                                            TitleZh = hit.TitleZh,
                                            TitleEn = hit.TitleEn,
                                            PreSignature = _activeOcrDialog.Signature,
                                            TimeUtc = DateTime.UtcNow
                                        };
                                    }
                                    else
                                    {
                                        _pendingAutoPick = null;
                                    }
                                }
                                _clickScanDelayTimer.Stop();
                                _clickScanDelayTimer.Start();
                                _clickSettleTimer.Stop();
                                _clickSettleTimer.Start();
                            }
                        }
                    }
                    catch { }
                    _hasMouseDownPos = false;
                }
                _wasLeftMouseDown = down;
            };
            _inputWatchTimer.Start();

            // Trigger one initial scan after boot grace period
            var bootTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
            bootTimer.Tick += (s, e) => { bootTimer.Stop(); TriggerScreenScan(false); };
            bootTimer.Start();
        }

        private void TriggerScreenScan(bool forceScan)
        {
            if (!forceScan)
            {
                IntPtr gameHwndPre = GetGameHwndCached();
                if (gameHwndPre == IntPtr.Zero) return;
                // Do not contend with Unity splash/boot asset loading
                if (_gameStartUtc != DateTime.MinValue && (DateTime.UtcNow - _gameStartUtc).TotalSeconds < 8.0)
                    return;
                // Skip DWM readback/OCR completely while Alt-Tabbed away
                IntPtr fg = GetForegroundWindow();
                IntPtr myHwnd = IntPtr.Zero;
                try { myHwnd = new WindowInteropHelper(this).Handle; } catch { }
                if (fg != gameHwndPre && fg != myHwnd) return;
            }

            if (Interlocked.CompareExchange(ref _isScanningScreen, 1, 0) != 0)
                return;

            IntPtr gameHwnd = GetGameHwndCached();
            if (gameHwnd == IntPtr.Zero)
            {
                Interlocked.Exchange(ref _isScanningScreen, 0);
                return;
            }

            IntPtr helperHwnd = IntPtr.Zero;
            bool helperVisible = false;
            try
            {
                helperHwnd = new WindowInteropHelper(this).Handle;
                helperVisible = this.IsVisible && this.WindowState != WindowState.Minimized;
            }
            catch { }

            ThreadPool.QueueUserWorkItem(_ =>
            {
                ThreadPriority prevPrio = Thread.CurrentThread.Priority;
                RecognizeResult res = null;
                try
                {
                    try { Thread.CurrentThread.Priority = ThreadPriority.BelowNormal; } catch { }
                    res = _screenRecognizer.CaptureAndRecognize(gameHwnd, helperHwnd, helperVisible, _db, forceScan);
                }
                catch { }
                finally
                {
                    try { Thread.CurrentThread.Priority = prevPrio; } catch { }
                    Interlocked.Exchange(ref _isScanningScreen, 0);
                }

                if (res != null && !res.SkippedUnchanged && res.DialogKind != RecognizedDialogKind.None && res.Cards.Count > 0)
                {
                    Dispatcher.BeginInvoke(new Action(() => ApplyRecognizedResult(res, forceScan)));
                }
                else if (res != null && !res.SkippedUnchanged && string.IsNullOrEmpty(res.ErrorMessage))
                {
                    Dispatcher.BeginInvoke(new Action(OnNoDialogDetected));
                }
            });
        }

        private int _noDialogCount = 0;
        private bool _hasOcrOrderOverride = false;

        private void CommitAutoPick(PendingAutoPick pick, bool hasNextDialogImmediately)
        {
            _pendingAutoPick = null;
            _lastCommittedAutoPick = pick;
            if (pick.Kind == RecognizedDialogKind.Blueprints)
            {
                _sessionTempBuildings.Add(pick.CardId);
                _ctx.ManualTempBuildings.Add(pick.CardId);
                _prevOcrBlueprints.Clear();
                if (!hasNextDialogImmediately) _bpCandidates.Remove(pick.CardId);
            }
            else if (pick.Kind == RecognizedDialogKind.Cornerstones)
            {
                _sessionTempCornerstones.Add(pick.CardId);
                _ctx.ManualTempCornerstones.Add(pick.CardId);
                if (!hasNextDialogImmediately) _effCandidates.Remove(pick.CardId);
            }
            else if (pick.Kind == RecognizedDialogKind.Orders)
            {
                _sessionTempOrders.Add(pick.CardId);
                _ctx.ManualTempOrders.Add(pick.CardId);
                if (!hasNextDialogImmediately)
                {
                    _orderCandidates.Clear();
                    _hasOcrOrderOverride = false;
                }
            }

            string kindName = pick.Kind == RecognizedDialogKind.Blueprints ? Loc.Pick("蓝图", "Blueprint")
                : (pick.Kind == RecognizedDialogKind.Cornerstones ? Loc.Pick("基石", "Cornerstone") : Loc.Pick("指令", "Order"));
            string pickName = Loc.Pick(pick.TitleZh, !string.IsNullOrEmpty(pick.TitleEn) ? pick.TitleEn : pick.TitleZh);
            _autoPickBannerText = Loc.Pick("✅ 已自动记入" + kindName + "：【" + pickName + "】", "✅ Auto-picked " + kindName + ": [" + pickName + "]");
            _autoPickBannerUntilUtc = DateTime.UtcNow.AddSeconds(15);
            if (_statusText != null)
            {
                _statusText.Text = _autoPickBannerText;
                _statusText.Foreground = AccentGreen;
            }
        }

        private void OnNoDialogDetected()
        {
            if (_pendingAutoPick != null && (DateTime.UtcNow - _pendingAutoPick.TimeUtc).TotalSeconds <= 2.5)
            {
                _activeOcrDialog = null;
                _liveSyncLabel = "";
                _lastOcrSignature = "";
                if (_screenScanTimer != null) _screenScanTimer.Interval = TimeSpan.FromMilliseconds(1100);
                CommitAutoPick(_pendingAutoPick, false);
                RenderAll();
                return;
            }

            _noDialogCount++;
            if (_noDialogCount >= 2 && !string.IsNullOrEmpty(_liveSyncLabel))
            {
                // Dialog closed: drop the stale "live sync" label (keep candidates for review)
                _activeOcrDialog = null;
                _liveSyncLabel = "";
                _lastOcrSignature = "";
                if (_screenScanTimer != null) _screenScanTimer.Interval = TimeSpan.FromMilliseconds(1100);
                if (_statusText != null)
                {
                    _statusText.Text = Loc.Pick("🟢 已同步 Save.save · ", "🟢 Synced Save.save · ") + _ctx.SyncTime.ToString("HH:mm:ss");
                    _statusText.Foreground = AccentGreen;
                }
                RenderMiniHud();
            }
        }

        private void ApplyRecognizedResult(RecognizeResult res, bool forceScan)
        {
            _noDialogCount = 0;
            string sig = res.Signature;
            if (string.IsNullOrEmpty(sig)) return;

            bool autoCommittedThisTransition = false;
            if (_pendingAutoPick != null)
            {
                if ((DateTime.UtcNow - _pendingAutoPick.TimeUtc).TotalSeconds > 2.5)
                {
                    _pendingAutoPick = null;
                }
                else if (sig != _pendingAutoPick.PreSignature)
                {
                    CommitAutoPick(_pendingAutoPick, true);
                    autoCommittedThisTransition = true;
                }
            }

            _activeOcrDialog = res;
            if (!forceScan && !autoCommittedThisTransition && sig == _lastOcrSignature) return;

            var newIds = res.Cards.Select(c => c.Id).ToList();
            if (newIds.Count == 0) return;

            if (res.DialogKind == RecognizedDialogKind.Blueprints)
            {
                bool changedSet = !_bpCandidates.SequenceEqual(newIds, StringComparer.OrdinalIgnoreCase);
                if (!autoCommittedThisTransition && changedSet && _hasOcrBlueprintOverride && _bpCandidates.Count >= 2 && _bpCandidates.Count <= 4)
                {
                    bool hasOverlap = _bpCandidates.Any(oldId => newIds.Contains(oldId, StringComparer.OrdinalIgnoreCase));
                    if (!hasOverlap)
                    {
                        _prevOcrBlueprints.Clear();
                        _prevOcrBlueprints.AddRange(_bpCandidates);
                    }
                }
                _bpCandidates.Clear();
                _bpCandidates.AddRange(newIds);
                _hasOcrBlueprintOverride = true;
                _miniTabIndex = 0;
                if (_tabs != null && !_isMiniHud) _tabs.SelectedIndex = 0;
            }
            else if (res.DialogKind == RecognizedDialogKind.Cornerstones)
            {
                _effCandidates.Clear();
                _effCandidates.AddRange(newIds);
                _hasOcrCornerstoneOverride = true;
                _miniTabIndex = 1;
                if (_tabs != null && !_isMiniHud) _tabs.SelectedIndex = 1;
            }
            else if (res.DialogKind == RecognizedDialogKind.Orders)
            {
                _orderCandidates.Clear();
                _orderCandidates.AddRange(newIds);
                _hasOcrOrderOverride = true;
                _miniTabIndex = 2;
                if (_tabs != null && !_isMiniHud) _tabs.SelectedIndex = 2;
            }

            _lastOcrSignature = sig;
            if (_screenScanTimer != null) _screenScanTimer.Interval = TimeSpan.FromMilliseconds(650);
            string names = string.Join(" / ", res.Cards.Select(c => c.DisplayTitle));
            _liveSyncLabel = Loc.Pick("👁️ 画面实时同步: ", "👁️ Live OCR: ") + names;
            if (_statusText != null)
            {
                _statusText.Text = _liveSyncLabel + " (" + res.ElapsedMs + "ms)";
                _statusText.Foreground = AccentGold;
            }
            RenderAll();
        }

        private void ReloadSaveAsync(bool manualRefresh)
        {
            int seq = Interlocked.Increment(ref _saveReloadSeq);
            string path = _activeSavePath;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                ThreadPriority prevPrio = Thread.CurrentThread.Priority;
                GameStateContext parsed = null;
                DateTime wt = DateTime.MinValue;
                bool exists = false;
                string errMsg = null;

                try
                {
                    if (!manualRefresh)
                    {
                        try { Thread.CurrentThread.Priority = ThreadPriority.BelowNormal; } catch { }
                    }
                    if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    {
                        exists = true;
                        wt = File.GetLastWriteTimeUtc(path);
                        parsed = SaveParser.ParseSave(path, _db);
                    }
                }
                catch (Exception ex)
                {
                    errMsg = ex.Message;
                }
                finally
                {
                    try { Thread.CurrentThread.Priority = prevPrio; } catch { }
                }

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (seq != _saveReloadSeq) return;
                    ApplyLoadedSave(exists, wt, parsed, errMsg, manualRefresh);
                }));
            });
        }

        private void ApplyLoadedSave(bool exists, DateTime wt, GameStateContext parsed, string errMsg, bool manualRefresh)
        {
            if (errMsg != null)
            {
                if (_statusText != null) { _statusText.Text = Loc.Pick("⚠️ 读取存档失败: ", "⚠️ Save read failed: ") + errMsg; _statusText.Foreground = AccentRed; }
                if (_miniStatusText != null) { _miniStatusText.Text = Loc.Pick("⚠️ 读取存档失败", "⚠️ Save read failed"); _miniStatusText.Foreground = AccentRed; }
            }
            else if (exists && parsed != null)
            {
                bool saveAdvanced = (_lastSaveWriteTime == DateTime.MinValue) || (wt > _lastSaveWriteTime);
                _lastSaveWriteTime = wt;
                _ctx = parsed;

                if (saveAdvanced)
                {
                    _sessionTempBuildings.Clear();
                    _sessionTempCornerstones.Clear();
                    _sessionTempOrders.Clear();
                    _prevOcrBlueprints.Clear();
                    _hasOcrBlueprintOverride = false;
                    _hasOcrCornerstoneOverride = false;
                    _hasOcrOrderOverride = false;
                    _liveSyncLabel = "";
                    _lastOcrSignature = "";
                    if (_screenScanTimer != null) _screenScanTimer.Interval = TimeSpan.FromMilliseconds(1100);
                }
                else
                {
                    foreach (var b in _sessionTempBuildings) _ctx.ManualTempBuildings.Add(b);
                    foreach (var c in _sessionTempCornerstones) _ctx.ManualTempCornerstones.Add(c);
                    foreach (var o in _sessionTempOrders) _ctx.ManualTempOrders.Add(o);
                }

                if (_statusText != null && string.IsNullOrEmpty(_liveSyncLabel))
                {
                    _statusText.Text = Loc.Pick("🟢 已同步 Save.save · ", "🟢 Synced Save.save · ") + _ctx.SyncTime.ToString("HH:mm:ss");
                    _statusText.Foreground = AccentGreen;
                }

                if ((saveAdvanced || !_hasOcrBlueprintOverride) && _ctx.PendingBlueprintOptions.Count > 0)
                {
                    _bpCandidates.Clear();
                    _bpCandidates.AddRange(_ctx.PendingBlueprintOptions);
                }
                if ((saveAdvanced || !_hasOcrCornerstoneOverride) && _ctx.PendingCornerstoneOptions.Count > 0)
                {
                    _effCandidates.Clear();
                    _effCandidates.AddRange(_ctx.PendingCornerstoneOptions);
                }
            }

            if (_bpCandidates.Count == 0 && !manualRefresh)
            {
                _bpCandidates.Add("Bakery");
                _bpCandidates.Add("Rain Mill");
                _bpCandidates.Add("Provisioner");
                _bpCandidates.Add("Carpenter");
            }
            RenderAll();
        }

        private void RenderFullWorkbench()
        {
            RenderContextBar();
            RenderBlueprintCards();
            RenderEffectCards();
            RenderOrderCards();
            if (_tabs != null && _tabs.SelectedIndex == 3 && _flowchartView != null)
                _flowchartView.RefreshContext(_ctx);
            if (_tabs != null && _tabs.SelectedIndex == 4)
                RenderHealthReport();
        }

        private void RenderAll()
        {
            if (_isCapsule)
            {
                _fullUiDirty = true;
                return;
            }
            if (_isMiniHud)
            {
                _fullUiDirty = true;
                RenderMiniHud();
                return;
            }
            _fullUiDirty = false;
            RenderFullWorkbench();
        }

        private void OnChooseSaveFile(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = Loc.Pick("选择风暴之城存档 Save.save", "Select Against the Storm Save.save"),
                Filter = Loc.Pick("风暴之城存档 (*.save)|*.save|所有文件 (*.*)|*.*", "Against the Storm Save (*.save)|*.save|All Files (*.*)|*.*"),
                InitialDirectory = Directory.Exists(SaveParser.DefaultSaveDir) ? SaveParser.DefaultSaveDir : ""
            };
            if (dlg.ShowDialog() == true) { _activeSavePath = dlg.FileName; ReloadSaveAsync(true); }
        }

        private TextBlock MakeSectionHeader(string text, Brush fg)
        {
            return new TextBlock { Text = text, FontSize = 13.5, FontWeight = FontWeights.Bold, Foreground = fg, Margin = new Thickness(0, 12, 0, 6) };
        }

        private Border MakeInfoCard(string title, string detail, Brush borderBrush)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = title, FontSize = 12.5, FontWeight = FontWeights.Bold, Foreground = TextPrimary, TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrEmpty(detail))
                sp.Children.Add(new TextBlock { Text = detail, FontSize = 11.5, Foreground = TextMuted, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap });
            return new Border { Background = BgPanel, BorderBrush = borderBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 0, 5), Child = sp };
        }

        private static Brush MakeBrush(string hex)
        {
            try { return (Brush)new BrushConverter().ConvertFromString(hex); }
            catch { return Brushes.Gray; }
        }

        private static Button MakeButton(string text, Brush bg, Brush fg)
        {
            return new Button { Content = text, Background = bg, Foreground = fg, BorderBrush = BorderSubtle, BorderThickness = new Thickness(1), Padding = new Thickness(8, 3, 8, 3), Cursor = Cursors.Hand, FontSize = 12 };
        }

        private static ToggleButton MakeToggle(string text, bool isChecked)
        {
            return new ToggleButton { Content = text, IsChecked = isChecked, Background = BgCard, Foreground = TextPrimary, BorderBrush = BorderSubtle, BorderThickness = new Thickness(1), Padding = new Thickness(8, 3, 8, 3), Cursor = Cursors.Hand, FontSize = 11.5 };
        }

        private static ToggleButton MakeIconToggle(string text, bool isChecked, string tooltip)
        {
            return new ToggleButton { Content = text, IsChecked = isChecked, ToolTip = tooltip, Background = BgCard, Foreground = TextPrimary, BorderBrush = BorderSubtle, BorderThickness = new Thickness(1), Padding = new Thickness(5, 2, 5, 2), Margin = new Thickness(3, 0, 0, 0), Cursor = Cursors.Hand, FontSize = 11 };
        }

        private static TextBox MakeSearchBox(string placeholder)
        {
            var tb = new TextBox { Background = BgInput, Foreground = TextMuted, CaretBrush = AccentGold, BorderBrush = BorderSubtle, BorderThickness = new Thickness(1), Padding = new Thickness(8, 5, 8, 5), FontSize = 12.5, Text = placeholder };
            tb.GotFocus += (s, e) => { if (tb.Text == placeholder) { tb.Text = ""; tb.Foreground = TextPrimary; } };
            tb.LostFocus += (s, e) => { if (string.IsNullOrWhiteSpace(tb.Text)) { tb.Text = placeholder; tb.Foreground = TextMuted; } };
            return tb;
        }

        private static Border MakePill(string text, Brush accent)
        {
            return new Border { Background = BgCard, BorderBrush = accent, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 2, 6, 2), Child = new TextBlock { Text = text, FontSize = 11, Foreground = TextPrimary } };
        }
    }
}
