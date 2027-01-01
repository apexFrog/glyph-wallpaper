using System.Diagnostics;
using System.Text.Json;
using GlyphWallpaper.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace GlyphWallpaper.Forms;

public sealed class SettingsForm : Form
{
    private readonly string _wwwDir;
    private readonly WebView2 _webView;
    private readonly Func<object> _getSnapshot;
    private readonly Action<WallpaperSettings> _onSettingsUpdated;
    private readonly Func<Task<string?>> _onPickVideo;
    private readonly Func<Task<string?>> _onCaptureLivePng;
    private readonly Action _onReloadWallpaper;
    private readonly Action<string> _onSavePreset;
    private readonly Action<string> _onApplyUserPreset;
    private readonly Action<string> _onDeletePreset;
    private readonly Func<ExportRequest, Action<int, int>, CancellationToken, Task> _onRunExport;

    private bool _webReady;
    private CancellationTokenSource? _exportCts;
    private static readonly JsonSerializerOptions CamelJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public SettingsForm(
        string wwwDir,
        Func<object> getSnapshot,
        Action<WallpaperSettings> onSettingsUpdated,
        Func<Task<string?>> onPickVideo,
        Func<Task<string?>> onCaptureLivePng,
        Action onReloadWallpaper,
        Action<string> onSavePreset,
        Action<string> onApplyUserPreset,
        Action<string> onDeletePreset,
        Func<ExportRequest, Action<int, int>, CancellationToken, Task> onRunExport)
    {
        _wwwDir = wwwDir;
        _getSnapshot = getSnapshot;
        _onSettingsUpdated = onSettingsUpdated;
        _onPickVideo = onPickVideo;
        _onCaptureLivePng = onCaptureLivePng;
        _onReloadWallpaper = onReloadWallpaper;
        _onSavePreset = onSavePreset;
        _onApplyUserPreset = onApplyUserPreset;
        _onDeletePreset = onDeletePreset;
        _onRunExport = onRunExport;

        Text = "GlyphWallpaper — Настройки и Экспорт";
        BackColor = Color.FromArgb(13, 17, 23);
        Size = new Size(760, 740);
        MinimumSize = new Size(640, 600);
        StartPosition = FormStartPosition.CenterScreen;

        _webView = new WebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.FromArgb(13, 17, 23)
        };
        Controls.Add(_webView);

        Load += async (_, _) => await InitAsync();
    }

    private async Task InitAsync()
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

        core.SetVirtualHostNameToFolderMapping(
            "glyph.local",
            _wwwDir,
            CoreWebView2HostResourceAccessKind.Allow);

        core.WebMessageReceived += OnWebMessage;
        core.NavigationCompleted += (_, _) =>
        {
            _webReady = true;
            PushStateToUi();
        };

        core.Navigate("https://glyph.local/settings.html");
    }

    public void PushStateToUi()
    {
        if (!_webReady || IsDisposed || _webView.CoreWebView2 == null) return;
        var json = JsonSerializer.Serialize(new { type = "init", data = _getSnapshot() }, CamelJson);
        PostJson(json);
    }

    public void NotifyStatus(string text, bool isError = false)
    {
        if (!_webReady || IsDisposed) return;
        PostJson(JsonSerializer.Serialize(new { type = "status", text, isError }, CamelJson));
    }

    private void PostJson(string json)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try
        {
            if (InvokeRequired)
                BeginInvoke(() => _webView.CoreWebView2?.PostWebMessageAsJson(json));
            else
                _webView.CoreWebView2?.PostWebMessageAsJson(json);
        }
        catch { }
    }

    private async void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            string? type = root.TryGetProperty("type", out var tEl) ? tEl.GetString() : null;

            switch (type)
            {
                case "pickVideo":
                    await _onPickVideo();
                    PushStateToUi();
                    break;

                case "updateSettings":
                    if (root.TryGetProperty("settings", out var sEl))
                    {
                        var updated = JsonSerializer.Deserialize<WallpaperSettings>(
                            sEl.GetRawText(),
                            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                        if (updated != null)
                            _onSettingsUpdated(updated);
                    }
                    break;

                case "reloadWallpaper":
                    _onReloadWallpaper();
                    break;

                case "savePreset":
                    if (root.TryGetProperty("name", out var pnEl))
                    {
                        var name = pnEl.GetString() ?? "";
                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            _onSavePreset(name);
                            NotifyStatus($"Пресет «{name}» сохранён.");
                        }
                    }
                    break;

                case "applyUserPreset":
                    if (root.TryGetProperty("id", out var pidEl))
                    {
                        var id = pidEl.GetString() ?? "";
                        if (!string.IsNullOrWhiteSpace(id))
                            _onApplyUserPreset(id);
                    }
                    break;

                case "deletePreset":
                    if (root.TryGetProperty("id", out var didEl))
                    {
                        var id = didEl.GetString() ?? "";
                        if (!string.IsNullOrWhiteSpace(id))
                            _onDeletePreset(id);
                    }
                    break;

                case "capturePng":
                {
                    var saved = await _onCaptureLivePng();
                    if (!string.IsNullOrWhiteSpace(saved))
                        NotifyStatus($"Кадр сохранён: {Path.GetFileName(saved)}");
                    break;
                }

                case "startExport":
                    await HandleStartExportAsync(root);
                    break;

                case "cancelExport":
                    _exportCts?.Cancel();
                    break;

                case "openFolder":
                    if (root.TryGetProperty("path", out var pEl))
                    {
                        var p = pEl.GetString();
                        if (!string.IsNullOrWhiteSpace(p))
                        {
                            var dir = File.Exists(p) ? Path.GetDirectoryName(p) : p;
                            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
                        }
                    }
                    break;
            }
        }
        catch (Exception ex)
        {
            NotifyStatus($"Ошибка: {ex.Message}", true);
        }
    }

    private async Task HandleStartExportAsync(JsonElement root)
    {
        if (_exportCts != null) return;

        string videoPath = root.GetProperty("videoPath").GetString() ?? "";
        if (string.IsNullOrWhiteSpace(videoPath) || !File.Exists(videoPath))
        {
            NotifyStatus("Сначала выберите видеофайл!", true);
            return;
        }

        string mode = root.GetProperty("mode").GetString() ?? "mp4";
        string preset = root.GetProperty("preset").GetString() ?? "pc";
        string textMode = root.TryGetProperty("textMode", out var tm) ? tm.GetString() ?? "shape" : "shape";
        int remixMask = root.TryGetProperty("remixMask", out var rm) ? rm.GetInt32() : 23;
        int remixSlotSize = root.TryGetProperty("remixSlotSize", out var rs) ? rs.GetInt32() : 8;
        string textAnim = root.TryGetProperty("textAnim", out var ta) ? ta.GetString() ?? "live_type" : "live_type";
        double animSpeed = root.TryGetProperty("animSpeed", out var asp) ? asp.GetDouble() : 1.0;
        string customText = root.TryGetProperty("customText", out var ct) ? ct.GetString() ?? "" : "";
        string fontFamily = root.TryGetProperty("fontFamily", out var ff) ? ff.GetString() ?? "Consolas" : "Consolas";
        bool fontBold = !root.TryGetProperty("fontBold", out var fb) || fb.GetBoolean();
        double cellBg = root.TryGetProperty("cellBg", out var cb) ? cb.GetDouble() : 0.12;
        string theme = root.GetProperty("theme").GetString() ?? "natural";
        string fit = root.GetProperty("fit").GetString() ?? "cover";
        int fontSize = root.GetProperty("fontSize").GetInt32();
        double blackCut = root.GetProperty("blackCut").GetDouble();
        double brightness = root.TryGetProperty("brightness", out var br) ? br.GetDouble() : 1.0;
        double gamma = root.TryGetProperty("gamma", out var gm) ? gm.GetDouble() : 0.96;
        double sat = root.GetProperty("saturation").GetDouble();
        double contrast = root.GetProperty("contrast").GetDouble();
        double clarity = root.TryGetProperty("clarity", out var cl) ? cl.GetDouble() : 0.75;
        double edgeBoost = root.GetProperty("edgeBoost").GetDouble();
        double mediaUnderlay = root.TryGetProperty("mediaUnderlay", out var mu) ? mu.GetDouble() : 0.0;
        double scanlines = root.TryGetProperty("scanlines", out var sc) ? sc.GetDouble() : 0.0;
        bool invert = root.TryGetProperty("invert", out var inv) && inv.GetBoolean();
        bool keepAudio = root.TryGetProperty("keepAudio", out var ka) && ka.GetBoolean();

        double? startSec = TryReadOptDouble(root, "startSec");
        double? durSec = TryReadOptDouble(root, "durationSec");
        double? tsSec = TryReadOptDouble(root, "timestampSec");

        string ext = mode == "png" ? ".png" : ".mp4";
        using var sfd = new SaveFileDialog
        {
            Title = mode == "png" ? "Сохранить PNG-обои" : "Сохранить живые обои (MP4)",
            InitialDirectory = Path.GetDirectoryName(videoPath),
            FileName = $"{Path.GetFileNameWithoutExtension(videoPath)}_{textMode}_{preset}_{theme}{ext}",
            Filter = mode == "png" ? "PNG изображение (*.png)|*.png" : "MP4 видео (*.mp4)|*.mp4"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        var req = new ExportRequest(
            videoPath, sfd.FileName, preset, mode, fit, theme, textMode, remixMask, remixSlotSize,
            textAnim, animSpeed, customText, fontFamily, fontBold, cellBg,
            fontSize, blackCut, brightness, gamma, sat, contrast, clarity, edgeBoost, mediaUnderlay, scanlines, invert,
            startSec, durSec, tsSec, keepAudio);

        _exportCts = new CancellationTokenSource();
        PostJson(JsonSerializer.Serialize(new { type = "exportStarted", outputPath = sfd.FileName }));

        try
        {
            await _onRunExport(req, (done, total) =>
            {
                double pct = Math.Min(100.0, 100.0 * done / Math.Max(1, total));
                PostJson(JsonSerializer.Serialize(new { type = "exportProgress", done, total, pct }));
            }, _exportCts.Token);

            PostJson(JsonSerializer.Serialize(new { type = "exportDone", outputPath = sfd.FileName }));
        }
        catch (OperationCanceledException)
        {
            PostJson(JsonSerializer.Serialize(new { type = "exportError", message = "Экспорт отменён." }));
        }
        catch (Exception ex)
        {
            PostJson(JsonSerializer.Serialize(new { type = "exportError", message = ex.Message }));
        }
        finally
        {
            _exportCts?.Dispose();
            _exportCts = null;
        }
    }

    private static double? TryReadOptDouble(JsonElement root, string prop)
    {
        if (!root.TryGetProperty(prop, out var el)) return null;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out var v)) return v;
        if (el.ValueKind == JsonValueKind.String &&
            double.TryParse(el.GetString()?.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var sv))
            return sv;
        return null;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _exportCts?.Cancel();
        base.OnFormClosing(e);
    }
}
