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
using System.Xml.Linq;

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

        // ---------- NWS full-detail radar (opengeo.ncep.noaa.gov) ----------

        /// <summary>The NWS colour bar for super-res reflectivity, sampled every 0.4 dBZ from -27.4.</summary>
        const string BrefBar = "8d817f,8e837c,8f8478,8f8574,908671,91886d,92896a,928a66,938c62,948d5f,948e5b,959058,969154,989356,9a965a,9c985e,9e9b61,a19e65,a3a069,a5a36d,a7a571,aaa875,acab78,aead7c,b0b080,b3b384,b5b588,b8b88c,babb90,bdbe94,bfc098,c2c39c,c5c69f,c7c9a3,cacba7,ccceab,cfd1af,d1d3b3,d0d2b4,cdd0b4,cbcdb4,c8cbb4,c5c9b4,c2c6b4,c0c4b4,bdc1b4,babfb4,b8bdb4,b5bab4,b2b8b4,afb6b4,adb3b4,abb1b4,a9afb4,a7adb4,a4abb5,a2a9b5,a0a6b5,9ea4b5,9ba2b5,99a0b5,979eb5,959cb5,9199b4,8d96b3,8993b2,8590b1,818db0,7d8aaf,7a87ae,7684ad,7281ac,6e7eab,6a7baa,6678a9,6276a8,6074a7,5d72a6,5b70a6,586ea5,566ca4,536aa4,5068a3,4e66a2,4b64a1,4962a1,4660a0,445f9f,4563a2,4769a6,496faa,4b76ae,4d7cb1,5082b5,5289b9,548fbd,5695c1,589cc5,5aa2c8,5ca8cc,5eaece,5db1cb,5cb4c7,5bb8c3,5abbc0,59bebc,58c2b9,57c5b5,56c8b1,55cbae,54cfaa,53d2a7,52d5a3,4ed69a,49d68e,43d683,3ed677,38d66c,33d661,2dd655,28d64a,22d63f,1dd633,18d628,12d61d,0ed514,0ece14,0ec813,0dc213,0dbc12,0db512,0daf12,0ca911,0ca311,0c9c10,0c9610,0b9010,0b8a0f,0b860f,0b820e,0b7f0e,0a7b0d,0a780d,0a750c,0a710c,0a6e0b,0a6b0b,0a670a,09640a,096109,0e6109,226b08,357607,498007,5d8b06,709605,84a005,98ab04,abb503,bfc002,d3ca02,e7d501,fadf00,fedf03,fcdb06,fad80a,f9d40e,f7d012,f5cc15,f4c919,f2c51d,f0c120,efbd24,edba28,ebb62b,ebb32d,ecb329,eeb326,f0b322,f1b21e,f3b21b,f5b217,f6b213,f8b210,fab20c,fbb108,fdb105,ffb101,f90101,f20202,eb0404,e30505,dc0606,d40708,cd0909,c50a0b,be0b0c,b70d0d,af0e0f,a80f10,a21011,a40e0f,a50d0e,a60c0d,a70b0b,a8090a,aa0809,ab0707,ac0506,ad0405,ae0303,b00202,b10000,fdf7ff,fbecff,f9e1fe,f7d5fe,f4cafe,f2bffe,f0b4fd,eea9fd,eb9efd,e993fd,e788fd,e57cfc,e474fc,e674fc,e874fd,ea74fd,ed74fd,ef74fd,f175fe,f375fe,f675fe,f875fe,fa75ff,fc75ff,ff75ff,a700fa,a000f6,9a00f3,9300ef,8d00ec,8600e9,7f00e5,7900e2,7200df,6b00db,6500d8,5e00d5";
        static (byte r, byte g, byte b)[] barColors;
        static readonly Dictionary<int, float> dbzCache = new();

        static float Dbz(byte r, byte g, byte b)
        {
            int key = r << 16 | g << 8 | b;
            lock (dbzCache)
            {
                if (dbzCache.TryGetValue(key, out var v)) return v;
                barColors ??= BrefBar.Split(',').Select(h => (Convert.ToByte(h[..2], 16), Convert.ToByte(h[2..4], 16), Convert.ToByte(h[4..6], 16))).ToArray();
                int best = 0, bestD = int.MaxValue;
                for (int i = 0; i < barColors.Length; i++)
                {
                    var c = barColors[i];
                    int d = (c.r - r) * (c.r - r) + (c.g - g) * (c.g - g) + (c.b - b) * (c.b - b);
                    if (d < bestD) { bestD = d; best = i; }
                }
                v = (float)((best * 2 - 137) / 5.0);
                dbzCache[key] = v;
                return v;
            }
        }

        /// <summary>What the radar's hydrometeor classification says is falling.</summary>
        enum Kind { Rain, Mix, Snow, Drop }

        static Kind Classify(byte r, byte g, byte b)
        {
            (byte, byte, byte, Kind)[] classes =
            {
                (156, 156, 156, Kind.Drop), (118, 118, 118, Kind.Drop), (119, 0, 125, Kind.Drop), // birds/insects, ground clutter, range folded
                (255, 176, 176, Kind.Snow), (0, 255, 255, Kind.Snow),                             // ice crystals, dry snow
                (0, 144, 255, Kind.Mix),                                                          // wet snow
            };
            foreach (var (cr, cg, cb, k) in classes)
                if (Math.Abs(cr - r) + Math.Abs(cg - g) + Math.Abs(cb - b) < 24) return k;
            return Kind.Rain;
        }

        static readonly (double dbz, string c)[] RainStops = { (12, "#78d98a"), (20, "#38b34f"), (28, "#1d8a3a"), (34, "#f2dd3c"), (41, "#f5a020"), (47, "#e8452c"), (54, "#c2185b"), (62, "#8e24aa") };
        static readonly (double dbz, string c)[] SnowStops = { (5, "#d6ecff"), (14, "#8cc8ff"), (22, "#4a97ff"), (30, "#2563eb"), (40, "#1e3a8a") };
        static readonly (double dbz, string c)[] MixStops = { (8, "#ffd1ea"), (18, "#ff94cb"), (28, "#e0479e"), (40, "#9c1466") };

        static Color[][] luts;
        /// <summary>Colour for each half dBZ from -30 to 80, per kind (1 rain, 2 mix, 3 snow).</summary>
        static Color[] Lut(int kind)
        {
            luts ??= new[] { RainStops, MixStops, SnowStops }.Select(st => Enumerable.Range(0, 220).Select(i => Ramp(st, i / 2.0 - 30)).ToArray()).ToArray();
            return luts[kind - 1];
        }

        static Color Ramp((double dbz, string c)[] stops, double v)
        {
            Color P(string h) => (Color)ColorConverter.ConvertFromString(h);
            if (v <= stops[0].dbz) return P(stops[0].c);
            for (int i = 1; i < stops.Length; i++)
                if (v <= stops[i].dbz)
                {
                    var a = P(stops[i - 1].c); var b = P(stops[i].c);
                    double t = (v - stops[i - 1].dbz) / (stops[i].dbz - stops[i - 1].dbz);
                    return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
                }
            return P(stops[^1].c);
        }

        static byte[] Bgra(byte[] png, int w, int h)
        {
            if (png == null || png.Length < 50) return null;
            try
            {
                var dec = BitmapDecoder.Create(new MemoryStream(png), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                BitmapSource src = dec.Frames[0];
                if (src.PixelWidth != w || src.PixelHeight != h) return null;
                if (src.Format != PixelFormats.Bgra32) src = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
                var px = new byte[w * h * 4];
                src.CopyPixels(px, w * 4, 0);
                return px;
            }
            catch { return null; }
        }

        /// <summary>Turns one NWS reflectivity scan (plus, when given, its precipitation classification) into app-coloured pixels.
        /// Clutter, birds and very light returns are dropped; snow and mix get their own colours when snow is possible.</summary>
        static BitmapSource PaintScan(byte[] refl, byte[] hc, int w, int h, bool snowPossible, out bool sawSnow)
        {
            sawSnow = false;
            int n = w * h;
            var dbz = new float[n];
            var kind = new byte[n]; // 0 nothing, 1 rain, 2 mix, 3 snow
            for (int p = 0, i = 0; p < n; p++, i += 4)
            {
                if (refl[i + 3] < 128) continue;
                var k = Kind.Rain;
                if (hc != null && hc[i + 3] >= 128)
                {
                    k = Classify(hc[i + 2], hc[i + 1], hc[i]);
                    if (k == Kind.Drop) continue;
                    if (!snowPossible) k = Kind.Rain;
                }
                dbz[p] = Dbz(refl[i + 2], refl[i + 1], refl[i]);
                kind[p] = (byte)(k == Kind.Snow ? 3 : k == Kind.Mix ? 2 : 1);
            }

            // The classification is noisy pixel to pixel, so each pixel takes the most common kind around it (7x7)
            if (snowPossible && hc != null)
            {
                var sums = new int[3][];
                for (int c = 0; c < 3; c++)
                {
                    var s = sums[c] = new int[(w + 1) * (h + 1)];
                    for (int y = 0; y < h; y++)
                    {
                        int row = 0;
                        for (int x = 0; x < w; x++)
                        {
                            if (kind[y * w + x] == c + 1) row++;
                            s[(y + 1) * (w + 1) + x + 1] = s[y * (w + 1) + x + 1] + row;
                        }
                    }
                }
                var smooth = new byte[n];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int p = y * w + x;
                        if (kind[p] == 0) continue;
                        int x0 = Math.Max(0, x - 3), y0 = Math.Max(0, y - 3), x1 = Math.Min(w, x + 4), y1 = Math.Min(h, y + 4);
                        int best = 1, bestN = -1;
                        for (int c = 0; c < 3; c++)
                        {
                            var s = sums[c];
                            int cnt = s[y1 * (w + 1) + x1] - s[y0 * (w + 1) + x1] - s[y1 * (w + 1) + x0] + s[y0 * (w + 1) + x0];
                            if (cnt > bestN) { bestN = cnt; best = c + 1; }
                        }
                        smooth[p] = (byte)best;
                    }
                kind = smooth;
            }

            var outPx = new byte[n * 4];
            for (int p = 0, i = 0; p < n; p++, i += 4)
            {
                if (kind[p] == 0) continue;
                double v = dbz[p];
                if (v < (kind[p] == 1 ? 12 : 5)) continue;
                if (kind[p] != 1) sawSnow = true;
                var c = Lut(kind[p])[Math.Clamp((int)((v + 30) * 2), 0, 219)];
                double a = Math.Clamp(.55 + (v - 10) / 40, .55, .95);
                outPx[i] = (byte)(c.B * a); outPx[i + 1] = (byte)(c.G * a); outPx[i + 2] = (byte)(c.R * a); outPx[i + 3] = (byte)(255 * a);
            }
            var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, outPx, w * 4);
            bmp.Freeze();
            return bmp;
        }

        static async Task<BitmapSource> CartoTile(string style, int z, int x, int y)
        {
            int n = 1 << z;
            x = ((x % n) + n) % n;
            if (y < 0 || y >= n) return null;
            var f = Path.Combine(CacheDir, $"{style}_{z}_{x}_{y}.png");
            byte[] b = null;
            if (File.Exists(f)) { try { b = await File.ReadAllBytesAsync(f); } catch { } }
            if (b == null)
            {
                b = await Bytes($"https://a.basemaps.cartocdn.com/{style}/{z}/{x}/{y}.png");
                if (b != null) { try { await File.WriteAllBytesAsync(f, b); } catch { } }
            }
            return Decode(b);
        }

        /// <summary>Scan times the NWS map server has for one radar layer, oldest first.</summary>
        static async Task<List<string>> ScanTimes(string ws, string layer)
        {
            var b = await Bytes($"https://opengeo.ncep.noaa.gov/geoserver/{ws}/ows?service=WMS&request=GetCapabilities&version=1.3.0");
            if (b == null) return null;
            var doc = XDocument.Load(new MemoryStream(b));
            foreach (var l in doc.Descendants().Where(e => e.Name.LocalName == "Layer"))
            {
                if (l.Elements().FirstOrDefault(e => e.Name.LocalName == "Name")?.Value != layer) continue;
                var dim = l.Elements().FirstOrDefault(e => e.Name.LocalName == "Dimension" && (string)e.Attribute("name") == "time");
                if (dim == null) return null;
                return dim.Value.Split(',').Select(s => s.Trim()).Where(s => Regex.IsMatch(s, @"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(\.\d+)?Z$")).ToList();
            }
            return null;
        }

        public sealed class HiResResult
        {
            public List<RadarFrame> Frames { get; init; }
            public bool ShowsSnow { get; init; }
        }

        /// <summary>The NWS radar station's own full-detail scans (super-res reflectivity), about 100 miles across, centred on the location.
        /// When snow is possible the radar's precipitation classification colours snow and mix apart from rain.</summary>
        public static async Task<HiResResult> FetchHiRes(double lat, double lon, string station, bool snowPossible)
        {
            var id = (station ?? "").ToLowerInvariant();
            if (!Regex.IsMatch(id, "^[kp][a-z]{3}$")) return null;
            var times = await ScanTimes(id, id + "_sr_bref");
            if (times == null || times.Count == 0) return null;
            times = times.Skip(Math.Max(0, times.Count - 8)).ToList();

            const int HZ = 9, W = 768;
            double n = Math.Pow(2, HZ), rad = lat * Math.PI / 180;
            double cx = (lon + 180) / 360 * n * 256, cy = (1 - Math.Log(Math.Tan(rad) + 1 / Math.Cos(rad)) / Math.PI) / 2 * n * 256;
            double left = Math.Round(cx - W / 2), top = Math.Round(cy - W / 2);
            const double R = 6378137;
            double res = 2 * Math.PI * R / (256 * n), half = Math.PI * R;
            string bbox = string.Join(",", new[] { left * res - half, half - (top + W) * res, (left + W) * res - half, half - top * res }.Select(v => v.ToString("F1", CultureInfo.InvariantCulture)));
            string Url(string layer, string t) =>
                $"https://opengeo.ncep.noaa.gov/geoserver/{id}/ows?service=WMS&version=1.3.0&request=GetMap&layers={id}_{layer}&styles=&crs=EPSG:3857&bbox={bbox}&width={W}&height={W}&format=image/png&transparent=true&time={t}";

            // basemap without labels under the radar, labels on top
            int tx0 = (int)Math.Floor(left / 256), ty0 = (int)Math.Floor(top / 256), tx1 = (int)Math.Floor((left + W - 1) / 256), ty1 = (int)Math.Floor((top + W - 1) / 256);
            var tiles = new List<(int x, int y)>();
            for (int y = ty0; y <= ty1; y++) for (int x = tx0; x <= tx1; x++) tiles.Add((x, y));
            var baseT = Task.WhenAll(tiles.Select(t => CartoTile("dark_nolabels", HZ, t.x, t.y)));
            var labelT = Task.WhenAll(tiles.Select(t => CartoTile("dark_only_labels", HZ, t.x, t.y)));
            var reflT = Task.WhenAll(times.Select(t => Bytes(Url("sr_bref", t))));
            var hcT = Task.WhenAll(times.Select(t => Bytes(Url("bdhc", t))));
            var baseImgs = await baseT; var labelImgs = await labelT; var refl = await reflT; var hc = await hcT;

            var painted = await Task.Run(() => times.Select((t, i) =>
            {
                var r = Bgra(refl[i], W, W);
                if (r == null) return (img: (BitmapSource)null, snow: false);
                var img = PaintScan(r, Bgra(hc[i], W, W), W, W, snowPossible, out var s);
                return (img, snow: s);
            }).ToList());

            var frames = new List<RadarFrame>();
            bool anySnow = false;
            for (int i = 0; i < times.Count; i++)
            {
                if (painted[i].img == null) continue;
                anySnow |= painted[i].snow;
                var dv = new DrawingVisual();
                using (var g = dv.RenderOpen())
                {
                    g.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1a, 0x1d, 0x24)), null, new Rect(0, 0, W, W));
                    for (int k = 0; k < tiles.Count; k++)
                        if (baseImgs[k] != null) g.DrawImage(baseImgs[k], new Rect(tiles[k].x * 256 - left, tiles[k].y * 256 - top, 256, 256));
                    g.DrawImage(painted[i].img, new Rect(0, 0, W, W));
                    for (int k = 0; k < tiles.Count; k++)
                        if (labelImgs[k] != null) g.DrawImage(labelImgs[k], new Rect(tiles[k].x * 256 - left, tiles[k].y * 256 - top, 256, 256));
                    g.DrawEllipse(Brushes.White, new Pen(new SolidColorBrush(Color.FromRgb(0xff, 0x4f, 0x6d)), 3.5), new Point(cx - left, cy - top), 8, 8);
                }
                var rtb = new RenderTargetBitmap(W, W, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(dv);
                rtb.Freeze();
                DateTime? when = DateTime.TryParse(times[i], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var u)
                    ? DateTime.SpecifyKind(u, DateTimeKind.Utc).ToLocalTime() : null;
                frames.Add(new RadarFrame { Image = rtb, Time = when });
            }
            return frames.Count > 0 ? new HiResResult { Frames = frames, ShowsSnow = anySnow } : null;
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
