using System.Diagnostics;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace GlyphWallpaper.Services;

public sealed record ExportRequest(
    string VideoPath,
    string OutputPath,
    string Preset,
    string Mode,
    string Fit,
    string Theme,
    string TextMode,
    int RemixMask,
    int RemixSlotSize,
    string TextAnim,
    double AnimSpeed,
    string CustomText,
    string FontFamily,
    bool FontBold,
    double CellBg,
    int FontSize,
    double BlackCut,
    double Brightness,
    double Gamma,
    double Saturation,
    double Contrast,
    double Clarity,
    double EdgeBoost,
    double MediaUnderlay,
    double Scanlines,
    bool Invert,
    double? StartSec,
    double? DurationSec,
    double? TimestampSec,
    bool KeepAudio
);

/// <summary>
/// Multi-threaded native C# 3x3 Clarity + Remix + Dynamic Script + Katakana + Cyber + Flow + Braille exporter for MP4/PNG.
/// </summary>
public sealed class GlyphOfflineExporter
{
    private const int SubH = 3;
    private const int SubW = 3;
    private const int SubN = SubH * SubW;
    private const int AsciiCount = 95;
    private const int KataStart = 165;
    private const int KataCount = 56;
    private const int CyberStart = 221;
    private const int CyberCount = 32;

    private static readonly string CharList =
        new string(Enumerable.Range(32, 95).Select(i => (char)i).ToArray()) +
        "АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдеёжзийклмнопрстуфхцчшщъыьэюя" +
        "░▒▓█" +
        "ｱｲｳｴｵｶｷｸｹｺｻｼｽｾｿﾀﾁﾂﾃﾄﾅﾆﾇﾈﾉﾊﾋﾌﾍﾎﾏﾐﾑﾒﾓﾔﾕﾖﾗﾘﾙﾚﾛﾜﾝｦｧｨｩｪｫｬｭｮｯｰ" +
        "∆∇∑∏∫√∞≈≠≡≤≥±×÷•◦○●◎◇◆■□▲▼◄►┼╬╱╲";

    private static readonly string[] ColorWordsEn =
    {
        "RED     ", "CRIMSON ", "ORANGE  ", "GOLD    ", "YELLOW  ", "LIME    ",
        "GREEN   ", "MINT    ", "CYAN    ", "AZURE   ", "BLUE    ", "INDIGO  ",
        "VIOLET  ", "MAGENTA ", "PINK    ", "WHITE   ", "SILVER  ", "SHADOW  "
    };

    private static readonly string[] ColorWordsRu =
    {
        "КРАСНЫЙ ", "АЛЫЙ    ", "ОРАНЖ   ", "ЗОЛОТО  ", "ЖЁЛТЫЙ  ", "ЛАЙМ    ",
        "ЗЕЛЁНЫЙ ", "МЯТА    ", "ЦИАН    ", "ГОЛУБОЙ ", "СИНИЙ   ", "ИНДИГО  ",
        "ФИОЛЕТ  ", "ПУРПУР  ", "РОЗОВЫЙ ", "БЕЛЫЙ   ", "СЕРЫЙ   ", "ТЕНЬ    "
    };

    private static readonly string[] ContextScriptLines =
    {
        "ink = set_color(RED);  draw(r=255, sat=1.4);  emit(\"RED\");  paint(RED, alpha);  grade_red(uv);  ",
        "crimson = grade(CRIMSON);  fill(\"crimson\", 0.72);  shadow_red(rgb);  ink(CRIMSON);  tone_dark(); ",
        "warm = mix(RED, GOLD);  emit(ORANGE);  glow(ORANGE, 0.85);  set_ink(\"orange\");  ember(uv, t);  ",
        "amber = grade(GOLD);  spark(GOLD, 0.92);  set_ink(GOLD);  bloom(\"gold\", 1.2);  sun_ray(x, y);  ",
        "luma = boost(YELLOW);  flash(YELLOW);  beam(255, 224, 48);  ink(\"yellow\");  bright_key(0.95);  ",
        "neon = pulse(LIME);  matrix.emit(LIME);  glow(LIME, 0.90);  set_ink(\"lime\");  phosphor(uv);   ",
        "leaf = render(GREEN);  moss(GREEN, uv);  scan(0, 220, 88);  fill(GREEN);  bio_channel(g=230);  ",
        "cool = blend(MINT);  stream(MINT, t);  aura(MINT, 0.82);  ink(\"mint\");  vapor(x, y, dt);      ",
        "cyber = emit(CYAN);  laser(0, 240, 255);  glow(CYAN);  shader(CYAN, 0.95);  holo_scan(uv);     ",
        "sky = project(AZURE);  horizon(AZURE);  wave(AZURE, t);  fill(\"azure\");  atmosphere(y, 0.8);   ",
        "deep = grade(BLUE);  ocean(BLUE, uv);  set_color(BLUE);  ink(\"blue\");  cobalt_pass(b=255);     ",
        "night = shade(INDIGO);  depth(INDIGO);  void(INDIGO, z);  tone(\"indigo\");  midnight(0.45);     ",
        "synth = shift(VIOLET);  neon(VIOLET);  pulse(VIOLET);  ink(\"violet\");  ultraviolet(uv, t);    ",
        "hot = bloom(MAGENTA);  cyber(MAGENTA);  spark(255, 30, 175);  emit(MAGENTA);  synthwave(rgb);  ",
        "soft = tint(PINK);  petal(PINK, uv);  glow(PINK, 0.88);  set_ink(\"pink\");  pastel(r, g, b);  ",
        "peak = highlight(WHITE);  flash(255, 255, 255);  bloom(WHITE);  max_luma(1.0);  expose(uv);    ",
        "chrome = reflect(SILVER);  steel(SILVER);  edge(0.65);  tone(\"silver\");  specular(n, v);      ",
        "if (luma < BLACK_CUT) return 0;  dark = crush(SHADOW);  fade(0.18);  ink_low(rgb);  dim(0.2);  ",
        "if (motion > 0.12) redraw(cell);  delta = abs(curr - prev);  edge_detect(dx, dy);  track(uv);  ",
        "// SCENE_DELTA: warp(uv, v);  blur_fine(1.4);  sharpen(1.5);  contour_lock(x, y);  emit();     ",
        "vec3 df = curr - prev;  if (is_cut(df)) reset_glyphs();  sync_frame(t);  clarity_boost(0.8);   ",
        "contour(x, y, grad);  boost_edge(1.65);  emit_glyph(best_idx, rgb);  smooth_color(frame);      "
    };

    private static readonly int[] DensityDigits = { 17, 23, 18, 19, 21, 20, 22, 25, 16, 24 };
    private static readonly int[] FlowHighGlyphs = { 11, 10, 3, 5, 32 }; // + * # % @
    private static readonly int[] FrozenDenseGlyphs = { 24, 34, 50, 51, 36, 55, 45, 3, 5, 6, 32, 4, 25, 40, 43, 56 };
    private static readonly int[] FrozenFlowGlyphs = { 13, 29, 15, 60, 92, 94, 11, 3 };

    public static string? FindTool(string exeName)
    {
        var local = Path.Combine(AppContext.BaseDirectory, exeName);
        if (File.Exists(local)) return local;

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim(), exeName);
                if (File.Exists(candidate)) return candidate;
            }
            catch { }
        }
        return null;
    }

    public sealed record VideoMeta(int Width, int Height, double Fps, double Duration, bool HasAudio);

    public static VideoMeta ProbeVideo(string videoPath)
    {
        string ffprobe = FindTool("ffprobe.exe")
            ?? throw new FileNotFoundException("ffprobe.exe не найден в PATH. Установите FFmpeg (winget install Gyan.FFmpeg).");

        var psi = new ProcessStartInfo
        {
            FileName = ffprobe,
            Arguments = $"-v error -show_entries format=duration:stream=codec_type,width,height,avg_frame_rate,r_frame_rate -of json \"{videoPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Не удалось запустить ffprobe.");
        string stdout = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();

        using var doc = JsonDocument.Parse(stdout);
        int w = 1920, h = 1080;
        double fps = 24.0;
        bool hasAudio = false;
        bool foundVideo = false;

        if (doc.RootElement.TryGetProperty("streams", out var streams))
        {
            foreach (var s in streams.EnumerateArray())
            {
                string? ct = s.TryGetProperty("codec_type", out var ctEl) ? ctEl.GetString() : null;
                if (ct == "video" && !foundVideo)
                {
                    foundVideo = true;
                    w = s.GetProperty("width").GetInt32();
                    h = s.GetProperty("height").GetInt32();
                    string? fpsStr = s.TryGetProperty("avg_frame_rate", out var af) ? af.GetString() : null;
                    if (string.IsNullOrWhiteSpace(fpsStr) || fpsStr == "0/0")
                        fpsStr = s.TryGetProperty("r_frame_rate", out var rf) ? rf.GetString() : "24/1";
                    fps = ParseFraction(fpsStr);
                }
                else if (ct == "audio") hasAudio = true;
            }
        }

        double duration = 0;
        if (doc.RootElement.TryGetProperty("format", out var fmt) &&
            fmt.TryGetProperty("duration", out var dEl) &&
            double.TryParse(dEl.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var dVal))
        {
            duration = dVal;
        }

        return new VideoMeta(w, h, fps, duration, hasAudio);
    }

    private static double ParseFraction(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return 24.0;
        if (s.Contains('/'))
        {
            var p = s.Split('/');
            if (double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var n) &&
                double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d > 0)
            {
                double val = n / d;
                return (val > 0.5 && val <= 240) ? val : 24.0;
            }
        }
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0.5 ? v : 24.0;
    }

    public static (int W, int H) ResolvePreset(string preset, VideoMeta meta) =>
        preset.Trim().ToLowerInvariant() switch
        {
            "pc" => (1920, 1080),
            "pc-2k" => (2560, 1440),
            "pc-4k" => (3840, 2160),
            "phone" => (1080, 1920),
            "phone-qhd" => (1440, 2560),
            "square" => (1080, 1080),
            "source" => (Math.Max(16, meta.Width - (meta.Width % 2)), Math.Max(16, meta.Height - (meta.Height % 2))),
            _ => (1920, 1080)
        };

    private sealed class GlyphAtlas
    {
        public int CellW { get; }
        public int CellH { get; }
        public byte[][] Masks { get; }
        public float[] Vecs { get; }
        public float[] Norm2 { get; }
        private readonly Dictionary<char, int> _charMap = new();

        public int IndexOf(char ch)
        {
            if (_charMap.TryGetValue(ch, out int idx)) return idx;
            if (_charMap.TryGetValue(char.ToUpperInvariant(ch), out int uIdx)) return uIdx;
            return 0;
        }

        public GlyphAtlas(int fontSize, string fontFamily, bool bold)
        {
            var style = bold ? FontStyle.Bold : FontStyle.Regular;
            string fam = string.IsNullOrWhiteSpace(fontFamily) ? "Consolas" : fontFamily;
            using var mainFont = new Font(fam, Math.Max(6, fontSize), style, GraphicsUnit.Pixel);
            using var jpFont = new Font("MS Gothic", Math.Max(6, (int)Math.Round(fontSize * 0.94)), style, GraphicsUnit.Pixel);

            CellW = Math.Max(4, (int)Math.Round(fontSize * 0.60));
            CellH = Math.Max(6, (int)Math.Round(fontSize * 1.15));

            int total = CharList.Length;
            Masks = new byte[total][];
            Vecs = new float[AsciiCount * SubN];
            Norm2 = new float[AsciiCount];

            for (int i = 0; i < total; i++)
            {
                char ch = CharList[i];
                _charMap[ch] = i;

                using var bmp = new Bitmap(CellW, CellH, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Black);
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    using var sf = new StringFormat(StringFormat.GenericTypographic)
                    {
                        Alignment = StringAlignment.Center,
                        LineAlignment = StringAlignment.Center,
                        FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip
                    };
                    g.DrawString(ch.ToString(), i >= KataStart ? jpFont : mainFont, Brushes.White, new RectangleF(0, 0, CellW, CellH), sf);
                }

                var mask = new byte[CellW * CellH];
                var data = bmp.LockBits(new Rectangle(0, 0, CellW, CellH), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    int stride = data.Stride;
                    byte[] raw = new byte[stride * CellH];
                    Marshal.Copy(data.Scan0, raw, 0, raw.Length);
                    for (int y = 0; y < CellH; y++)
                    {
                        int rowOff = y * stride;
                        int mOff = y * CellW;
                        for (int x = 0; x < CellW; x++)
                            mask[mOff + x] = raw[rowOff + x * 4 + 2];
                    }
                }
                finally
                {
                    bmp.UnlockBits(data);
                }
                Masks[i] = mask;
            }

            int yMin = CellH, yMax = 0;
            foreach (char refCh in "B8RMW#")
            {
                byte[] m = Masks[IndexOf(refCh)];
                for (int y = 0; y < CellH; y++)
                {
                    for (int x = 0; x < CellW; x++)
                    {
                        if (m[y * CellW + x] > 32)
                        {
                            if (y < yMin) yMin = y;
                            if (y + 1 > yMax) yMax = y + 1;
                        }
                    }
                }
            }
            int bodyY0 = yMin < yMax ? Math.Max(0, yMin - 1) : 0;
            int bodyY1 = yMin < yMax ? Math.Min(CellH, yMax + 1) : CellH;

            int[] yEdges = { bodyY0, bodyY0 + (bodyY1 - bodyY0) / 3, bodyY0 + 2 * (bodyY1 - bodyY0) / 3, bodyY1 };
            int[] xEdges = { 0, Math.Max(1, CellW / 3), Math.Max(2, 2 * CellW / 3), CellW };

            var allSamples = new List<float>(AsciiCount * SubN);
            for (int i = 0; i < AsciiCount; i++)
            {
                byte[] m = Masks[i];
                int k = 0;
                for (int sy = 0; sy < SubH; sy++)
                {
                    for (int sx = 0; sx < SubW; sx++)
                    {
                        double sum = 0;
                        int cnt = 0;
                        for (int y = yEdges[sy]; y < yEdges[sy + 1]; y++)
                        {
                            int row = y * CellW;
                            for (int x = xEdges[sx]; x < xEdges[sx + 1]; x++)
                            {
                                sum += m[row + x] * (1.0 / 255.0);
                                cnt++;
                            }
                        }
                        float val = cnt > 0 ? (float)(sum / cnt) : 0f;
                        Vecs[i * SubN + k] = val;
                        allSamples.Add(val);
                        k++;
                    }
                }
            }

            allSamples.Sort();
            float maxInk = allSamples.Count > 0 ? allSamples[(int)(allSamples.Count * 0.92)] : 1f;
            if (maxInk < 1e-4f) maxInk = 1f;

            for (int i = 0; i < AsciiCount; i++)
            {
                float n2 = 0f;
                for (int k = 0; k < SubN; k++)
                {
                    float v = i == 0 ? 0f : Math.Clamp(Vecs[i * SubN + k] / maxInk, 0f, 1f);
                    Vecs[i * SubN + k] = v;
                    n2 += v * v;
                }
                Norm2[i] = n2;
            }
        }
    }

    private static float ChromaLuma(float r, float g, float b)
    {
        float rec = 0.2126f * r + 0.7152f * g + 0.0722f * b;
        float mx = MathF.Max(r, MathF.Max(g, b));
        return 0.72f * mx + 0.28f * rec;
    }

    private static int ClassifyColorBucket(float r, float g, float b)
    {
        float mx = MathF.Max(r, MathF.Max(g, b));
        float mn = MathF.Min(r, MathF.Min(g, b));
        float d = mx - mn;
        float sat = mx > 1e-4f ? d / mx : 0f;
        if (sat < 0.16f)
        {
            if (mx > 0.72f) return 15;
            if (mx > 0.34f) return 16;
            return 17;
        }
        float h = 0f;
        if (d > 1e-5f)
        {
            if (mx == r) h = ((g - b) / d) % 6f;
            else if (mx == g) h = (b - r) / d + 2f;
            else h = (r - g) / d + 4f;
            h *= 60f;
            if (h < 0f) h += 360f;
        }
        if (h < 14f || h >= 346f) return mx < 0.55f ? 1 : 0;
        if (h < 34f) return 2;
        if (h < 50f) return 3;
        if (h < 68f) return 4;
        if (h < 96f) return 5;
        if (h < 148f) return 6;
        if (h < 172f) return 7;
        if (h < 196f) return 8;
        if (h < 220f) return 9;
        if (h < 252f) return 10;
        if (h < 274f) return 11;
        if (h < 296f) return 12;
        if (h < 322f) return 13;
        return 14;
    }

    private static int HexNibbleToGlyph(int n) => n < 10 ? (16 + n) : (33 + (n - 10));

    private static string ResolveRemixMode(int mask, int slotW, int col, int row, int hDrift, int vDrift, float edgeSpread, bool isFrozen)
    {
        if (mask <= 0) return "shape";
        if (!isFrozen && (mask & 1) != 0 && edgeSpread > 0.30f) return "shape";

        Span<int> enabled = stackalloc int[11];
        int count = 0;
        for (int b = 0; b < 11; b++)
            if ((mask & (1 << b)) != 0) enabled[count++] = b;

        if (count == 0) return "shape";
        int sw = Math.Max(4, slotW);
        int stagger = (row * 3) % sw;
        int slotX = (col + stagger + hDrift) / sw;
        uint hash = (uint)(slotX * 374761393 + (row + vDrift) * 668265263);
        hash = (hash ^ (hash >> 13)) * 1274126177u;
        int pick = enabled[(int)(hash % (uint)count)];
        return pick switch
        {
            1 => "hex_color",
            2 => "color_names",
            3 => "color_names_ru",
            4 => "code_script",
            5 => "custom_text",
            6 => "digits",
            7 => "binary",
            8 => "katakana",
            9 => "cyber",
            10 => "flow",
            _ => "shape"
        };
    }

    private static void GradePixel(
        float r, float g, float b,
        string theme, float blackCut, float brightness, float gamma, float sat, float contrast, bool invert,
        out float or, out float og, out float ob)
    {
        if (invert) { r = 1f - r; g = 1f - g; b = 1f - b; }
        r = Math.Clamp(r * brightness, 0f, 1f);
        g = Math.Clamp(g * brightness, 0f, 1f);
        b = Math.Clamp(b * brightness, 0f, 1f);

        float lumaRec = 0.2126f * r + 0.7152f * g + 0.0722f * b;
        float maxRgb = MathF.Max(r, MathF.Max(g, b));
        float luma = 0.72f * maxRgb + 0.28f * lumaRec;

        float bc = blackCut, s = sat, c = contrast;
        if (theme == "vivid") { s = MathF.Max(s, 1.38f); c = MathF.Max(c, 1.15f); }
        else if (theme == "poster") { bc = MathF.Max(bc, 0.11f); s = MathF.Max(s, 1.58f); c = MathF.Max(c, 1.26f); }

        if (bc > 0f)
        {
            float scaled = Math.Clamp((luma - bc) / MathF.Max(1e-5f, 1f - bc), 0f, 1f);
            float fac = luma > 1e-5f ? scaled / luma : 0f;
            r *= fac; g *= fac; b *= fac;
            luma = scaled;
        }
        if (luma <= 1e-4f) { or = og = ob = 0f; return; }

        if (gamma != 1f)
        {
            r = MathF.Pow(Math.Clamp(r, 0f, 1f), gamma);
            g = MathF.Pow(Math.Clamp(g, 0f, 1f), gamma);
            b = MathF.Pow(Math.Clamp(b, 0f, 1f), gamma);
        }
        if (c != 1f)
        {
            r = Math.Clamp((r - 0.5f) * c + 0.5f, 0f, 1f);
            g = Math.Clamp((g - 0.5f) * c + 0.5f, 0f, 1f);
            b = Math.Clamp((b - 0.5f) * c + 0.5f, 0f, 1f);
        }

        lumaRec = 0.2126f * r + 0.7152f * g + 0.0722f * b;
        maxRgb = MathF.Max(r, MathF.Max(g, b));
        luma = 0.72f * maxRgb + 0.28f * lumaRec;

        if (theme is "natural" or "vivid" or "poster")
        {
            if (s != 1f)
            {
                r = lumaRec + (r - lumaRec) * s;
                g = lumaRec + (g - lumaRec) * s;
                b = lumaRec + (b - lumaRec) * s;
            }
            if (theme == "poster")
            {
                float mc = MathF.Max(r, MathF.Max(g, b));
                if (mc > 0.25f)
                {
                    float boost = Math.Clamp(0.96f / MathF.Max(mc, 0.35f), 1.0f, 1.18f);
                    r *= boost; g *= boost; b *= boost;
                }
            }
            or = Math.Clamp(r, 0f, 1f); og = Math.Clamp(g, 0f, 1f); ob = Math.Clamp(b, 0f, 1f);
            return;
        }
        if (theme == "matrix") { or = Math.Clamp(MathF.Pow(luma, 2.6f) * 0.72f, 0f, 1f); og = Math.Clamp(MathF.Pow(luma, 0.80f) * 1.05f, 0f, 1f); ob = Math.Clamp(MathF.Pow(luma, 2.4f) * 0.55f, 0f, 1f); return; }
        if (theme == "amber") { or = Math.Clamp(MathF.Pow(luma, 0.78f) * 1.08f, 0f, 1f); og = Math.Clamp(MathF.Pow(luma, 1.15f) * 0.76f, 0f, 1f); ob = Math.Clamp(MathF.Pow(luma, 2.5f) * 0.20f, 0f, 1f); return; }
        if (theme == "mono") { float v = Math.Clamp(MathF.Pow(luma, 0.92f), 0f, 1f); or = og = ob = v; return; }
        if (theme == "crimson") { or = Math.Clamp(MathF.Pow(luma, 0.72f) * 1.12f, 0f, 1f); og = Math.Clamp(MathF.Pow(luma, 2.8f) * 0.90f, 0f, 1f); ob = Math.Clamp(MathF.Pow(luma, 2.6f) * 0.92f, 0f, 1f); return; }
        if (theme == "cyberpunk")
        {
            float warmth = Math.Clamp((r - b) * 0.8f + 0.5f, 0f, 1f);
            float cr = 0.05f * (1f - warmth) + 1.00f * warmth;
            float cg = 0.95f * (1f - warmth) + 0.12f * warmth;
            float cb = 1.00f * (1f - warmth) + 0.68f * warmth;
            float gl = MathF.Pow(luma, 0.85f);
            float hi = MathF.Pow(luma, 3.0f) * 0.45f;
            or = Math.Clamp(cr * gl + hi, 0f, 1f); og = Math.Clamp(cg * gl + hi, 0f, 1f); ob = Math.Clamp(cb * gl + hi, 0f, 1f);
            return;
        }
        or = Math.Clamp(r, 0f, 1f); og = Math.Clamp(g, 0f, 1f); ob = Math.Clamp(b, 0f, 1f);
    }

    private static string BuildFfmpegVf(int gridW, int gridH, int subW, int subH, string fit)
    {
        if (string.Equals(fit, "contain", StringComparison.OrdinalIgnoreCase))
        {
            return $"scale={gridW}:{gridH}:force_original_aspect_ratio=decrease:flags=area," +
                   $"pad={gridW}:{gridH}:(ow-iw)/2:(oh-ih)/2:black," +
                   $"scale={subW}:{subH}:flags=area";
        }
        return $"scale={gridW}:{gridH}:force_original_aspect_ratio=increase:flags=area," +
               $"crop={gridW}:{gridH}," +
               $"scale={subW}:{subH}:flags=area";
    }

    public static void Export(
        ExportRequest req,
        Action<int, int>? progressCb,
        CancellationToken ct)
    {
        string ffmpeg = FindTool("ffmpeg.exe")
            ?? throw new FileNotFoundException("ffmpeg.exe не найден в PATH. Установите FFmpeg (winget install Gyan.FFmpeg).");

        var meta = ProbeVideo(req.VideoPath);
        var (outW, outH) = ResolvePreset(req.Preset, meta);
        var atlas = new GlyphAtlas(req.FontSize, req.FontFamily, req.FontBold);

        int cols = Math.Max(8, outW / atlas.CellW);
        int rows = Math.Max(4, outH / atlas.CellH);
        int gridW = cols * atlas.CellW;
        int gridH = rows * atlas.CellH;
        int padX = (outW - gridW) / 2;
        int padY = (outH - gridH) / 2;
        int subW = cols * SubW;
        int subH = rows * SubH;

        string vf = BuildFfmpegVf(gridW, gridH, subW, subH, req.Fit);
        string theme = (req.Theme ?? "natural").ToLowerInvariant();
        string textMode = (req.TextMode ?? "shape").ToLowerInvariant();
        string textAnim = (req.TextAnim ?? "live_type").ToLowerInvariant();
        int remixMask = req.RemixMask > 0 ? req.RemixMask : 23;
        int slotSize = Math.Clamp(req.RemixSlotSize, 4, 24);
        bool isMosaic = textMode == "mosaic";
        bool isBraille = textMode == "braille";
        float cellBgAmt = isMosaic ? MathF.Max((float)req.CellBg, 0.36f) : (float)Math.Clamp(req.CellBg, 0.0, 0.65);
        float mediaUnderlay = (float)Math.Clamp(req.MediaUnderlay, 0.0, 0.85);

        float blackCut = (float)req.BlackCut;
        float brightness = (float)Math.Clamp(req.Brightness, 0.4, 2.0);
        float gamma = (float)Math.Clamp(req.Gamma, 0.4, 2.0);
        float sat = (float)req.Saturation;
        float contrast = (float)req.Contrast;
        float clarity = (float)Math.Clamp(req.Clarity, 0.0, 1.6);
        float edgeBoost = (float)req.EdgeBoost;
        float scanlines = (float)Math.Clamp(req.Scanlines, 0.0, 1.0);
        float animSpeed = (float)Math.Clamp(req.AnimSpeed, 0.1, 4.0);

        string rawCustom = string.IsNullOrWhiteSpace(req.CustomText)
            ? "shadow light pulse matrix cyber flow neon drift"
            : req.CustomText.Trim();
        string[] customLines = rawCustom.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim() + "   ").ToArray();
        if (customLines.Length == 0) customLines = new[] { rawCustom + "   " };

        var rng = new Random(42);
        var jitter = new float[rows * cols * SubN];
        for (int i = 0; i < jitter.Length; i++)
            jitter[i] = (float)((rng.NextDouble() * 2.0 - 1.0) * 0.042);

        var outCanvas = new byte[outW * outH * 3];
        var subBuf = new byte[subW * subH * 3];
        float[]? prevGraded = null;
        float[]? prevVecs = null;
        int[]? prevIdx = null;
        var currGraded = new float[subW * subH * 3];
        var currLuma = new float[subW * subH];
        var currVecs = new float[rows * cols * SubN];
        var currIdx = new int[rows * cols];

        void RenderFrameIntoCanvas(int frameNumber)
        {
            float tSec = (float)(frameNumber / Math.Max(1.0, meta.Fps)) * animSpeed;

            int totalSubPix = subW * subH;
            double diffSum = 0;
            for (int p = 0; p < totalSubPix; p++)
            {
                int off = p * 3;
                GradePixel(
                    subBuf[off] * (1f / 255f), subBuf[off + 1] * (1f / 255f), subBuf[off + 2] * (1f / 255f),
                    theme, blackCut, brightness, gamma, sat, contrast, req.Invert,
                    out float gr, out float gg, out float gb);
                currGraded[off] = gr; currGraded[off + 1] = gg; currGraded[off + 2] = gb;
                currLuma[p] = ChromaLuma(gr, gg, gb);
                if (prevGraded != null)
                    diffSum += Math.Abs(gr - prevGraded[off]) + Math.Abs(gg - prevGraded[off + 1]) + Math.Abs(gb - prevGraded[off + 2]);
            }

            bool isCut = prevGraded == null || (diffSum / (totalSubPix * 3.0)) > 0.11;
            if (isCut) { prevVecs = null; prevIdx = null; }
            prevGraded ??= new float[currGraded.Length];
            Buffer.BlockCopy(currGraded, 0, prevGraded, 0, currGraded.Length * sizeof(float));

            Array.Clear(outCanvas, 0, outCanvas.Length);
            int cellW = atlas.CellW, cellH = atlas.CellH;
            float[] gVecs = atlas.Vecs, gNorm2 = atlas.Norm2;
            byte[][] gMasks = atlas.Masks;

            Parallel.For(0, rows, r =>
            {
                Span<float> subL = stackalloc float[SubN];
                Span<float> vec = stackalloc float[SubN];
                Span<float> sr = stackalloc float[SubN];
                Span<float> sg = stackalloc float[SubN];
                Span<float> sb = stackalloc float[SubN];

                for (int c = 0; c < cols; c++)
                {
                    int cellId = r * cols + c;
                    float fineBlur = 0f, wideBlur = 0f;
                    if (clarity > 0.01f)
                    {
                        int cy = r * SubH + 1, cx = c * SubW + 1;
                        fineBlur = 0.25f * (
                            currLuma[cy * subW + Math.Max(0, cx - 2)] + currLuma[cy * subW + Math.Min(subW - 1, cx + 2)] +
                            currLuma[Math.Max(0, cy - 2) * subW + cx] + currLuma[Math.Min(subH - 1, cy + 2) * subW + cx]);
                        wideBlur = 0.25f * (
                            currLuma[cy * subW + Math.Max(0, cx - 10)] + currLuma[cy * subW + Math.Min(subW - 1, cx + 10)] +
                            currLuma[Math.Max(0, cy - 10) * subW + cx] + currLuma[Math.Min(subH - 1, cy + 10) * subW + cx]);
                    }

                    float maxL = 0f, minL = 1f;
                    int k = 0;
                    for (int sy = 0; sy < SubH; sy++)
                    {
                        int py = r * SubH + sy;
                        for (int sx = 0; sx < SubW; sx++)
                        {
                            int px = c * SubW + sx;
                            int pIdx = py * subW + px;
                            int off = pIdx * 3;
                            sr[k] = currGraded[off]; sg[k] = currGraded[off + 1]; sb[k] = currGraded[off + 2];
                            float lum = currLuma[pIdx];
                            if (clarity > 0.01f && lum > 0.01f)
                                lum = Math.Clamp(lum + (lum - fineBlur) * (0.95f * clarity) + (lum - wideBlur) * (0.30f * clarity), 0f, 1f);
                            subL[k] = lum;
                            if (lum > maxL) maxL = lum;
                            if (lum < minL) minL = lum;
                            k++;
                        }
                    }

                    if (maxL < 0.015f) { currIdx[cellId] = 0; continue; }

                    float wSum = 0f, cr = 0f, cg = 0f, cb = 0f;
                    for (int i = 0; i < SubN; i++)
                    {
                        float w = subL[i] * subL[i] + 1e-4f;
                        wSum += w; cr += sr[i] * w; cg += sg[i] * w; cb += sb[i] * w;
                    }
                    float cellR = Math.Clamp(cr / wSum, 0f, 1f);
                    float cellG = Math.Clamp(cg / wSum, 0f, 1f);
                    float cellB = Math.Clamp(cb / wSum, 0f, 1f);

                    int hDrift = textAnim == "scroll" ? (int)(tSec * 6f) : textAnim == "live_type" ? (int)(tSec * 2.2f + r) : 0;
                    int vDrift = textAnim == "rain" ? -(int)(tSec * 8f * (0.7f + ((c * 17) % 10) * 0.08f)) : 0;

                    int baseY = padY + r * cellH;
                    int baseX = padX + c * cellW;
                    float inkScale = 1f + cellBgAmt * 0.45f + mediaUnderlay * 0.55f;
                    int inkR = (int)Math.Clamp((cellR * inkScale + mediaUnderlay * 0.06f) * 255f, 0f, 255f);
                    int inkG = (int)Math.Clamp((cellG * inkScale + mediaUnderlay * 0.06f) * 255f, 0f, 255f);
                    int inkB = (int)Math.Clamp((cellB * inkScale + mediaUnderlay * 0.06f) * 255f, 0f, 255f);
                    float effBg = MathF.Max(cellBgAmt, mediaUnderlay);
                    int bgR = (int)Math.Clamp(cellR * effBg * 255f, 0f, 255f);
                    int bgG = (int)Math.Clamp(cellG * effBg * 255f, 0f, 255f);
                    int bgB = (int)Math.Clamp(cellB * effBg * 255f, 0f, 255f);

                    if (isBraille)
                    {
                        bool frozenB = textAnim == "frozen";
                        for (int my = 0; my < cellH; my++)
                        {
                            int dstRow = ((baseY + my) * outW + baseX) * 3;
                            int by = Math.Min(2, (my * 3) / cellH);
                            for (int mx = 0; mx < cellW; mx++)
                            {
                                int bx = Math.Min(2, (mx * 3) / cellW);
                                float fx = ((mx + 0.5f) * 2f / cellW) % 1f - 0.5f;
                                float fy = ((my + 0.5f) * 3f / cellH) % 1f - 0.5f;
                                bool dotOn = (frozenB || subL[by * 3 + bx] > 0.16f) && (fx * fx + fy * fy) < 0.13f;
                                int dst = dstRow + mx * 3;
                                outCanvas[dst] = (byte)(dotOn ? inkR : bgR);
                                outCanvas[dst + 1] = (byte)(dotOn ? inkG : bgG);
                                outCanvas[dst + 2] = (byte)(dotOn ? inkB : bgB);
                            }
                        }
                        continue;
                    }

                    bool isFrozen = textAnim == "frozen";
                    string activeMode = textMode == "remix"
                        ? ResolveRemixMode(remixMask, slotSize, c, r, hDrift, vDrift, maxL - minL, isFrozen)
                        : textMode;

                    int bestGlyph = 0;

                    if (activeMode is "color_names" or "color_names_ru" or "hex_color")
                    {
                        int stagger = (r * 3) % 8;
                        int shifted = c + stagger + hDrift;
                        int pos = ((shifted % 8) + 8) % 8;

                        if (isFrozen)
                        {
                            int slotX = shifted / 8;
                            uint fh = (uint)(slotX * 374761393 + r * 668265263);
                            fh = (fh ^ (fh >> 13)) * 1274126177u;
                            if (activeMode == "hex_color")
                            {
                                int r8 = (int)(fh & 255);
                                int g8 = (int)((fh >> 8) & 255);
                                int b8 = (int)((fh >> 16) & 255);
                                bestGlyph = pos switch
                                {
                                    0 => 3,
                                    1 => HexNibbleToGlyph(r8 >> 4),
                                    2 => HexNibbleToGlyph(r8 & 15),
                                    3 => HexNibbleToGlyph(g8 >> 4),
                                    4 => HexNibbleToGlyph(g8 & 15),
                                    5 => HexNibbleToGlyph(b8 >> 4),
                                    6 => HexNibbleToGlyph(b8 & 15),
                                    _ => 0
                                };
                            }
                            else
                            {
                                int bucket = (int)(fh % 18u);
                                string word = activeMode == "color_names_ru" ? ColorWordsRu[bucket] : ColorWordsEn[bucket];
                                bestGlyph = atlas.IndexOf(word[pos]);
                            }
                        }
                        else
                        {
                            int slotCenterCol = Math.Clamp((shifted / 8) * 8 + 4 - stagger - hDrift, 0, cols - 1);
                            int refOff = ((r * SubH + 1) * subW + slotCenterCol * SubW + 1) * 3;
                            float rr = currGraded[refOff], rg = currGraded[refOff + 1], rb = currGraded[refOff + 2];
                            if (MathF.Max(rr, MathF.Max(rg, rb)) <= 0.08f) { rr = cellR; rg = cellG; rb = cellB; }

                            if (activeMode == "hex_color")
                            {
                                int r8 = (int)Math.Clamp(MathF.Round(rr * 255f), 0f, 255f);
                                int g8 = (int)Math.Clamp(MathF.Round(rg * 255f), 0f, 255f);
                                int b8 = (int)Math.Clamp(MathF.Round(rb * 255f), 0f, 255f);
                                bestGlyph = pos switch
                                {
                                    0 => 3,
                                    1 => HexNibbleToGlyph(r8 >> 4),
                                    2 => HexNibbleToGlyph(r8 & 15),
                                    3 => HexNibbleToGlyph(g8 >> 4),
                                    4 => HexNibbleToGlyph(g8 & 15),
                                    5 => HexNibbleToGlyph(b8 >> 4),
                                    6 => HexNibbleToGlyph(b8 & 15),
                                    _ => 0
                                };
                            }
                            else
                            {
                                int bucket = ClassifyColorBucket(rr, rg, rb);
                                string word = activeMode == "color_names_ru" ? ColorWordsRu[bucket] : ColorWordsEn[bucket];
                                bestGlyph = atlas.IndexOf(word[pos]);
                            }
                        }
                    }
                    else if (activeMode == "code_script")
                    {
                        int bucket = isFrozen ? (r % 22) : ((maxL - minL) > 0.55f ? (18 + (r % 4)) : ClassifyColorBucket(cellR, cellG, cellB));
                        string line = ContextScriptLines[bucket];
                        int idx = ((c + hDrift + r * 5) % line.Length + line.Length) % line.Length;
                        bestGlyph = atlas.IndexOf(line[idx]);
                    }
                    else if (activeMode == "custom_text")
                    {
                        string line = customLines[((r + vDrift) % customLines.Length + customLines.Length) % customLines.Length];
                        int idx = ((c + hDrift + r * 7) % line.Length + line.Length) % line.Length;
                        bestGlyph = atlas.IndexOf(line[idx]);
                    }
                    else if (activeMode == "digits")
                    {
                        if (isFrozen)
                        {
                            uint fh = (uint)(c * 374761393 + r * 668265263);
                            fh = (fh ^ (fh >> 13)) * 1274126177u;
                            bestGlyph = DensityDigits[(int)(fh % 10u)];
                        }
                        else
                        {
                            float j = jitter[cellId * SubN] * 2.5f;
                            bestGlyph = DensityDigits[Math.Clamp((int)MathF.Floor((maxL + j) * 10f), 0, 9)];
                        }
                    }
                    else if (activeMode == "binary")
                    {
                        if (isFrozen)
                        {
                            uint fh = (uint)(c * 374761393 + r * 668265263);
                            bestGlyph = ((fh ^ (fh >> 13)) & 1) == 0 ? 16 : 17;
                        }
                        else
                        {
                            float h = (jitter[cellId * SubN] + 0.042f) / 0.084f;
                            bestGlyph = (maxL * 0.7f + h * 0.55f) > 0.55f ? 16 : 17;
                        }
                    }
                    else if (activeMode == "katakana")
                    {
                        uint h = (uint)((c + hDrift) * 374761393 + (r + vDrift) * 668265263 + (textAnim == "live_type" ? (int)(tSec * 3f) * 19 : 0));
                        h = (h ^ (h >> 13)) * 1274126177u;
                        bestGlyph = KataStart + (int)(h % (uint)KataCount);
                    }
                    else if (activeMode == "cyber")
                    {
                        uint h = (uint)((c + hDrift) * 2654435761u + (r + vDrift) * 2246822519u);
                        bestGlyph = CyberStart + (int)(h % (uint)CyberCount);
                    }
                    else if (activeMode == "flow")
                    {
                        if (isFrozen)
                        {
                            uint fh = (uint)((c / 3) * 374761393 + r * 668265263);
                            fh = (fh ^ (fh >> 13)) * 1274126177u;
                            bestGlyph = FrozenFlowGlyphs[(int)(fh % (uint)FrozenFlowGlyphs.Length)];
                        }
                        else
                        {
                            float gx = (subL[2] + 2f * subL[5] + subL[8]) - (subL[0] + 2f * subL[3] + subL[6]);
                            float gy = (subL[6] + 2f * subL[7] + subL[8]) - (subL[0] + 2f * subL[1] + subL[2]);
                            float gMag = MathF.Sqrt(gx * gx + gy * gy);
                            float avgL = (subL[0] + subL[1] + subL[2] + subL[3] + subL[4] + subL[5] + subL[6] + subL[7] + subL[8]) / 9f;
                            float n = (jitter[cellId * SubN] + 0.042f) / 0.084f;
                            float flowW = textAnim != "static" ? MathF.Sin(r * 0.35f - tSec * 2.4f + MathF.Sin(c * 0.14f) * 2f) : 0f;
                            if (avgL < 0.13f && gMag < 0.20f)
                                bestGlyph = n > 0.45f ? 26 : 14;
                            else if (avgL > 0.76f && gMag < 0.35f)
                                bestGlyph = FlowHighGlyphs[Math.Clamp((int)MathF.Floor((avgL - 0.72f) * 16f + n * 1.4f), 0, 4)];
                            else if (gMag > 0.18f)
                            {
                                float ang = ((MathF.Atan2(gx, -gy) * (180f / MathF.PI)) % 180f + 180f) % 180f;
                                if (ang < 22.5f || ang >= 157.5f) bestGlyph = flowW > 0.55f ? 94 : (avgL > 0.48f ? 29 : 13);
                                else if (ang < 67.5f) bestGlyph = 60;
                                else if (ang < 112.5f) bestGlyph = 92;
                                else bestGlyph = 15;
                            }
                            else
                            {
                                bestGlyph = avgL > 0.52f ? 11 : (avgL > 0.34f ? (flowW > 0.45f ? 94 : 13) : (n > 0.5f ? 26 : 13));
                            }
                        }
                    }
                    else if (isFrozen)
                    {
                        uint fh = (uint)(c * 374761393 + r * 668265263);
                        fh = (fh ^ (fh >> 13)) * 1274126177u;
                        bestGlyph = FrozenDenseGlyphs[(int)(fh % (uint)FrozenDenseGlyphs.Length)];
                    }
                    else
                    {
                        float safeMax = MathF.Max(maxL, 1e-5f);
                        for (int i = 0; i < SubN; i++)
                        {
                            float v = edgeBoost > 1f ? MathF.Pow(subL[i] / safeMax, edgeBoost) * maxL : subL[i];
                            if (prevVecs != null) v = 0.78f * v + 0.22f * prevVecs[cellId * SubN + i];
                            currVecs[cellId * SubN + i] = v;
                            vec[i] = maxL > 0.06f ? Math.Clamp(v + jitter[cellId * SubN + i], 0f, 1f) : v;
                        }

                        float xNorm2 = 0f;
                        for (int i = 0; i < SubN; i++) xNorm2 += vec[i] * vec[i];

                        float bestD2 = float.MaxValue, prevD2 = float.MaxValue;
                        int prevG = prevIdx != null && prevIdx[cellId] < AsciiCount ? prevIdx[cellId] : -1;

                        for (int g = 0; g < AsciiCount; g++)
                        {
                            int go = g * SubN;
                            float dot =
                                vec[0] * gVecs[go] + vec[1] * gVecs[go + 1] + vec[2] * gVecs[go + 2] +
                                vec[3] * gVecs[go + 3] + vec[4] * gVecs[go + 4] + vec[5] * gVecs[go + 5] +
                                vec[6] * gVecs[go + 6] + vec[7] * gVecs[go + 7] + vec[8] * gVecs[go + 8];
                            float d2 = xNorm2 + gNorm2[g] - 2f * dot;
                            if (d2 < bestD2) { bestD2 = d2; bestGlyph = g; }
                            if (g == prevG) prevD2 = d2;
                        }

                        if (prevG >= 0 && (prevD2 - bestD2) < 0.055f) bestGlyph = prevG;
                    }

                    currIdx[cellId] = bestGlyph;
                    byte[] mask = gMasks[bestGlyph];
                    for (int my = 0; my < cellH; my++)
                    {
                        int absY = baseY + my;
                        int dstRow = (absY * outW + baseX) * 3;
                        int mRow = my * cellW;
                        bool borderY = isMosaic && (my == 0 || my == cellH - 1);
                        float scanMul = (scanlines > 0.01f && (absY & 1) == 1) ? (1f - scanlines * 0.42f) : 1f;
                        for (int mx = 0; mx < cellW; mx++)
                        {
                            int a = mask[mRow + mx];
                            int invA = 255 - a;
                            bool border = borderY || (isMosaic && (mx == 0 || mx == cellW - 1));
                            int br = border ? 0 : bgR, bg = border ? 0 : bgG, bb = border ? 0 : bgB;
                            int dst = dstRow + mx * 3;
                            int rrOut = (a * inkR + invA * br) >> 8;
                            int ggOut = (a * inkG + invA * bg) >> 8;
                            int bbOut = (a * inkB + invA * bb) >> 8;
                            outCanvas[dst] = (byte)(rrOut * scanMul);
                            outCanvas[dst + 1] = (byte)(ggOut * scanMul);
                            outCanvas[dst + 2] = (byte)(bbOut * scanMul);
                        }
                    }
                }
            });

            prevVecs ??= new float[currVecs.Length];
            prevIdx ??= new int[currIdx.Length];
            Buffer.BlockCopy(currVecs, 0, prevVecs, 0, currVecs.Length * sizeof(float));
            Buffer.BlockCopy(currIdx, 0, prevIdx, 0, currIdx.Length * sizeof(int));
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(req.OutputPath))!);
        bool isImage = LocalVideoServer.IsImageFile(req.VideoPath);

        if (string.Equals(req.Mode, "png", StringComparison.OrdinalIgnoreCase))
        {
            double ts = req.TimestampSec ?? (meta.Duration * 0.30);
            string ssImgArg = isImage ? "" : $"-ss {ts.ToString("0.000", CultureInfo.InvariantCulture)} ";
            var decPsi = new ProcessStartInfo
            {
                FileName = ffmpeg,
                Arguments = $"-v error {ssImgArg}-i \"{req.VideoPath}\" -frames:v 1 -vf \"{vf}\" -f rawvideo -pix_fmt rgb24 -",
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            using var dec = Process.Start(decPsi) ?? throw new InvalidOperationException("Не удалось запустить ffmpeg.");
            if (!ReadExact(dec.StandardOutput.BaseStream, subBuf, ct))
                throw new InvalidOperationException("Не удалось прочитать кадр из файла.");
            dec.WaitForExit();

            RenderFrameIntoCanvas(0);
            SaveRgbCanvasAsPng(outCanvas, outW, outH, req.OutputPath);
            progressCb?.Invoke(1, 1);
            return;
        }

        double outFps = isImage ? 24.0 : meta.Fps;
        double clipDur = isImage ? (req.DurationSec is > 0 ? req.DurationSec.Value : 8.0) : meta.Duration;
        if (!isImage && req.StartSec is > 0) clipDur = Math.Max(0, clipDur - req.StartSec.Value);
        if (!isImage && req.DurationSec is > 0) clipDur = Math.Min(clipDur, req.DurationSec.Value);
        int estFrames = Math.Max(1, (int)Math.Round(clipDur * outFps));

        string ssArg = (!isImage && req.StartSec is > 0) ? $"-ss {req.StartSec.Value.ToString("0.000", CultureInfo.InvariantCulture)} " : "";
        string tArg = (isImage || req.DurationSec is > 0) ? $"-t {clipDur.ToString("0.000", CultureInfo.InvariantCulture)} " : "";
        string loopArg = isImage ? $"-loop 1 -framerate {outFps.ToString("0.00", CultureInfo.InvariantCulture)} " : "";

        var decMp4Psi = new ProcessStartInfo
        {
            FileName = ffmpeg,
            Arguments = $"-v error {loopArg}{ssArg}-i \"{req.VideoPath}\" {tArg}-vf \"{vf}\" -f rawvideo -pix_fmt rgb24 -",
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };

        string audioArgs = (!isImage && req.KeepAudio && meta.HasAudio)
            ? $"{ssArg}-i \"{req.VideoPath}\" {tArg}-map 0:v:0 -map 1:a:0? -c:a aac -b:a 192k -shortest "
            : "-an ";

        var encMp4Psi = new ProcessStartInfo
        {
            FileName = ffmpeg,
            Arguments = $"-y -v error -f rawvideo -pix_fmt rgb24 -s {outW}x{outH} -r {outFps.ToString("0.000000", CultureInfo.InvariantCulture)} -i - {audioArgs}-c:v libx264 -preset medium -crf 18 -pix_fmt yuv420p -movflags +faststart \"{req.OutputPath}\"",
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true
        };

        using var decProc = Process.Start(decMp4Psi) ?? throw new InvalidOperationException("Не удалось запустить ffmpeg (декодер).");
        using var encProc = Process.Start(encMp4Psi) ?? throw new InvalidOperationException("Не удалось запустить ffmpeg (кодер).");

        int framesDone = 0;
        try
        {
            var decStream = decProc.StandardOutput.BaseStream;
            var encStream = encProc.StandardInput.BaseStream;

            while (ReadExact(decStream, subBuf, ct))
            {
                ct.ThrowIfCancellationRequested();
                RenderFrameIntoCanvas(framesDone);
                encStream.Write(outCanvas, 0, outCanvas.Length);
                framesDone++;
                if (framesDone % 2 == 0 || framesDone >= estFrames)
                    progressCb?.Invoke(framesDone, Math.Max(estFrames, framesDone));
            }
            encStream.Flush();
            encProc.StandardInput.Close();
        }
        catch (OperationCanceledException)
        {
            try { decProc.Kill(); } catch { }
            try { encProc.Kill(); } catch { }
            try { if (File.Exists(req.OutputPath)) File.Delete(req.OutputPath); } catch { }
            throw;
        }
        finally
        {
            try { decProc.WaitForExit(3000); } catch { }
            try { encProc.WaitForExit(15000); } catch { }
        }

        progressCb?.Invoke(Math.Max(1, framesDone), Math.Max(1, framesDone));
    }

    private static bool ReadExact(Stream s, byte[] buf, CancellationToken ct)
    {
        int readTotal = 0;
        while (readTotal < buf.Length)
        {
            ct.ThrowIfCancellationRequested();
            int n = s.Read(buf, readTotal, buf.Length - readTotal);
            if (n <= 0) return false;
            readTotal += n;
        }
        return true;
    }

    private static void SaveRgbCanvasAsPng(byte[] rgb, int w, int h, string path)
    {
        using var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try
        {
            int stride = data.Stride;
            byte[] bgr = new byte[stride * h];
            for (int y = 0; y < h; y++)
            {
                int srcRow = y * w * 3;
                int dstRow = y * stride;
                for (int x = 0; x < w; x++)
                {
                    int si = srcRow + x * 3;
                    int di = dstRow + x * 3;
                    bgr[di] = rgb[si + 2];
                    bgr[di + 1] = rgb[si + 1];
                    bgr[di + 2] = rgb[si];
                }
            }
            Marshal.Copy(bgr, 0, data.Scan0, bgr.Length);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
        bmp.Save(path, ImageFormat.Png);
    }
}
