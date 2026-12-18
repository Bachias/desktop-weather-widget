using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopWeather.Core
{
    public sealed class RadarFrame
    {
        public BitmapSource Image { get; init; }
        public DateTime? Time { get; init; }
        public TimeSpan Delay { get; init; } = TimeSpan.FromMilliseconds(450);
    }

    /// <summary>RainViewer radar over CARTO dark tiles (zoom 7), and the NWS RIDGE station loop GIF.</summary>
    public static class RadarService
    {
        const int Z = 7;
        static string CacheDir
        {
            get
            {
                var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopWeatherWidget", "tiles");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        static (double x, double y) TileXY(double lat, double lon)
        {
            double n = Math.Pow(2, Z), rad = lat * Math.PI / 180;
            return ((lon + 180) / 360 * n, (1 - Math.Log(Math.Tan(rad) + 1 / Math.Cos(rad)) / Math.PI) / 2 * n);
        }

        static async Task<byte[]> Bytes(string url)
        {
            try
            {
                using var res = await WeatherService.Http.GetAsync(url).ConfigureAwait(false);
                if (!res.IsSuccessStatusCode) return null;
                return await res.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            }
            catch { return null; }
        }

        static BitmapSource Decode(byte[] b)
        {
            if (b == null || b.Length < 50) return null;
            try
            {
                var img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.StreamSource = new MemoryStream(b);
                img.EndInit();
                img.Freeze();
                return img;
            }
            catch { return null; }
        }

        static async Task<BitmapSource> BaseTile(int x, int y)
        {
            var f = Path.Combine(CacheDir, $"carto_{Z}_{x}_{y}.png");
            byte[] b = null;
            if (File.Exists(f)) { try { b = await File.ReadAllBytesAsync(f); } catch { } }
            if (b == null)
            {
                b = await Bytes($"https://a.basemaps.cartocdn.com/dark_all/{Z}/{x}/{y}.png");
                if (b != null) { try { await File.WriteAllBytesAsync(f, b); } catch { } }
            }
            return Decode(b);
        }

        /// <summary>Builds up to 8 composited 512x512 frames centred on the location.</summary>
        public static async Task<List<RadarFrame>> FetchMap(double lat, double lon)
        {
            var maps = await WeatherService.GetJson("https://api.rainviewer.com/public/weather-maps.json");
            var host = WeatherService.Str(maps, "host") ?? "";
            if (!Regex.IsMatch(host, @"^https://[a-z0-9.\-]+$")) return null;
            var past = WeatherService.Get(maps, "radar", "past");
            if (past is not { ValueKind: JsonValueKind.Array } pa) return null;
            var frames = pa.EnumerateArray()
                .Select(f => (path: WeatherService.Str(f, "path") ?? "", time: WeatherService.Num(f, "time")))
                .Where(f => Regex.IsMatch(f.path, @"^/[A-Za-z0-9_/\-]+$")).ToList();
            frames = frames.Skip(Math.Max(0, frames.Count - 8)).ToList();
            if (frames.Count == 0) return null;

            var (fx, fy) = TileXY(lat, lon);
            int tx = (int)Math.Floor(fx), ty = (int)Math.Floor(fy);
            var tiles = new List<(int dx, int dy, int x, int y)>();
            for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) tiles.Add((dx, dy, tx + dx, ty + dy));

            var baseImgs = await Task.WhenAll(tiles.Select(t => BaseTile(t.x, t.y)));
            var radarBytes = await Task.WhenAll(frames.SelectMany(fr => tiles.Select(t => Bytes($"{host}{fr.path}/256/{Z}/{t.x}/{t.y}/2/1_1.png"))));

            double ox = (fx - tx) * 256, oy = (fy - ty) * 256; // location offset inside centre tile
            var outFrames = new List<RadarFrame>();
            for (int i = 0; i < frames.Count; i++)
            {
                var imgs = tiles.Select((t, k) => Decode(radarBytes[i * tiles.Count + k])).ToArray();
                if (!imgs.Any(m => m != null)) continue;
                var dv = new DrawingVisual();
                using (var g = dv.RenderOpen())
                {
                    g.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1a, 0x1d, 0x24)), null, new Rect(0, 0, 512, 512));
                    for (int k = 0; k < tiles.Count; k++)
                    {
                        double px = (tiles[k].dx + 1) * 256 - ox, py = (tiles[k].dy + 1) * 256 - oy;
                        if (baseImgs[k] != null) g.DrawImage(baseImgs[k], new Rect(px, py, 256, 256));
                    }
                    g.PushOpacity(.85);
                    for (int k = 0; k < tiles.Count; k++)
                    {
                        double px = (tiles[k].dx + 1) * 256 - ox, py = (tiles[k].dy + 1) * 256 - oy;
                        if (imgs[k] != null) g.DrawImage(imgs[k], new Rect(px, py, 256, 256));
                    }
                    g.Pop();
                    g.DrawEllipse(Brushes.White, new Pen(new SolidColorBrush(Color.FromRgb(0xff, 0x4f, 0x6d)), 3), new Point(256, 256), 7, 7);
                }
                var rtb = new RenderTargetBitmap(512, 512, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(dv);
                rtb.Freeze();
                var t = frames[i].time;
                outFrames.Add(new RadarFrame { Image = rtb, Time = t.HasValue ? DateTimeOffset.FromUnixTimeSeconds((long)t.Value).LocalDateTime : null });
            }
            return outFrames.Count > 0 ? outFrames : null;
        }

        /// <summary>Downloads the NWS RIDGE loop GIF for a radar station and flattens it into full frames.</summary>
        public static async Task<List<RadarFrame>> FetchNwsLoop(string station)
        {
            var id = (station ?? "").ToUpperInvariant();
            if (!Regex.IsMatch(id, "^[A-Z0-9]{4}$")) return null;
            foreach (var name in new[] { $"{id}_loop.gif", $"{id}_0.gif" })
            {
                var b = await Bytes($"https://radar.weather.gov/ridge/standard/{name}");
                if (b == null || b.Length < 100) continue;
                try { return FlattenGif(b); } catch { }
            }
            return null;
        }

        static List<RadarFrame> FlattenGif(byte[] bytes)
        {
            var dec = new GifBitmapDecoder(new MemoryStream(bytes), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            int w = dec.Frames[0].PixelWidth, h = dec.Frames[0].PixelHeight;
            try
            {
                if (dec.Metadata is BitmapMetadata gm)
                {
                    w = Convert.ToInt32(gm.GetQuery("/logscrdesc/Width"), CultureInfo.InvariantCulture);
                    h = Convert.ToInt32(gm.GetQuery("/logscrdesc/Height"), CultureInfo.InvariantCulture);
                }
            }
            catch { }
            var list = new List<RadarFrame>();
            var canvas = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            foreach (var f in dec.Frames)
            {
                int left = 0, top = 0, delay = 50;
                try
                {
                    var md = (BitmapMetadata)f.Metadata;
                    left = Convert.ToInt32(md.GetQuery("/imgdesc/Left"), CultureInfo.InvariantCulture);
                    top = Convert.ToInt32(md.GetQuery("/imgdesc/Top"), CultureInfo.InvariantCulture);
                    delay = Convert.ToInt32(md.GetQuery("/grctlext/Delay"), CultureInfo.InvariantCulture);
                }
                catch { }
                var dv = new DrawingVisual();
                using (var g = dv.RenderOpen())
                    g.DrawImage(f, new Rect(left, top, f.PixelWidth, f.PixelHeight));
                canvas.Render(dv);
                var snap = new WriteableBitmap(canvas);
                snap.Freeze();
                list.Add(new RadarFrame { Image = snap, Delay = TimeSpan.FromMilliseconds(Math.Max(200, delay * 10)) });
            }
            return list;
        }
    }
}
