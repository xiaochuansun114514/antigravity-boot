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
        public bool fullscreen { get; set; }
        public int width { get; set; }
        public int height { get; set; }
        public int launchDelayMs { get; set; }
        public int holdAfterReadyMs { get; set; }
        public int maxWaitMs { get; set; }

        public LauncherConfig()
        {
            targetExe = "auto";
            htmlPath = "..\\..\\index.html";
            theme = "obsidian";
            sound = false;
            fullscreen = false;
            width = 840;
            height = 500;
            launchDelayMs = 280;
            holdAfterReadyMs = 580;
            maxWaitMs = 8500;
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
        private readonly WebView2 _webView;
        private readonly Timer _fadeTimer;
        private readonly Timer _holdTimer;
        private readonly Timer _launchTimer;
        private readonly Timer _safetyTimer;

        private bool _fadingIn;
        private bool _fadingOut;
        private bool _targetLaunched;
        private bool _dismissStarted;
        private double _fadeStep;

        public SplashForm(LauncherConfig cfg, bool previewOnly, string[] forwardArgs)
        {
            _cfg = cfg;
            _previewOnly = previewOnly;
            _forwardArgs = forwardArgs;

            bool isLight = string.Equals(cfg.theme, "porcelain", StringComparison.OrdinalIgnoreCase)
                || string.Equals(cfg.theme, "monolineLight", StringComparison.OrdinalIgnoreCase)
                || string.Equals(cfg.theme, "light", StringComparison.OrdinalIgnoreCase);
            Color bgColor = isLight ? Color.White : Color.Black;

            Text = "Antigravity";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = bgColor;
            Opacity = 0.0;
            KeyPreview = true;

            if (cfg.fullscreen)
            {
                Rectangle bounds = Screen.PrimaryScreen.Bounds;
                StartPosition = FormStartPosition.Manual;
                Location = bounds.Location;
                Size = bounds.Size;
            }
            else
            {
                float dpiScale = GetDpiScale();
                int w = Math.Max(480, (int)Math.Round(cfg.width * dpiScale));
                int h = Math.Max(320, (int)Math.Round(cfg.height * dpiScale));
                Rectangle work = Screen.PrimaryScreen.WorkingArea;
                w = Math.Min(w, (int)(work.Width * 0.9));
                h = Math.Min(h, (int)(work.Height * 0.9));
                Size = new Size(w, h);
            }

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

            Load += OnFormLoad;
            KeyDown += OnFormKeyDown;
        }

        private float GetDpiScale()
        {
            using (Graphics g = CreateGraphics())
            {
                return g.DpiX / 96.0f;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int corner = _cfg.fullscreen ? DWMWCP_DONOTROUND : DWMWCP_ROUND;
                DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

                if (!_cfg.fullscreen)
                {
                    bool isLight = BackColor == Color.White;
                    // COLORREF is 0x00BBGGRR
                    int borderColor = isLight ? 0x00E2DCD8 : 0x00262220;
                    DwmSetWindowAttribute(Handle, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));
                }
            }
            catch
            {
                // Older Windows 10 builds ignore DWMWA_WINDOW_CORNER_PREFERENCE gracefully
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
                // Fail-open: never block launching Antigravity if WebView2 fails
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
                    else if (string.Equals(arg, "--windowed", StringComparison.OrdinalIgnoreCase))
                    {
                        cfg.fullscreen = false;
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
                        if (parsed.width <= 0) parsed.width = defaults.width;
                        if (parsed.height <= 0) parsed.height = defaults.height;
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
