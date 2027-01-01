using System.Drawing.Drawing2D;
using GlyphWallpaper.Forms;
using GlyphWallpaper.Services;
using Microsoft.Win32;

namespace GlyphWallpaper;

public sealed class TrayApplicationContext : ApplicationContext
{
    private readonly string _wwwDir;
    private readonly WallpaperSettings _settings;
    private readonly List<SavedPreset> _userPresets;
    private readonly LocalVideoServer _videoServer;
    private readonly WallpaperForm _wallpaperForm;
    private readonly NotifyIcon _trayIcon;
    private readonly System.Windows.Forms.Timer _saveDebounceTimer;
    private readonly System.Windows.Forms.Timer _healthAndFullscreenTimer;
    private readonly EventWaitHandle _showSettingsEvent;
    private readonly CancellationTokenSource _ipcCts = new();

    private SettingsForm? _settingsForm;
    private ToolStripMenuItem _modeMenuItem = null!;
    private ToolStripMenuItem _pauseMenuItem = null!;
    private bool _userPaused;
    private bool _fullscreenPaused;
    private bool _sessionLocked;
    private int _healthTickCounter;

    public TrayApplicationContext(string? initialVideo)
    {
        _wwwDir = Path.Combine(AppContext.BaseDirectory, "www");
        _settings = ConfigManager.Load();
        _userPresets = ConfigManager.LoadPresets();

        if (!string.IsNullOrWhiteSpace(initialVideo) && File.Exists(initialVideo))
            _settings.VideoPath = initialVideo;

        _videoServer = new LocalVideoServer();
        _videoServer.SetVideo(_settings.VideoPath);

        _wallpaperForm = new WallpaperForm(_wwwDir);

        _saveDebounceTimer = new System.Windows.Forms.Timer { Interval = 350 };
        _saveDebounceTimer.Tick += (_, _) =>
        {
            _saveDebounceTimer.Stop();
            ConfigManager.Save(_settings);
        };

        // Runs every 1s: auto-pause on fullscreen games/videos + recover if Explorer restarted
        _healthAndFullscreenTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _healthAndFullscreenTimer.Tick += OnHealthAndFullscreenTick;
        _healthAndFullscreenTimer.Start();

        _trayIcon = CreateTrayIcon();
        _showSettingsEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowSettingsEventName);
        StartSecondInstanceListener();

        WireEvents();
        SystemEvents.SessionEnding += OnSessionEnding;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        _ = StartAsync();
    }

    private void StartSecondInstanceListener()
    {
        _ = Task.Run(() =>
        {
            while (!_ipcCts.IsCancellationRequested)
            {
                try
                {
                    if (_showSettingsEvent.WaitOne(500) && !_ipcCts.IsCancellationRequested)
                    {
                        if (!_wallpaperForm.IsDisposed && _wallpaperForm.IsHandleCreated)
                            _wallpaperForm.BeginInvoke(ShowSettings);
                    }
                }
                catch { break; }
            }
        });
    }

    private void WireEvents()
    {
        _wallpaperForm.WebViewReady += () =>
        {
            _wallpaperForm.PostState(_settings, _videoServer.GetCurrentUrl(), IsEffectivelyPaused());
        };

        _wallpaperForm.RendererError += msg =>
        {
            _settingsForm?.NotifyStatus($"Видео: {msg}", true);
        };
    }

    private async Task StartAsync()
    {
        var screen = DesktopWallpaperHost.ResolveScreen(_settings.MonitorDeviceName);
        await _wallpaperForm.ApplyDisplayModeAsync(_settings.DisplayMode, screen, initialAttach: true);
        await _wallpaperForm.InitializeWebViewAsync();

        // Open Settings automatically on first launch or if no video is chosen yet
        if (!File.Exists(ConfigManager.ConfigFilePath) || string.IsNullOrWhiteSpace(_settings.VideoPath))
        {
            ConfigManager.Save(_settings);
            ShowSettings();
        }
    }

    private NotifyIcon CreateTrayIcon()
    {
        var menu = new ContextMenuStrip();

        var miSettings = new ToolStripMenuItem("Настройки и Экспорт…");
        miSettings.Font = new Font(miSettings.Font, FontStyle.Bold);
        miSettings.Click += (_, _) => ShowSettings();

        var miPick = new ToolStripMenuItem("Выбрать видео или фото…");
        miPick.Click += async (_, _) =>
        {
            await PickVideoAsync();
            _settingsForm?.PushStateToUi();
        };

        _modeMenuItem = new ToolStripMenuItem();
        _modeMenuItem.Click += async (_, _) => await ToggleDisplayModeAsync();

        _pauseMenuItem = new ToolStripMenuItem();
        _pauseMenuItem.Click += (_, _) => ToggleManualPause();

        var miReload = new ToolStripMenuItem("Перезагрузить обои");
        miReload.Click += (_, _) => _wallpaperForm.ReloadWallpaper();

        var miExit = new ToolStripMenuItem("Выход");
        miExit.Click += (_, _) => ExitApplication();

        menu.Items.Add(miSettings);
        menu.Items.Add(miPick);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_modeMenuItem);
        menu.Items.Add(_pauseMenuItem);
        menu.Items.Add(miReload);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(miExit);

        UpdateTrayLabels();

        var icon = new NotifyIcon
        {
            Icon = CreateAppIcon(),
            Text = "GlyphWallpaper (двойной клик — настройки)",
            ContextMenuStrip = menu,
            Visible = true
        };
        icon.DoubleClick += (_, _) => ShowSettings();
        return icon;
    }

    private void UpdateTrayLabels()
    {
        if (_modeMenuItem != null)
        {
            _modeMenuItem.Text = _settings.DisplayMode == "window"
                ? "Режим: Окно (переключить на Обои)"
                : "Режим: Обои (переключить в Окно)";
        }
        if (_pauseMenuItem != null)
        {
            _pauseMenuItem.Text = _userPaused ? "Продолжить" : "Пауза";
        }
    }

    private static Icon CreateAppIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(13, 17, 23));
            using var pen = new Pen(Color.FromArgb(47, 129, 247), 2.2f);
            g.DrawRectangle(pen, 2, 2, 27, 27);
            using var font = new Font("Consolas", 13, FontStyle.Bold, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(Color.FromArgb(88, 255, 160));
            g.DrawString("8B", font, brush, 5, 8);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    private bool IsEffectivelyPaused() => _userPaused || _fullscreenPaused || _sessionLocked;

    private void UpdatePauseState()
    {
        _wallpaperForm.SetPaused(IsEffectivelyPaused());
    }

    private void OnHealthAndFullscreenTick(object? sender, EventArgs e)
    {
        _healthTickCounter++;

        // Every 3s: verify WorkerW attachment (auto-recovers if explorer.exe restarted)
        if (_healthTickCounter % 3 == 0 && _settings.DisplayMode != "window")
        {
            if (!DesktopWallpaperHost.IsStillAttached(_wallpaperForm))
            {
                var scr = DesktopWallpaperHost.ResolveScreen(_settings.MonitorDeviceName);
                _wallpaperForm.ReattachToDesktop(scr);
            }
        }

        // Fullscreen game/app auto-pause
        if (!_settings.PauseOnFullscreen || _settings.DisplayMode == "window")
        {
            if (_fullscreenPaused)
            {
                _fullscreenPaused = false;
                UpdatePauseState();
            }
            return;
        }

        var screen = DesktopWallpaperHost.ResolveScreen(_settings.MonitorDeviceName);
        var settingsHandle = _settingsForm is { IsDisposed: false, IsHandleCreated: true }
            ? _settingsForm.Handle
            : IntPtr.Zero;

        bool fs = DesktopWallpaperHost.IsFullscreenAppOnScreen(screen, _wallpaperForm.Handle, settingsHandle);
        if (fs != _fullscreenPaused)
        {
            _fullscreenPaused = fs;
            UpdatePauseState();
        }
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock)
        {
            _sessionLocked = true;
            UpdatePauseState();
        }
        else if (e.Reason == SessionSwitchReason.SessionUnlock)
        {
            _sessionLocked = false;
            UpdatePauseState();
            if (_settings.DisplayMode != "window")
            {
                var screen = DesktopWallpaperHost.ResolveScreen(_settings.MonitorDeviceName);
                _wallpaperForm.ReattachToDesktop(screen);
            }
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (_settings.DisplayMode == "window" || _wallpaperForm.IsDisposed) return;
        try
        {
            _wallpaperForm.BeginInvoke(() =>
            {
                var screen = DesktopWallpaperHost.ResolveScreen(_settings.MonitorDeviceName);
                _wallpaperForm.ReattachToDesktop(screen);
            });
        }
        catch { }
    }

    private void OnSessionEnding(object? sender, SessionEndingEventArgs e)
    {
        DesktopWallpaperHost.RestoreDesktopWallpaper(_wallpaperForm);
        DesktopWallpaperHost.StopDesktopWatchdog();
    }

    private Task<string?> PickVideoAsync()
    {
        using var ofd = new OpenFileDialog
        {
            Title = "Выберите видео или фото для GlyphWallpaper",
            Filter = "Видео и фото (*.mp4;*.webm;*.mov;*.m4v;*.mkv;*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif)|*.mp4;*.webm;*.mov;*.m4v;*.mkv;*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif|" +
                     "Видео (*.mp4;*.webm;*.mov;*.m4v;*.mkv)|*.mp4;*.webm;*.mov;*.m4v;*.mkv|" +
                     "Изображения (*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif|" +
                     "Все файлы (*.*)|*.*"
        };
        if (!string.IsNullOrWhiteSpace(_settings.VideoPath) && File.Exists(_settings.VideoPath))
            ofd.InitialDirectory = Path.GetDirectoryName(_settings.VideoPath);

        if (ofd.ShowDialog(_settingsForm) == DialogResult.OK)
        {
            _settings.VideoPath = ofd.FileName;
            string url = _videoServer.SetVideo(ofd.FileName);
            _wallpaperForm.PostState(_settings, url, IsEffectivelyPaused());
            ScheduleSave();
            return Task.FromResult<string?>(ofd.FileName);
        }
        return Task.FromResult<string?>(null);
    }

    private async Task<string?> CaptureLivePngAsync()
    {
        var bytes = await _wallpaperForm.CaptureFramePngAsync();
        if (bytes == null || bytes.Length == 0) return null;

        string baseName = string.IsNullOrWhiteSpace(_settings.VideoPath)
            ? "glyph_wallpaper"
            : Path.GetFileNameWithoutExtension(_settings.VideoPath) + "_glyph";

        using var sfd = new SaveFileDialog
        {
            Title = "Сохранить текущий кадр как PNG-обои",
            FileName = $"{baseName}_{_settings.Theme}.png",
            Filter = "PNG изображение (*.png)|*.png"
        };
        if (sfd.ShowDialog(_settingsForm) != DialogResult.OK) return null;

        await File.WriteAllBytesAsync(sfd.FileName, bytes);
        return sfd.FileName;
    }

    private async void OnSettingsUpdated(WallpaperSettings updated)
    {
        bool displayChanged =
            _settings.DisplayMode != updated.DisplayMode ||
            _settings.MonitorDeviceName != updated.MonitorDeviceName;

        bool videoChanged = _settings.VideoPath != updated.VideoPath;

        if (_settings.Autostart != updated.Autostart)
            ConfigManager.SetAutostart(updated.Autostart);

        // Copy updated fields
        _settings.VideoPath = updated.VideoPath;
        _settings.MonitorDeviceName = updated.MonitorDeviceName;
        _settings.DisplayMode = updated.DisplayMode;
        _settings.Autostart = updated.Autostart;
        _settings.PauseOnFullscreen = updated.PauseOnFullscreen;
        _settings.TextMode = string.IsNullOrWhiteSpace(updated.TextMode) ? "shape" : updated.TextMode;
        _settings.RemixMask = updated.RemixMask > 0 ? updated.RemixMask : 1;
        _settings.RemixSlotSize = Math.Clamp(updated.RemixSlotSize, 4, 24);
        _settings.TextAnim = string.IsNullOrWhiteSpace(updated.TextAnim) ? "live_type" : updated.TextAnim;
        _settings.AnimSpeed = Math.Clamp(updated.AnimSpeed, 0.1, 4.0);
        _settings.CustomText = updated.CustomText ?? "";
        _settings.FontFamily = string.IsNullOrWhiteSpace(updated.FontFamily) ? "Consolas" : updated.FontFamily;
        _settings.FontBold = updated.FontBold;
        _settings.CellBg = Math.Clamp(updated.CellBg, 0.0, 0.65);
        _settings.Theme = string.IsNullOrWhiteSpace(updated.Theme) ? "natural" : updated.Theme;
        _settings.Fit = updated.Fit;
        _settings.FontSize = Math.Clamp(updated.FontSize, 8, 28);
        _settings.BlackCut = Math.Clamp(updated.BlackCut, 0.0, 0.35);
        _settings.Brightness = Math.Clamp(updated.Brightness, 0.4, 2.0);
        _settings.Gamma = Math.Clamp(updated.Gamma, 0.4, 2.0);
        _settings.Saturation = Math.Clamp(updated.Saturation, 0.4, 2.5);
        _settings.Contrast = Math.Clamp(updated.Contrast, 0.7, 1.8);
        _settings.Clarity = Math.Clamp(updated.Clarity, 0.0, 1.6);
        _settings.EdgeBoost = Math.Clamp(updated.EdgeBoost, 1.0, 2.5);
        _settings.Hysteresis = Math.Clamp(updated.Hysteresis, 0.0, 0.20);
        _settings.MediaUnderlay = Math.Clamp(updated.MediaUnderlay, 0.0, 0.85);
        _settings.LightWave = Math.Clamp(updated.LightWave, 0.0, 1.0);
        _settings.Particles = Math.Clamp(updated.Particles, 0.0, 1.0);
        _settings.Glow = Math.Clamp(updated.Glow, 0.0, 0.6);
        _settings.MatrixRain = Math.Clamp(updated.MatrixRain, 0.0, 1.0);
        _settings.Scanlines = Math.Clamp(updated.Scanlines, 0.0, 1.0);
        _settings.Chromatic = Math.Clamp(updated.Chromatic, 0.0, 1.0);
        _settings.Invert = updated.Invert;
        _settings.FlipH = updated.FlipH;
        _settings.ShowHud = string.IsNullOrWhiteSpace(updated.ShowHud) ? "none" : updated.ShowHud;
        _settings.PlaybackSpeed = Math.Clamp(updated.PlaybackSpeed, 0.25, 2.5);
        _settings.Muted = updated.Muted;
        _settings.TargetFps = Math.Clamp(updated.TargetFps, 12, 60);

        UpdateTrayLabels();

        if (videoChanged)
            _videoServer.SetVideo(_settings.VideoPath);

        if (displayChanged)
        {
            var screen = DesktopWallpaperHost.ResolveScreen(_settings.MonitorDeviceName);
            await _wallpaperForm.ApplyDisplayModeAsync(_settings.DisplayMode, screen);
        }

        if (!_settings.PauseOnFullscreen && _fullscreenPaused)
        {
            _fullscreenPaused = false;
        }

        _wallpaperForm.PostState(_settings, _videoServer.GetCurrentUrl(), IsEffectivelyPaused());
        ScheduleSave();
    }

    private async Task ToggleDisplayModeAsync()
    {
        _settings.DisplayMode = _settings.DisplayMode == "window" ? "desktop" : "window";
        UpdateTrayLabels();
        var screen = DesktopWallpaperHost.ResolveScreen(_settings.MonitorDeviceName);
        await _wallpaperForm.ApplyDisplayModeAsync(_settings.DisplayMode, screen);
        ScheduleSave();
        _settingsForm?.PushStateToUi();
    }

    private void ToggleManualPause()
    {
        _userPaused = !_userPaused;
        UpdateTrayLabels();
        UpdatePauseState();
    }

    private void OnSavePreset(string name)
    {
        string clean = (name ?? "").Trim();
        if (string.IsNullOrEmpty(clean)) return;

        var existing = _userPresets.FirstOrDefault(p => string.Equals(p.Name, clean, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            var updated = SavedPreset.FromSettings(existing.Id, clean, _settings);
            int idx = _userPresets.IndexOf(existing);
            _userPresets[idx] = updated;
        }
        else
        {
            _userPresets.Add(SavedPreset.FromSettings(Guid.NewGuid().ToString("N")[..8], clean, _settings));
        }
        ConfigManager.SavePresets(_userPresets);
        _settingsForm?.PushStateToUi();
    }

    private void OnDeletePreset(string id)
    {
        _userPresets.RemoveAll(p => p.Id == id);
        ConfigManager.SavePresets(_userPresets);
        _settingsForm?.PushStateToUi();
    }

    private void OnApplyUserPreset(string id)
    {
        var p = _userPresets.FirstOrDefault(x => x.Id == id);
        if (p == null) return;
        p.ApplyTo(_settings);
        _wallpaperForm.PostState(_settings, _videoServer.GetCurrentUrl(), IsEffectivelyPaused());
        ScheduleSave();
        _settingsForm?.PushStateToUi();
    }

    private object GetSettingsSnapshot()
    {
        var monitors = Screen.AllScreens.Select((s, i) => new
        {
            deviceName = s.DeviceName,
            label = $"Монитор {i + 1}: {s.Bounds.Width}×{s.Bounds.Height}" + (s.Primary ? " ★" : "")
        }).ToList();

        return new
        {
            settings = _settings,
            userPresets = _userPresets,
            monitors,
            hasFfmpeg = GlyphOfflineExporter.FindTool("ffmpeg.exe") != null
        };
    }

    private void ShowSettings()
    {
        if (_settingsForm == null || _settingsForm.IsDisposed)
        {
            _settingsForm = new SettingsForm(
                _wwwDir,
                GetSettingsSnapshot,
                OnSettingsUpdated,
                PickVideoAsync,
                CaptureLivePngAsync,
                () => _wallpaperForm.ReloadWallpaper(),
                OnSavePreset,
                OnApplyUserPreset,
                OnDeletePreset,
                (req, prog, ct) => Task.Run(() => GlyphOfflineExporter.Export(req, prog, ct), ct));
            _settingsForm.Show();
        }
        else
        {
            if (_settingsForm.WindowState == FormWindowState.Minimized)
                _settingsForm.WindowState = FormWindowState.Normal;
            _settingsForm.Show();
            _settingsForm.Activate();
            _settingsForm.PushStateToUi();
        }
    }

    private void ScheduleSave()
    {
        _saveDebounceTimer.Stop();
        _saveDebounceTimer.Start();
    }

    private void ExitApplication()
    {
        _ipcCts.Cancel();
        _healthAndFullscreenTimer.Stop();
        _saveDebounceTimer.Stop();
        ConfigManager.Save(_settings);

        _trayIcon.Visible = false;
        _trayIcon.Dispose();

        SystemEvents.SessionEnding -= OnSessionEnding;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;

        _settingsForm?.Close();
        DesktopWallpaperHost.RestoreDesktopWallpaper(_wallpaperForm);
        DesktopWallpaperHost.StopDesktopWatchdog();
        _wallpaperForm.ForceClose();
        _videoServer.Dispose();
        _showSettingsEvent.Dispose();

        ExitThread();
    }
}
