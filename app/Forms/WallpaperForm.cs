using System.Text.Json;
using GlyphWallpaper.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace GlyphWallpaper.Forms;

public sealed class WallpaperForm : Form
{
    private readonly string _wwwDir;
    private WebView2 _webView;
    private bool _webReady;
    private bool _isDesktopMode = true;
    private bool _allowClose;
    private bool _paused;
    private string _lastVideoUrl = "";
    private WallpaperSettings? _lastSettings;

    public event Action? WebViewReady;
    public event Action<string>? RendererError;

    public WallpaperForm(string wwwDir)
    {
        _wwwDir = wwwDir;

        Text = "GlyphWallpaper";
        BackColor = Color.Black;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;

        _webView = CreateWebView();
        Controls.Add(_webView);
    }

    private static WebView2 CreateWebView() => new()
    {
        Dock = DockStyle.Fill,
        DefaultBackgroundColor = Color.Black
    };

    public async Task InitializeWebViewAsync()
    {
        var userDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GlyphWallpaper", "WebView2");
        Directory.CreateDirectory(userDataDir);

        var env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
        await _webView.EnsureCoreWebView2Async(env);

        var core = _webView.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;

        core.SetVirtualHostNameToFolderMapping(
            "glyph.local",
            _wwwDir,
            CoreWebView2HostResourceAccessKind.Allow);

        core.WebMessageReceived += (_, e) =>
        {
            try
            {
                using var doc = JsonDocument.Parse(e.WebMessageAsJson);
                if (doc.RootElement.TryGetProperty("type", out var t) && t.GetString() == "videoError")
                {
                    var msg = doc.RootElement.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
                    RendererError?.Invoke(msg);
                }
            }
            catch { }
        };

        core.NavigationCompleted += (_, _) =>
        {
            _webReady = true;
            WebViewReady?.Invoke();
            if (_lastSettings != null)
                PostState(_lastSettings, _lastVideoUrl, _paused);
        };

        core.Navigate("https://glyph.local/index.html");
    }

    /// <summary>
    /// Safely toggles between Desktop Wallpaper (WorkerW) and normal Preview Window mode,
    /// cleanly recreating WebView2 whenever FormBorderStyle/ShowInTaskbar recreates the Form handle.
    /// </summary>
    public async Task ApplyDisplayModeAsync(string mode, Screen screen, bool initialAttach = false)
    {
        bool wantDesktop = !string.Equals(mode, "window", StringComparison.OrdinalIgnoreCase);
        bool modeChanged = !initialAttach && (wantDesktop != _isDesktopMode);
        _isDesktopMode = wantDesktop;

        if (modeChanged)
        {
            // Dispose WebView2 BEFORE changing FormBorderStyle/ShowInTaskbar to avoid broken CoreWebView2Controller
            _webReady = false;
            Controls.Remove(_webView);
            _webView.Dispose();
        }

        if (_isDesktopMode)
        {
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.None;
            if (!Visible) Show();
            DesktopWallpaperHost.AttachToDesktop(this, screen);
            DesktopWallpaperHost.StartDesktopWatchdog();
        }
        else
        {
            DesktopWallpaperHost.StopDesktopWatchdog();
            DesktopWallpaperHost.DetachFromDesktop(this);
            DesktopWallpaperHost.RestoreDesktopWallpaper();

            FormBorderStyle = FormBorderStyle.Sizable;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.Manual;
            int w = Math.Min(1280, screen.WorkingArea.Width - 80);
            int h = Math.Min(720, screen.WorkingArea.Height - 80);
            Bounds = new Rectangle(
                screen.WorkingArea.X + (screen.WorkingArea.Width - w) / 2,
                screen.WorkingArea.Y + (screen.WorkingArea.Height - h) / 2,
                w, h);
            if (!Visible) Show();
            Activate();
        }

        if (modeChanged)
        {
            _webView = CreateWebView();
            Controls.Add(_webView);
            await InitializeWebViewAsync();
        }
    }

    public void ReattachToDesktop(Screen screen)
    {
        if (!_isDesktopMode || IsDisposed) return;
        DesktopWallpaperHost.AttachToDesktop(this, screen);
    }

    public void PostState(WallpaperSettings settings, string videoUrl, bool paused)
    {
        _lastSettings = settings;
        _lastVideoUrl = videoUrl;
        _paused = paused;
        if (!_webReady || IsDisposed) return;

        var payload = new
        {
            type = "state",
            videoUrl,
            isImage = LocalVideoServer.IsImageFile(settings.VideoPath),
            paused,
            textMode = settings.TextMode,
            remixMask = settings.RemixMask,
            remixSlotSize = settings.RemixSlotSize,
            textAnim = settings.TextAnim,
            animSpeed = settings.AnimSpeed,
            customText = settings.CustomText,
            fontFamily = settings.FontFamily,
            fontBold = settings.FontBold,
            cellBg = settings.CellBg,
            theme = settings.Theme,
            fit = settings.Fit,
            fontSize = settings.FontSize,
            blackCut = settings.BlackCut,
            brightness = settings.Brightness,
            gamma = settings.Gamma,
            saturation = settings.Saturation,
            contrast = settings.Contrast,
            clarity = settings.Clarity,
            edgeBoost = settings.EdgeBoost,
            hysteresis = settings.Hysteresis,
            mediaUnderlay = settings.MediaUnderlay,
            lightWave = settings.LightWave,
            particles = settings.Particles,
            glow = settings.Glow,
            matrixRain = settings.MatrixRain,
            scanlines = settings.Scanlines,
            chromatic = settings.Chromatic,
            invert = settings.Invert,
            flipH = settings.FlipH,
            showHud = settings.ShowHud,
            playbackSpeed = settings.PlaybackSpeed,
            muted = settings.Muted,
            targetFps = settings.TargetFps
        };
        PostJsonSafe(JsonSerializer.Serialize(payload));
    }

    public void SetPaused(bool paused)
    {
        _paused = paused;
        if (!_webReady || IsDisposed) return;
        PostJsonSafe(paused ? "{\"type\":\"paused\",\"value\":true}" : "{\"type\":\"paused\",\"value\":false}");
    }

    public void ReloadWallpaper()
    {
        if (_webReady && !IsDisposed && _webView.CoreWebView2 != null)
            _webView.CoreWebView2.Reload();
    }

    public async Task<byte[]?> CaptureFramePngAsync()
    {
        if (!_webReady || IsDisposed || _webView.CoreWebView2 == null) return null;
        try
        {
            using var ms = new MemoryStream();
            await _webView.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    private void PostJsonSafe(string json)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try
        {
            if (InvokeRequired)
            {
                BeginInvoke(() =>
                {
                    if (!IsDisposed && _webView.CoreWebView2 != null)
                        _webView.CoreWebView2.PostWebMessageAsJson(json);
                });
            }
            else
            {
                _webView.CoreWebView2?.PostWebMessageAsJson(json);
            }
        }
        catch { }
    }

    public void ForceClose()
    {
        _allowClose = true;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_allowClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnFormClosing(e);
    }
}
