using System.Net;
using System.Net.Sockets;
using System.Text;

namespace GlyphWallpaper.Services;

/// <summary>
/// Lightweight localhost HTTP server supporting HTTP 206 Partial Content Range requests and CORS,
/// so WebView2 &lt;video&gt; can hardware-decode and stream arbitrarily large local video files cleanly
/// into WebGL2 without CORS taint or loading entire files into RAM.
/// </summary>
public sealed class LocalVideoServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _lock = new();
    private string _currentVideoPath = "";
    private long _videoVersion = 0;

    public int Port { get; }

    public LocalVideoServer()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(AcceptLoopAsync);
    }

    public string SetVideo(string? filePath)
    {
        lock (_lock)
        {
            _currentVideoPath = filePath ?? "";
            _videoVersion++;
            if (string.IsNullOrWhiteSpace(_currentVideoPath) || !File.Exists(_currentVideoPath))
                return "";
            return $"http://127.0.0.1:{Port}/video?v={_videoVersion}";
        }
    }

    public string GetCurrentUrl()
    {
        lock (_lock)
        {
            if (string.IsNullOrWhiteSpace(_currentVideoPath) || !File.Exists(_currentVideoPath))
                return "";
            return $"http://127.0.0.1:{Port}/video?v={_videoVersion}";
        }
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync(_cts.Token);
                _ = Task.Run(() => HandleClientAsync(client));
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // Transient socket accept error
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, false, 4096, leaveOpen: true);

                var requestLine = await reader.ReadLineAsync();
                if (string.IsNullOrWhiteSpace(requestLine)) return;

                var parts = requestLine.Split(' ');
                if (parts.Length < 2) return;
                string method = parts[0].ToUpperInvariant();
                string rawTarget = parts[1];

                string? rangeHeader = null;
                while (true)
                {
                    var line = await reader.ReadLineAsync();
                    if (string.IsNullOrEmpty(line)) break;
                    if (line.StartsWith("Range:", StringComparison.OrdinalIgnoreCase))
                        rangeHeader = line.Substring(6).Trim();
                }

                if (method == "OPTIONS")
                {
                    await WriteHeaderAsync(stream, "HTTP/1.1 204 No Content\r\nAccess-Control-Allow-Origin: *\r\nAccess-Control-Allow-Methods: GET, HEAD, OPTIONS\r\nAccess-Control-Allow-Headers: Range\r\nConnection: close\r\n\r\n");
                    return;
                }

                if (!rawTarget.StartsWith("/video", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteHeaderAsync(stream, "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                    return;
                }

                string path;
                lock (_lock) { path = _currentVideoPath; }

                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                {
                    await WriteHeaderAsync(stream, "HTTP/1.1 404 Not Found\r\nAccess-Control-Allow-Origin: *\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                    return;
                }

                var fi = new FileInfo(path);
                long fileLen = fi.Length;
                string mime = GetMimeType(path);

                long start = 0;
                long end = fileLen - 1;
                bool isRange = false;

                if (!string.IsNullOrWhiteSpace(rangeHeader) && rangeHeader.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
                {
                    var spec = rangeHeader.Substring(6).Split(',')[0].Trim();
                    var dash = spec.IndexOf('-');
                    if (dash >= 0)
                    {
                        var sPart = spec.Substring(0, dash).Trim();
                        var ePart = spec.Substring(dash + 1).Trim();
                        if (long.TryParse(sPart, out var sVal))
                        {
                            start = Math.Clamp(sVal, 0, Math.Max(0, fileLen - 1));
                            if (long.TryParse(ePart, out var eVal))
                                end = Math.Clamp(eVal, start, Math.Max(0, fileLen - 1));
                            isRange = true;
                        }
                    }
                }

                long contentLen = Math.Max(0, end - start + 1);
                var sb = new StringBuilder();
                if (isRange)
                {
                    sb.Append("HTTP/1.1 206 Partial Content\r\n");
                    sb.Append($"Content-Range: bytes {start}-{end}/{fileLen}\r\n");
                }
                else
                {
                    sb.Append("HTTP/1.1 200 OK\r\n");
                }

                sb.Append($"Content-Type: {mime}\r\n");
                sb.Append($"Content-Length: {contentLen}\r\n");
                sb.Append("Accept-Ranges: bytes\r\n");
                sb.Append("Access-Control-Allow-Origin: *\r\n");
                sb.Append("Cache-Control: no-store\r\n");
                sb.Append("Connection: close\r\n\r\n");

                await WriteHeaderAsync(stream, sb.ToString());

                if (method == "HEAD" || contentLen == 0) return;

                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, useAsync: true);
                fs.Seek(start, SeekOrigin.Begin);

                var buf = new byte[65536];
                long remaining = contentLen;
                while (remaining > 0 && !_cts.IsCancellationRequested)
                {
                    int toRead = (int)Math.Min(buf.Length, remaining);
                    int read = await fs.ReadAsync(buf.AsMemory(0, toRead), _cts.Token);
                    if (read <= 0) break;
                    await stream.WriteAsync(buf.AsMemory(0, read), _cts.Token);
                    remaining -= read;
                }
                await stream.FlushAsync(_cts.Token);
            }
            catch
            {
                // Client disconnected during video seek (normal for <video>)
            }
        }
    }

    private static Task WriteHeaderAsync(NetworkStream stream, string header)
    {
        var bytes = Encoding.ASCII.GetBytes(header);
        return stream.WriteAsync(bytes, 0, bytes.Length);
    }

    private static readonly HashSet<string> ImageExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif"
    };

    public static bool IsImageFile(string? path) =>
        !string.IsNullOrWhiteSpace(path) && ImageExts.Contains(Path.GetExtension(path));

    private static string GetMimeType(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".mp4" or ".m4v" => "video/mp4",
            ".webm" => "video/webm",
            ".mov" => "video/quicktime",
            ".mkv" => "video/x-matroska",
            ".avi" => "video/x-msvideo",
            ".ogg" or ".ogv" => "video/ogg",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".bmp" => "image/bmp",
            ".gif" => "image/gif",
            _ => "application/octet-stream"
        };

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch { }
        _cts.Dispose();
    }
}
