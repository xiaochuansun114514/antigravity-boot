using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace AntigravityBoot
{
    public class LauncherConfig
    {
        public string targetExe { get; set; }
        public string htmlPath { get; set; }
        public string theme { get; set; }
        public bool sound { get; set; }
        public bool followWindow { get; set; }
        public bool fullscreen { get; set; }
        public int holdAfterReadyMs { get; set; }
        public int renderSettleMs { get; set; }
        public int maxWaitMs { get; set; }

        public LauncherConfig()
        {
            targetExe = "auto";
            htmlPath = "..\\..\\index.html";
            theme = "auto";
            sound = false;
            followWindow = true;
            fullscreen = false;
            holdAfterReadyMs = 480;
            renderSettleMs = 1500;
            maxWaitMs = 25000;
        }
    }

    public class SavedWindowBounds
    {
        public int x { get; set; }
        public int y { get; set; }
        public int width { get; set; }
        public int height { get; set; }
        public bool maximized { get; set; }
    }

    internal class TargetWindowInfo
    {
        public IntPtr Handle;
        public SavedWindowBounds Bounds;
    }

    internal static class ThemeDetector
    {
        public static bool IsInterfaceLight()
        {
            // 1. Prefer Antigravity's own saved UI surface background color (handles dark app on light Windows!)
            try
            {
                string storagePath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Antigravity",
                    "app_storage.json"
                );
                if (File.Exists(storagePath))
                {
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    Dictionary<string, object> data = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(storagePath));
                    if (data != null && data.ContainsKey("hubSurfaceBackgroundColor"))
                    {
                        string hex = data["hubSurfaceBackgroundColor"] as string;
                        bool? parsed = IsHexLight(hex);
                        if (parsed.HasValue) return parsed.Value;
                    }
                }
            }
            catch
            {
            }

            // 2. Fallback to Windows Apps theme preference
            try
            {
                object val = Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme",
                    0
                );
                if (val is int) return ((int)val) != 0;
            }
            catch
            {
            }

            return false;
        }

        private static bool? IsHexLight(string hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return null;
            string s = hex.Trim();
            if (s.StartsWith("#")) s = s.Substring(1);
            if (s.Length == 3)
            {
                s = string.Format("{0}{0}{1}{1}{2}{2}", s[0], s[1], s[2]);
            }
            if (s.Length < 6) return null;
            int r, g, b;
            if (!int.TryParse(s.Substring(0, 2), System.Globalization.NumberStyles.HexNumber, null, out r)) return null;
            if (!int.TryParse(s.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out g)) return null;
            if (!int.TryParse(s.Substring(4, 2), System.Globalization.NumberStyles.HexNumber, null, out b)) return null;
            double lum = 0.299 * r + 0.587 * g + 0.114 * b;
            return lum > 140.0;
        }

        public static string ResolveEffectiveTheme(string configured)
        {
            if (string.IsNullOrWhiteSpace(configured) || string.Equals(configured, "auto", StringComparison.OrdinalIgnoreCase))
            {
                if (IsInterfaceLight())
                {
                    // Light interface -> #2 Porcelain
                    return "porcelain";
                }
                // Dark interface -> random #1 Obsidian or #3 Monoline Dark
                Random rng = new Random(Guid.NewGuid().GetHashCode());
                return rng.Next(2) == 0 ? "obsidian" : "monolineDark";
            }

            if (string.Equals(configured, "1", StringComparison.OrdinalIgnoreCase) || string.Equals(configured, "dark", StringComparison.OrdinalIgnoreCase))
                return "obsidian";
            if (string.Equals(configured, "2", StringComparison.OrdinalIgnoreCase) || string.Equals(configured, "light", StringComparison.OrdinalIgnoreCase))
                return "porcelain";
            if (string.Equals(configured, "3", StringComparison.OrdinalIgnoreCase) || string.Equals(configured, "mono", StringComparison.OrdinalIgnoreCase))
                return "monolineDark";

            return configured;
        }
    }

    internal static class WindowTracker
    {
        private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        private const uint WM_NULL = 0x0000;
        private const uint SMTO_ABORTIFHUNG = 0x0002;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessageTimeout(
            IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam,
            uint flags, uint timeout, out IntPtr result);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

        public static string BoundsFilePath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "AntigravityBootSplash",
                    "last_bounds.json"
                );
            }
        }

        public static List<TargetWindowInfo> EnumTargetWindows(string targetProcessName, int selfPid, IntPtr selfHandle)
        {
            List<TargetWindowInfo> results = new List<TargetWindowInfo>();
            if (string.IsNullOrWhiteSpace(targetProcessName)) return results;

            HashSet<uint> targetPids = new HashSet<uint>();
            try
            {
                Process[] procs = Process.GetProcessesByName(targetProcessName);
                foreach (Process p in procs)
                {
                    try
                    {
                        if (p.Id != selfPid) targetPids.Add((uint)p.Id);
                    }
                    finally
                    {
                        p.Dispose();
                    }
                }
            }
            catch
            {
                return results;
            }

            if (targetPids.Count == 0) return results;

            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (hWnd == selfHandle) return true;
                if (!IsWindowVisible(hWnd) || IsIconic(hWnd)) return true;

                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                if (!targetPids.Contains(pid)) return true;

                RECT r;
                int hr = DwmGetWindowAttribute(hWnd, DWMWA_EXTENDED_FRAME_BOUNDS, out r, Marshal.SizeOf(typeof(RECT)));
                if (hr != 0)
                {
                    if (!GetWindowRect(hWnd, out r)) return true;
                }

                int w = r.Right - r.Left;
                int h = r.Bottom - r.Top;
                if (w < 300 || h < 200) return true;

                bool zoomed = IsZoomed(hWnd);
                Rectangle rect = new Rectangle(r.Left, r.Top, w, h);
                if (zoomed)
                {
                    rect = Screen.FromRectangle(rect).WorkingArea;
                }

                results.Add(new TargetWindowInfo
                {
                    Handle = hWnd,
                    Bounds = new SavedWindowBounds
                    {
                        x = rect.X,
                        y = rect.Y,
                        width = rect.Width,
                        height = rect.Height,
                        maximized = zoomed
                    }
                });
                return true;
            }, IntPtr.Zero);

            results.Sort(delegate(TargetWindowInfo a, TargetWindowInfo b)
            {
                long areaA = (long)a.Bounds.width * a.Bounds.height;
                long areaB = (long)b.Bounds.width * b.Bounds.height;
                return areaB.CompareTo(areaA);
            });
            return results;
        }

        public static TargetWindowInfo FindBestTargetWindow(string targetProcessName, int selfPid, IntPtr selfHandle, HashSet<IntPtr> preferNewExcluding)
        {
            List<TargetWindowInfo> all = EnumTargetWindows(targetProcessName, selfPid, selfHandle);
            if (all.Count == 0) return null;

            if (preferNewExcluding != null && preferNewExcluding.Count > 0)
            {
                foreach (TargetWindowInfo info in all)
                {
                    if (!preferNewExcluding.Contains(info.Handle))
                    {
                        return info;
                    }
                }
            }
            return all[0];
        }

        public static bool IsWindowResponsive(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero) return false;
            IntPtr dummy;
            IntPtr ret = SendMessageTimeout(hWnd, WM_NULL, IntPtr.Zero, IntPtr.Zero, SMTO_ABORTIFHUNG, 150, out dummy);
            return ret != IntPtr.Zero;
        }

        public static void TryFocusWindow(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero) return;
            try
            {
                SetForegroundWindow(hWnd);
            }
            catch
            {
            }
        }

        public static SavedWindowBounds LoadAntigravityWindowState()
        {
            try
            {
                string statePath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Antigravity",
                    "window_state.json"
                );
                if (!File.Exists(statePath)) return null;
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> d = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(statePath));
                if (d == null) return null;

                int x = d.ContainsKey("x") ? Convert.ToInt32(d["x"]) : 0;
                int y = d.ContainsKey("y") ? Convert.ToInt32(d["y"]) : 0;
                int w = d.ContainsKey("width") ? Convert.ToInt32(d["width"]) : 0;
                int h = d.ContainsKey("height") ? Convert.ToInt32(d["height"]) : 0;
                bool isMax = d.ContainsKey("isMaximized") && Convert.ToBoolean(d["isMaximized"]);
                bool isFs = d.ContainsKey("isFullScreen") && Convert.ToBoolean(d["isFullScreen"]);

                if (w < 300 || h < 200) return null;

                Rectangle rect = new Rectangle(x, y, w, h);
                Screen screen = Screen.FromRectangle(rect);
                if (isFs)
                {
                    Rectangle b = screen.Bounds;
                    return new SavedWindowBounds { x = b.X, y = b.Y, width = b.Width, height = b.Height, maximized = true };
                }
                if (isMax)
                {
                    Rectangle work = screen.WorkingArea;
                    return new SavedWindowBounds { x = work.X, y = work.Y, width = work.Width, height = work.Height, maximized = true };
                }

                Rectangle inter = Rectangle.Intersect(screen.WorkingArea, rect);
                if (inter.Width < 200 || inter.Height < 150) return null;
                return new SavedWindowBounds { x = x, y = y, width = w, height = h, maximized = false };
            }
            catch
            {
                return null;
            }
        }

        public static SavedWindowBounds LoadSavedBounds()
        {
            try
            {
                string path = BoundsFilePath;
                if (!File.Exists(path)) return null;
                JavaScriptSerializer ser = new JavaScriptSerializer();
                SavedWindowBounds b = ser.Deserialize<SavedWindowBounds>(File.ReadAllText(path));
                if (b == null || b.width < 300 || b.height < 200) return null;

                Rectangle rect = new Rectangle(b.x, b.y, b.width, b.height);
                foreach (Screen sc in Screen.AllScreens)
                {
                    Rectangle inter = Rectangle.Intersect(sc.WorkingArea, rect);
                    if (inter.Width >= 200 && inter.Height >= 150) return b;
                }
                return null;
            }
            catch
            {
                return null;
            }
        }

        public static void SaveBounds(SavedWindowBounds b)
        {
            if (b == null || b.width < 300 || b.height < 200) return;
            try
            {
                string path = BoundsFilePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                JavaScriptSerializer ser = new JavaScriptSerializer();
                File.WriteAllText(path, ser.Serialize(b));
            }
            catch
            {
            }
        }
    }

    public class SplashForm : Form
    {
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWA_BORDER_COLOR = 34;
        private const int DWMWCP_DONOTROUND = 1;
        private const int DWMWCP_ROUND = 2;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private readonly LauncherConfig _cfg;
        private readonly string _effectiveTheme;
        private readonly bool _previewOnly;
        private readonly int _simulateLoadMs;
        private readonly string _targetProcessName;
        private readonly int _selfPid;
        private readonly HashSet<IntPtr> _preExistingHwnds;
        private readonly Stopwatch _bootWatch;

        private readonly string _targetExe;
        private readonly string[] _forwardArgs;
        private readonly WebView2 _webView;
        private readonly Panel _coverPanel;
        private readonly Timer _fadeTimer;
        private readonly Timer _holdTimer;
        private readonly Timer _safetyTimer;
        private readonly Timer _trackTimer;
        private readonly Timer _dissolveFallbackTimer;

        private bool _fadingOut;
        private bool _targetLaunched;
        private bool _animFirstCycleDone;
        private bool _targetReady;
        private bool _dismissStarted;
        private bool _windowFadeStarted;
        private double _fadeStep;
        private bool _isSquaredFrame;
        private bool _startedMaximized;
        private SavedWindowBounds _lastApplied;
        private SavedWindowBounds _pendingBounds;
        private long _pendingBoundsSinceMs = -1;
        private IntPtr _detectedTargetHwnd;
        private long _windowFirstSeenMs = -1;

        public SplashForm(
            LauncherConfig cfg,
            string effectiveTheme,
            bool previewOnly,
            int simulateLoadMs,
            string targetExe,
            string[] forwardArgs,
            string targetProcessName,
            HashSet<IntPtr> preExistingHwnds,
            Stopwatch bootWatch)
        {
            _cfg = cfg;
            _effectiveTheme = effectiveTheme;
            _previewOnly = previewOnly;
            _simulateLoadMs = simulateLoadMs;
            _targetExe = targetExe;
            _forwardArgs = forwardArgs;
            _targetProcessName = targetProcessName;
            _selfPid = Process.GetCurrentProcess().Id;
            _preExistingHwnds = preExistingHwnds ?? new HashSet<IntPtr>();
            _bootWatch = bootWatch ?? Stopwatch.StartNew();

            bool isLight = string.Equals(effectiveTheme, "porcelain", StringComparison.OrdinalIgnoreCase)
                || string.Equals(effectiveTheme, "monolineLight", StringComparison.OrdinalIgnoreCase);
            Color bgColor = isLight ? Color.White : Color.Black;

            // Appear IMMEDIATELY at Opacity = 1.0 (NO WS_EX_LAYERED conflict with WebView2 DirectComposition!)
            Text = "Antigravity";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = bgColor;
            Opacity = 1.0;
            KeyPreview = true;

            SavedWindowBounds initial = ComputeInitialBounds();
            _startedMaximized = initial != null && initial.maximized;
            ApplyWindowBounds(initial, false);

            // Keep WebView2 Visible=true so Chromium renders unthrottled at 60fps immediately,
            // covered by a pixel-identical solid native Panel until Frame 1 paints -> zero white flash, zero DWM blink!
            _webView = new WebView2();
            _webView.Dock = DockStyle.Fill;
            _webView.DefaultBackgroundColor = bgColor;
            Controls.Add(_webView);

            _coverPanel = new Panel();
            _coverPanel.Dock = DockStyle.Fill;
            _coverPanel.BackColor = bgColor;
            Controls.Add(_coverPanel);
            _coverPanel.BringToFront();

            _fadeTimer = new Timer();
            _fadeTimer.Interval = 16;
            _fadeTimer.Tick += OnFadeTick;

            _holdTimer = new Timer();
            _holdTimer.Interval = Math.Max(50, cfg.holdAfterReadyMs);
            _holdTimer.Tick += delegate
            {
                _holdTimer.Stop();
                TryCompleteAndDismiss();
            };

            _dissolveFallbackTimer = new Timer();
            _dissolveFallbackTimer.Interval = 380;
            _dissolveFallbackTimer.Tick += delegate
            {
                _dissolveFallbackTimer.Stop();
                StartCurtainFadeOut(false);
            };

            _safetyTimer = new Timer();
            _safetyTimer.Interval = Math.Max(5000, cfg.maxWaitMs);
            _safetyTimer.Tick += delegate
            {
                _safetyTimer.Stop();
                BeginDismiss(true);
            };

            _trackTimer = new Timer();
            _trackTimer.Interval = 40;
            _trackTimer.Tick += OnTrackAndReadinessTick;

            Load += OnFormLoad;
            Shown += OnFormShown;
            KeyDown += OnFormKeyDown;
            FormClosed += delegate
            {
                _trackTimer.Stop();
                _dissolveFallbackTimer.Stop();
                if (_lastApplied != null && !_cfg.fullscreen)
                {
                    WindowTracker.SaveBounds(_lastApplied);
                }
            };
        }

        private void OnFormShown(object sender, EventArgs e)
        {
            // Curtain is now visibly covering the window area -> immediately launch Antigravity in parallel behind it!
            if (!_previewOnly && !_targetLaunched && !string.IsNullOrWhiteSpace(_targetExe) && File.Exists(_targetExe))
            {
                _targetLaunched = true;
                Program.LaunchProcessNow(_targetExe, _forwardArgs);
            }
        }

        private SavedWindowBounds ComputeInitialBounds()
        {
            if (_cfg.fullscreen)
            {
                Rectangle screen = Screen.FromPoint(Cursor.Position).Bounds;
                return new SavedWindowBounds
                {
                    x = screen.X,
                    y = screen.Y,
                    width = screen.Width,
                    height = screen.Height,
                    maximized = true
                };
            }

            if (_cfg.followWindow)
            {
                TargetWindowInfo live = WindowTracker.FindBestTargetWindow(_targetProcessName, _selfPid, IntPtr.Zero, _preExistingHwnds);
                if (live != null) return live.Bounds;

                SavedWindowBounds agyState = WindowTracker.LoadAntigravityWindowState();
                if (agyState != null) return agyState;

                SavedWindowBounds saved = WindowTracker.LoadSavedBounds();
                if (saved != null) return saved;
            }

            Rectangle work = Screen.FromPoint(Cursor.Position).WorkingArea;
            return new SavedWindowBounds
            {
                x = work.X,
                y = work.Y,
                width = work.Width,
                height = work.Height,
                maximized = true
            };
        }

        private void ApplyWindowBounds(SavedWindowBounds b, bool updateDwm)
        {
            if (b == null) return;
            bool changed = _lastApplied == null
                || _lastApplied.x != b.x
                || _lastApplied.y != b.y
                || _lastApplied.width != b.width
                || _lastApplied.height != b.height
                || _lastApplied.maximized != b.maximized;

            if (!changed) return;

            bool prevSquared = _isSquaredFrame;
            _lastApplied = b;
            Rectangle screenWork = Screen.FromRectangle(new Rectangle(b.x, b.y, b.width, b.height)).WorkingArea;
            bool fillsScreen = b.maximized
                || _cfg.fullscreen
                || (b.width >= screenWork.Width - 4 && b.height >= screenWork.Height - 4);
            _isSquaredFrame = fillsScreen;

            SetBounds(b.x, b.y, b.width, b.height);
            if (updateDwm && IsHandleCreated && prevSquared != _isSquaredFrame)
            {
                UpdateDwmFrameStyle();
            }
        }

        private void UpdateDwmFrameStyle()
        {
            try
            {
                int corner = _isSquaredFrame ? DWMWCP_DONOTROUND : DWMWCP_ROUND;
                DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

                if (!_isSquaredFrame)
                {
                    bool isLight = BackColor == Color.White;
                    int borderColor = isLight ? 0x00E2DCD8 : 0x00262220;
                    DwmSetWindowAttribute(Handle, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));
                }
            }
            catch
            {
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UpdateDwmFrameStyle();
        }

        private static bool SameBounds(SavedWindowBounds a, SavedWindowBounds b)
        {
            if (a == null || b == null) return false;
            return a.x == b.x && a.y == b.y && a.width == b.width && a.height == b.height && a.maximized == b.maximized;
        }

        private void OnTrackAndReadinessTick(object sender, EventArgs e)
        {
            long nowMs = _bootWatch.ElapsedMilliseconds;

            // 1. Live window bounds tracking with debounce (prevents Electron's brief pre-maximize restore rect flash!)
            TargetWindowInfo best = WindowTracker.FindBestTargetWindow(_targetProcessName, _selfPid, Handle, _preExistingHwnds);
            if (best != null)
            {
                bool isBrandNew = !_preExistingHwnds.Contains(best.Handle);
                if (isBrandNew || _detectedTargetHwnd == IntPtr.Zero)
                {
                    if (_detectedTargetHwnd != best.Handle)
                    {
                        _detectedTargetHwnd = best.Handle;
                        _windowFirstSeenMs = nowMs;
                    }
                }

                if (_cfg.followWindow && !_cfg.fullscreen)
                {
                    bool suppressPreMaximize = _startedMaximized
                        && !best.Bounds.maximized
                        && _windowFirstSeenMs >= 0
                        && (nowMs - _windowFirstSeenMs) < 1200;

                    if (!suppressPreMaximize)
                    {
                        if (SameBounds(best.Bounds, _lastApplied))
                        {
                            _pendingBounds = null;
                        }
                        else if (!SameBounds(best.Bounds, _pendingBounds))
                        {
                            _pendingBounds = best.Bounds;
                            _pendingBoundsSinceMs = nowMs;
                        }
                        else if ((nowMs - _pendingBoundsSinceMs) >= 240)
                        {
                            ApplyWindowBounds(_pendingBounds, true);
                            _pendingBounds = null;
                        }
                    }
                }
            }

            // 2. Check target readiness
            if (!_targetReady)
            {
                if (_previewOnly)
                {
                    if (_simulateLoadMs <= 0 || _bootWatch.ElapsedMilliseconds >= _simulateLoadMs)
                    {
                        _targetReady = true;
                    }
                }
                else if (_detectedTargetHwnd != IntPtr.Zero)
                {
                    bool isBrandNew = !_preExistingHwnds.Contains(_detectedTargetHwnd);
                    bool responsive = WindowTracker.IsWindowResponsive(_detectedTargetHwnd);
                    if (responsive)
                    {
                        long seenFor = _bootWatch.ElapsedMilliseconds - _windowFirstSeenMs;
                        int requiredSettle = isBrandNew ? Math.Max(400, _cfg.renderSettleMs) : 250;
                        if (seenFor >= requiredSettle)
                        {
                            _targetReady = true;
                        }
                    }
                }
            }

            // 3. Dismiss as soon as BOTH first animation cycle and Antigravity loading are ready
            if (_animFirstCycleDone && _targetReady && !_dismissStarted && !_holdTimer.Enabled)
            {
                BeginDismiss(false);
            }
        }

        private void OnFormKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                BeginDismiss(true);
            }
        }

        private async void OnFormLoad(object sender, EventArgs e)
        {
            _safetyTimer.Start();
            _trackTimer.Start();

            try
            {
                string userDataDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "AntigravityBootSplash",
                    "WebView2"
                );
                Directory.CreateDirectory(userDataDir);

                CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
                await _webView.EnsureCoreWebView2Async(env);

                CoreWebView2 core = _webView.CoreWebView2;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.IsZoomControlEnabled = false;
                core.Settings.AreBrowserAcceleratorKeysEnabled = false;

                core.WebMessageReceived += OnWebMessageReceived;
                core.NavigationCompleted += OnNavigationCompleted;

                string htmlFullPath = ResolveHtmlPath(_cfg.htmlPath);
                if (!File.Exists(htmlFullPath))
                {
                    Close();
                    return;
                }

                string fileUri = new Uri(htmlFullPath).AbsoluteUri;
                string soundFlag = _cfg.sound ? "1" : "0";
                string themeParam = Uri.EscapeDataString(_effectiveTheme);
                string url = string.Format("{0}?splash=1&minimal=1&theme={1}&sound={2}", fileUri, themeParam, soundFlag);
                core.Navigate(url);
            }
            catch
            {
                Close();
            }
        }

        private void OnNavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            // Fallback reveal if firstframe message wasn't already received
            Timer revealFallback = new Timer();
            revealFallback.Interval = 90;
            revealFallback.Tick += delegate
            {
                revealFallback.Stop();
                revealFallback.Dispose();
                if (!_dismissStarted && _coverPanel.Visible)
                {
                    _coverPanel.Visible = false;
                }
            };
            revealFallback.Start();
        }

        private void OnWebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            string msg = null;
            try
            {
                msg = e.TryGetWebMessageAsString();
            }
            catch
            {
                return;
            }

            if (string.Equals(msg, "antigravity:firstframe", StringComparison.Ordinal))
            {
                // Seamless pixel-identical handoff from solid native cover panel to live 60fps canvas!
                if (!_dismissStarted && _coverPanel.Visible)
                {
                    _coverPanel.Visible = false;
                }
            }
            else if (string.Equals(msg, "antigravity:ready", StringComparison.Ordinal))
            {
                if (!_animFirstCycleDone)
                {
                    _animFirstCycleDone = true;
                    if (_targetReady && !_dismissStarted && !_holdTimer.Enabled)
                    {
                        _holdTimer.Start();
                    }
                }
            }
            else if (string.Equals(msg, "antigravity:faded", StringComparison.Ordinal))
            {
                _dissolveFallbackTimer.Stop();
                StartCurtainFadeOut(false);
            }
            else if (string.Equals(msg, "antigravity:skip", StringComparison.Ordinal))
            {
                BeginDismiss(true);
            }
        }

        private void TryCompleteAndDismiss()
        {
            if (_animFirstCycleDone && _targetReady)
            {
                BeginDismiss(false);
            }
        }

        private void BeginDismiss(bool fast)
        {
            if (_dismissStarted) return;
            _dismissStarted = true;
            _holdTimer.Stop();
            _safetyTimer.Stop();

            // Final exact bounds snap before reveal
            TargetWindowInfo best = WindowTracker.FindBestTargetWindow(_targetProcessName, _selfPid, Handle, _preExistingHwnds);
            if (best != null && _cfg.followWindow && !_cfg.fullscreen)
            {
                ApplyWindowBounds(best.Bounds, true);
            }

            if (!_previewOnly && _detectedTargetHwnd != IntPtr.Zero)
            {
                WindowTracker.TryFocusWindow(_detectedTargetHwnd);
            }

            if (fast || _coverPanel.Visible)
            {
                StartCurtainFadeOut(true);
                return;
            }

            // Stage 1: Dissolve animation graphics cleanly to solid background inside WebView2 (zero WS_EX_LAYERED conflict!)
            try
            {
                if (_webView != null && _webView.CoreWebView2 != null)
                {
                    _webView.CoreWebView2.ExecuteScriptAsync("window.AntigravityBoot && window.AntigravityBoot.dismiss();");
                    _dissolveFallbackTimer.Start();
                    return;
                }
            }
            catch
            {
            }

            StartCurtainFadeOut(true);
        }

        private void StartCurtainFadeOut(bool fast)
        {
            if (_windowFadeStarted) return;
            _windowFadeStarted = true;
            _dissolveFallbackTimer.Stop();

            // Stage 2: Swap in pixel-identical solid cover panel & detach WebView2 visibility before fading pure GDI form -> zero DWM blink!
            _coverPanel.Visible = true;
            _coverPanel.BringToFront();
            _webView.Visible = false;
            _fadingOut = true;
            _fadeStep = fast ? 0.12 : 0.08;
            _fadeTimer.Start();
        }

        private void OnFadeTick(object sender, EventArgs e)
        {
            if (_fadingOut)
            {
                double next = Opacity - _fadeStep;
                if (next <= 0.0)
                {
                    Opacity = 0.0;
                    _fadingOut = false;
                    _fadeTimer.Stop();
                    Close();
                }
                else
                {
                    Opacity = next;
                }
            }
        }

        private static string ResolveHtmlPath(string configured)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            if (!string.IsNullOrWhiteSpace(configured))
            {
                string candidate = Path.IsPathRooted(configured)
                    ? configured
                    : Path.GetFullPath(Path.Combine(baseDir, configured));
                if (File.Exists(candidate)) return candidate;
            }
            string[] fallbacks = new string[]
            {
                Path.GetFullPath(Path.Combine(baseDir, "..\\..\\index.html")),
                Path.GetFullPath(Path.Combine(baseDir, "..\\index.html")),
                Path.GetFullPath(Path.Combine(baseDir, "index.html"))
            };
            foreach (string p in fallbacks)
            {
                if (File.Exists(p)) return p;
            }
            return string.Empty;
        }
    }

    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

        [STAThread]
        private static void Main(string[] args)
        {
            Stopwatch bootWatch = Stopwatch.StartNew();

            try
            {
                SetProcessDpiAwarenessContext(new IntPtr(-4));
            }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }

            LauncherConfig cfg = LoadConfig();
            bool previewOnly = false;
            int simulateLoadMs = 0;
            List<string> forward = new List<string>();

            if (args != null)
            {
                foreach (string arg in args)
                {
                    if (string.Equals(arg, "--preview", StringComparison.OrdinalIgnoreCase))
                    {
                        previewOnly = true;
                    }
                    else if (string.Equals(arg, "--fullscreen", StringComparison.OrdinalIgnoreCase))
                    {
                        cfg.fullscreen = true;
                    }
                    else if (string.Equals(arg, "--follow", StringComparison.OrdinalIgnoreCase))
                    {
                        cfg.fullscreen = false;
                        cfg.followWindow = true;
                    }
                    else if (arg.StartsWith("--theme=", StringComparison.OrdinalIgnoreCase))
                    {
                        cfg.theme = arg.Substring("--theme=".Length);
                    }
                    else if (arg.StartsWith("--simulate-load-ms=", StringComparison.OrdinalIgnoreCase))
                    {
                        int parsedMs;
                        if (int.TryParse(arg.Substring("--simulate-load-ms=".Length), out parsedMs) && parsedMs > 0)
                        {
                            simulateLoadMs = parsedMs;
                        }
                    }
                    else if (string.Equals(arg, "--sound", StringComparison.OrdinalIgnoreCase))
                    {
                        cfg.sound = true;
                    }
                    else
                    {
                        forward.Add(arg);
                    }
                }
            }

            string targetExe = ResolveTargetExe(cfg.targetExe);
            string targetProcessName = !string.IsNullOrWhiteSpace(targetExe)
                ? Path.GetFileNameWithoutExtension(targetExe)
                : "Antigravity";

            // Snapshot pre-existing windows; SplashForm will appear immediately as a solid curtain and launch Antigravity in OnShown (~20ms)
            int selfPid = Process.GetCurrentProcess().Id;
            HashSet<IntPtr> preExistingHwnds = new HashSet<IntPtr>();
            foreach (TargetWindowInfo info in WindowTracker.EnumTargetWindows(targetProcessName, selfPid, IntPtr.Zero))
            {
                preExistingHwnds.Add(info.Handle);
            }

            // Pick effective theme: Light UI -> Porcelain (#2); Dark UI -> random Obsidian (#1) or Monoline Dark (#3)
            string effectiveTheme = ThemeDetector.ResolveEffectiveTheme(cfg.theme);

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SplashForm(
                cfg,
                effectiveTheme,
                previewOnly,
                simulateLoadMs,
                targetExe,
                forward.ToArray(),
                targetProcessName,
                preExistingHwnds,
                bootWatch
            ));
        }

        internal static void LaunchProcessNow(string targetExe, string[] forwardArgs)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = targetExe;
                psi.WorkingDirectory = Path.GetDirectoryName(targetExe);
                psi.UseShellExecute = true;
                if (forwardArgs != null && forwardArgs.Length > 0)
                {
                    List<string> quoted = new List<string>();
                    foreach (string a in forwardArgs)
                    {
                        if (a.IndexOf(' ') >= 0 || a.IndexOf('"') >= 0)
                        {
                            quoted.Add("\"" + a.Replace("\"", "\\\"") + "\"");
                        }
                        else
                        {
                            quoted.Add(a);
                        }
                    }
                    psi.Arguments = string.Join(" ", quoted.ToArray());
                }
                Process.Start(psi);
            }
            catch
            {
            }
        }

        private static string ResolveTargetExe(string configured)
        {
            if (!string.IsNullOrWhiteSpace(configured)
                && !string.Equals(configured, "auto", StringComparison.OrdinalIgnoreCase)
                && File.Exists(configured))
            {
                return configured;
            }

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string[] candidates = new string[]
            {
                Path.Combine(localAppData, "Programs", "Antigravity", "Antigravity.exe"),
                Path.Combine(programFiles, "Antigravity", "Antigravity.exe")
            };
            foreach (string c in candidates)
            {
                if (File.Exists(c)) return c;
            }
            return string.Empty;
        }

        private static LauncherConfig LoadConfig()
        {
            LauncherConfig defaults = new LauncherConfig();
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] paths = new string[]
            {
                Path.GetFullPath(Path.Combine(baseDir, "..\\config.local.json")),
                Path.GetFullPath(Path.Combine(baseDir, "config.local.json")),
                Path.GetFullPath(Path.Combine(baseDir, "..\\config.json")),
                Path.GetFullPath(Path.Combine(baseDir, "..\\config.example.json"))
            };

            JavaScriptSerializer ser = new JavaScriptSerializer();
            foreach (string path in paths)
            {
                if (!File.Exists(path)) continue;
                try
                {
                    string json = File.ReadAllText(path);
                    LauncherConfig parsed = ser.Deserialize<LauncherConfig>(json);
                    if (parsed != null)
                    {
                        if (string.IsNullOrWhiteSpace(parsed.targetExe)) parsed.targetExe = defaults.targetExe;
                        if (string.IsNullOrWhiteSpace(parsed.htmlPath)) parsed.htmlPath = defaults.htmlPath;
                        if (string.IsNullOrWhiteSpace(parsed.theme)) parsed.theme = defaults.theme;
                        if (parsed.holdAfterReadyMs <= 0) parsed.holdAfterReadyMs = defaults.holdAfterReadyMs;
                        if (parsed.renderSettleMs <= 0) parsed.renderSettleMs = defaults.renderSettleMs;
                        if (parsed.maxWaitMs <= 0) parsed.maxWaitMs = defaults.maxWaitMs;
                        return parsed;
                    }
                }
                catch
                {
                }
            }
            return defaults;
        }
    }
}
