using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows.Forms;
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
        public int launchDelayMs { get; set; }
        public int holdAfterReadyMs { get; set; }
        public int maxWaitMs { get; set; }

        public LauncherConfig()
        {
            targetExe = "auto";
            htmlPath = "..\\..\\index.html";
            theme = "obsidian";
            sound = false;
            followWindow = true;
            fullscreen = false;
            launchDelayMs = 240;
            holdAfterReadyMs = 580;
            maxWaitMs = 8500;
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

    internal static class WindowTracker
    {
        private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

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

        public static SavedWindowBounds FindTargetWindowBounds(string targetProcessName, int selfPid, IntPtr selfHandle)
        {
            if (string.IsNullOrWhiteSpace(targetProcessName)) return null;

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
                return null;
            }

            if (targetPids.Count == 0) return null;

            SavedWindowBounds best = null;
            long bestArea = 0;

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
                    Rectangle work = Screen.FromRectangle(rect).WorkingArea;
                    rect = work;
                }

                long area = (long)rect.Width * rect.Height;
                if (area > bestArea)
                {
                    bestArea = area;
                    best = new SavedWindowBounds
                    {
                        x = rect.X,
                        y = rect.Y,
                        width = rect.Width,
                        height = rect.Height,
                        maximized = zoomed
                    };
                }
                return true;
            }, IntPtr.Zero);

            return best;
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

                // Ensure saved rect is still visible on a connected display
                Rectangle rect = new Rectangle(b.x, b.y, b.width, b.height);
                bool onAnyScreen = false;
                foreach (Screen sc in Screen.AllScreens)
                {
                    Rectangle inter = Rectangle.Intersect(sc.WorkingArea, rect);
                    if (inter.Width >= 200 && inter.Height >= 150)
                    {
                        onAnyScreen = true;
                        break;
                    }
                }
                return onAnyScreen ? b : null;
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
        private readonly bool _previewOnly;
        private readonly string[] _forwardArgs;
        private readonly string _targetProcessName;
        private readonly int _selfPid;

        private readonly WebView2 _webView;
        private readonly Timer _fadeTimer;
        private readonly Timer _holdTimer;
        private readonly Timer _launchTimer;
        private readonly Timer _safetyTimer;
        private readonly Timer _trackTimer;

        private bool _fadingIn;
        private bool _fadingOut;
        private bool _targetLaunched;
        private bool _dismissStarted;
        private double _fadeStep;
        private bool _isSquaredFrame;
        private SavedWindowBounds _lastApplied;

        public SplashForm(LauncherConfig cfg, bool previewOnly, string[] forwardArgs)
        {
            _cfg = cfg;
            _previewOnly = previewOnly;
            _forwardArgs = forwardArgs;
            _selfPid = Process.GetCurrentProcess().Id;

            string resolvedTarget = ResolveTargetExe(cfg.targetExe);
            _targetProcessName = !string.IsNullOrWhiteSpace(resolvedTarget)
                ? Path.GetFileNameWithoutExtension(resolvedTarget)
                : "Antigravity";

            bool isLight = string.Equals(cfg.theme, "porcelain", StringComparison.OrdinalIgnoreCase)
                || string.Equals(cfg.theme, "monolineLight", StringComparison.OrdinalIgnoreCase)
                || string.Equals(cfg.theme, "light", StringComparison.OrdinalIgnoreCase);
            Color bgColor = isLight ? Color.White : Color.Black;

            Text = "Antigravity";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = bgColor;
            Opacity = 0.0;
            KeyPreview = true;

            // Choose initial bounds dynamically: live Antigravity window -> last saved window -> active monitor working area
            SavedWindowBounds initial = ComputeInitialBounds();
            ApplyWindowBounds(initial, false);

            _webView = new WebView2();
            _webView.Dock = DockStyle.Fill;
            _webView.DefaultBackgroundColor = bgColor;
            Controls.Add(_webView);

            _fadeTimer = new Timer();
            _fadeTimer.Interval = 16;
            _fadeTimer.Tick += OnFadeTick;

            _holdTimer = new Timer();
            _holdTimer.Interval = Math.Max(50, cfg.holdAfterReadyMs);
            _holdTimer.Tick += delegate
            {
                _holdTimer.Stop();
                BeginDismiss(false);
            };

            _launchTimer = new Timer();
            _launchTimer.Interval = Math.Max(50, cfg.launchDelayMs);
            _launchTimer.Tick += delegate
            {
                _launchTimer.Stop();
                LaunchTargetIfNeeded();
            };

            _safetyTimer = new Timer();
            _safetyTimer.Interval = Math.Max(3500, cfg.maxWaitMs);
            _safetyTimer.Tick += delegate
            {
                _safetyTimer.Stop();
                LaunchTargetIfNeeded();
                BeginDismiss(true);
            };

            _trackTimer = new Timer();
            _trackTimer.Interval = 33;
            _trackTimer.Tick += OnTrackTick;

            Load += OnFormLoad;
            KeyDown += OnFormKeyDown;
            FormClosed += delegate
            {
                _trackTimer.Stop();
                if (_lastApplied != null && !_cfg.fullscreen)
                {
                    WindowTracker.SaveBounds(_lastApplied);
                }
            };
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
                SavedWindowBounds live = WindowTracker.FindTargetWindowBounds(_targetProcessName, _selfPid, IntPtr.Zero);
                if (live != null) return live;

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

            _lastApplied = b;
            Rectangle screenWork = Screen.FromRectangle(new Rectangle(b.x, b.y, b.width, b.height)).WorkingArea;
            bool fillsScreen = b.maximized
                || _cfg.fullscreen
                || (b.width >= screenWork.Width - 4 && b.height >= screenWork.Height - 4);
            _isSquaredFrame = fillsScreen;

            SetBounds(b.x, b.y, b.width, b.height);
            if (updateDwm && IsHandleCreated)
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

        private void OnTrackTick(object sender, EventArgs e)
        {
            if (!_cfg.followWindow || _cfg.fullscreen) return;
            SavedWindowBounds live = WindowTracker.FindTargetWindowBounds(_targetProcessName, _selfPid, Handle);
            if (live != null)
            {
                ApplyWindowBounds(live, true);
            }
        }

        private void OnFormKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                LaunchTargetIfNeeded();
                BeginDismiss(true);
            }
        }

        private async void OnFormLoad(object sender, EventArgs e)
        {
            _safetyTimer.Start();
            if (_cfg.followWindow && !_cfg.fullscreen)
            {
                _trackTimer.Start();
            }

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
                    LaunchTargetIfNeeded();
                    Close();
                    return;
                }

                string fileUri = new Uri(htmlFullPath).AbsoluteUri;
                string soundFlag = _cfg.sound ? "1" : "0";
                string themeName = string.IsNullOrWhiteSpace(_cfg.theme) ? "obsidian" : Uri.EscapeDataString(_cfg.theme);
                string url = string.Format("{0}?splash=1&minimal=1&theme={1}&sound={2}", fileUri, themeName, soundFlag);
                core.Navigate(url);
            }
            catch
            {
                LaunchTargetIfNeeded();
                Close();
            }
        }

        private void OnNavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            _fadingIn = true;
            _fadingOut = false;
            _fadeStep = 0.11;
            _fadeTimer.Start();
            _launchTimer.Start();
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

            if (string.Equals(msg, "antigravity:ready", StringComparison.Ordinal))
            {
                LaunchTargetIfNeeded();
                if (!_dismissStarted && !_holdTimer.Enabled)
                {
                    _holdTimer.Start();
                }
            }
            else if (string.Equals(msg, "antigravity:skip", StringComparison.Ordinal))
            {
                LaunchTargetIfNeeded();
                BeginDismiss(true);
            }
        }

        private void BeginDismiss(bool fast)
        {
            if (_dismissStarted) return;
            _dismissStarted = true;
            _holdTimer.Stop();
            _safetyTimer.Stop();

            // Final bounds sync right before fade-out so reveal aligns seamlessly
            OnTrackTick(this, EventArgs.Empty);

            try
            {
                if (_webView != null && _webView.CoreWebView2 != null)
                {
                    _webView.CoreWebView2.ExecuteScriptAsync("window.AntigravityBoot && window.AntigravityBoot.dismiss();");
                }
            }
            catch
            {
            }

            _fadingIn = false;
            _fadingOut = true;
            _fadeStep = fast ? 0.10 : 0.045;
            _fadeTimer.Start();
        }

        private void OnFadeTick(object sender, EventArgs e)
        {
            if (_fadingIn)
            {
                double next = Opacity + _fadeStep;
                if (next >= 1.0)
                {
                    Opacity = 1.0;
                    _fadingIn = false;
                    _fadeTimer.Stop();
                }
                else
                {
                    Opacity = next;
                }
            }
            else if (_fadingOut)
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

        private void LaunchTargetIfNeeded()
        {
            if (_previewOnly || _targetLaunched) return;
            _targetLaunched = true;

            string target = ResolveTargetExe(_cfg.targetExe);
            if (string.IsNullOrWhiteSpace(target) || !File.Exists(target)) return;

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = target;
                psi.WorkingDirectory = Path.GetDirectoryName(target);
                psi.UseShellExecute = true;
                if (_forwardArgs != null && _forwardArgs.Length > 0)
                {
                    List<string> quoted = new List<string>();
                    foreach (string a in _forwardArgs)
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
            try
            {
                // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4
                SetProcessDpiAwarenessContext(new IntPtr(-4));
            }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }

            LauncherConfig cfg = LoadConfig();
            bool previewOnly = false;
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

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SplashForm(cfg, previewOnly, forward.ToArray()));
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
                        if (parsed.launchDelayMs <= 0) parsed.launchDelayMs = defaults.launchDelayMs;
                        if (parsed.holdAfterReadyMs <= 0) parsed.holdAfterReadyMs = defaults.holdAfterReadyMs;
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
