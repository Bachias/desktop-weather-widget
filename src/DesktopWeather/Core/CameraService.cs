using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace DesktopWeather.Core
{
    public sealed class Camera
    {
        public int Id { get; init; }
        public string Title { get; init; }
        public string Road { get; init; }
        public string Direction { get; init; }
        public string ImageUrl { get; init; }
        public double Lat { get; init; }
        public double Lon { get; init; }
        public double Miles { get; set; }
        /// <summary>Compass bearing from the user's location to the camera, e.g. "NE".</summary>
        public string Bearing { get; set; }
        public BitmapSource Image { get; set; }
        /// <summary>When the camera last took this picture (the image's Last-Modified time).</summary>
        public DateTimeOffset? Taken { get; set; }
    }

    /// <summary>
    /// Washington State DOT highway, ferry and airport cameras (WSDOT Traveler Information API).
    /// The camera list needs a free access code from https://wsdot.wa.gov/traffic/api/.
    /// Pictures are stills that WSDOT refreshes about every 1 to 5 minutes.
    /// </summary>
    public static class CameraService
    {
        public const string SignupUrl = "https://wsdot.wa.gov/traffic/api/";
        const string ListUrl = "https://wsdot.wa.gov/Traffic/api/HighwayCameras/HighwayCamerasREST.svc/GetCamerasAsJson?AccessCode=";

        static List<Camera> all;
        static string allCode;
        static DateTime allAt;

        public static bool LooksLikeCode(string code) =>
            !string.IsNullOrWhiteSpace(code) && Regex.IsMatch(code.Trim(), @"^[0-9a-fA-F\-]{20,40}$");

        /// <summary>Every active camera within the radius, nearest first (list cached for 12 hours).</summary>
        public static async Task<List<Camera>> Nearby(string code, double lat, double lon, double radiusMiles, int max = 60)
        {
            code = (code ?? "").Trim();
            if (!LooksLikeCode(code)) throw new Exception("Add your free WSDOT access code in Settings to see cameras.");
            if (all == null || allCode != code || DateTime.UtcNow - allAt > TimeSpan.FromHours(12))
            {
                all = await LoadList(code);
                allCode = code;
                allAt = DateTime.UtcNow;
            }
            var list = new List<Camera>();
            foreach (var c in all)
            {
                var miles = Miles(lat, lon, c.Lat, c.Lon);
                if (miles > radiusMiles) continue;
                list.Add(new Camera
                {
                    Id = c.Id, Title = c.Title, Road = c.Road, Direction = c.Direction, ImageUrl = c.ImageUrl,
                    Lat = c.Lat, Lon = c.Lon, Miles = miles, Bearing = BearingName(lat, lon, c.Lat, c.Lon),
                });
            }
            return list.OrderBy(c => c.Miles).ThenBy(c => c.Title).Take(max).ToList();
        }

        static async Task<List<Camera>> LoadList(string code)
        {
            using var res = await WeatherService.Http.GetAsync(ListUrl + Uri.EscapeDataString(code)).ConfigureAwait(false);
            var body = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (!res.IsSuccessStatusCode || !body.TrimStart().StartsWith("["))
                throw new Exception(body.Contains("Access", StringComparison.OrdinalIgnoreCase) || (int)res.StatusCode is 400 or 401 or 403
                    ? "WSDOT did not accept the camera access code. Check it in Settings."
                    : "Could not reach the WSDOT camera list");
            using var doc = JsonDocument.Parse(body);
            var list = new List<Camera>();
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                if (e.TryGetProperty("IsActive", out var act) && act.ValueKind == JsonValueKind.False) continue;
                var url = WeatherService.Str(e, "ImageURL") ?? "";
                // only pictures served by WSDOT itself, over https
                if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != "https" ||
                    !(u.Host.Equals("wsdot.wa.gov", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith(".wsdot.wa.gov", StringComparison.OrdinalIgnoreCase)))
                    continue;
                var lat = WeatherService.Num(e, "DisplayLatitude") ?? WeatherService.Num(e, "CameraLocation", "Latitude");
                var lon = WeatherService.Num(e, "DisplayLongitude") ?? WeatherService.Num(e, "CameraLocation", "Longitude");
                if (lat is not double la || lon is not double lo || (la == 0 && lo == 0)) continue;
                int.TryParse(WeatherService.Get(e, "CameraID")?.ToString(), out var id);
                list.Add(new Camera
                {
                    Id = id,
                    Title = Tidy(WeatherService.Str(e, "Title")) ?? "Camera",
                    Road = Tidy(WeatherService.Str(e, "CameraLocation", "RoadName")) ?? "",
                    Direction = Tidy(WeatherService.Str(e, "CameraLocation", "Direction")) ?? "",
                    ImageUrl = url, Lat = la, Lon = lo,
                });
            }
            return list;
        }

        static string Tidy(string s) => string.IsNullOrWhiteSpace(s) ? null : Regex.Replace(s.Trim(), @"\s+", " ");

        /// <summary>Downloads the latest picture for each camera, a few at a time.</summary>
        public static async Task LoadImages(IEnumerable<Camera> cams, Action<Camera> loaded)
        {
            using var gate = new SemaphoreSlim(8);
            await Task.WhenAll(cams.Select(async c =>
            {
                await gate.WaitAsync().ConfigureAwait(false);
                try
                {
                    // WSDOT serves the same file name each time; the query string skips stale caches
                    var url = c.ImageUrl + (c.ImageUrl.Contains('?') ? "&" : "?") + "t=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 60;
                    // the shared client asks for JSON, which WSDOT's image server answers with 406 Not Acceptable
                    using var req = new HttpRequestMessage(HttpMethod.Get, url);
                    req.Headers.Accept.ParseAdd("image/jpeg, image/*");
                    using var res = await WeatherService.Http.SendAsync(req).ConfigureAwait(false);
                    if (!res.IsSuccessStatusCode) return;
                    var bytes = await res.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    var img = Decode(bytes);
                    if (img == null) return;
                    c.Image = img;
                    c.Taken = res.Content.Headers.LastModified;
                    loaded?.Invoke(c);
                }
                catch { }
                finally { gate.Release(); }
            }));
        }

        static BitmapSource Decode(byte[] b)
        {
            if (b == null || b.Length < 200) return null;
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

        public static double Miles(double lat1, double lon1, double lat2, double lon2)
        {
            const double R = 3958.8, t = Math.PI / 180;
            double dLat = (lat2 - lat1) * t, dLon = (lon2 - lon1) * t;
            double a = Math.Pow(Math.Sin(dLat / 2), 2) + Math.Cos(lat1 * t) * Math.Cos(lat2 * t) * Math.Pow(Math.Sin(dLon / 2), 2);
            return 2 * R * Math.Asin(Math.Min(1, Math.Sqrt(a)));
        }

        static readonly string[] Dirs = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
        static string BearingName(double lat1, double lon1, double lat2, double lon2)
        {
            const double t = Math.PI / 180;
            double y = Math.Sin((lon2 - lon1) * t) * Math.Cos(lat2 * t);
            double x = Math.Cos(lat1 * t) * Math.Sin(lat2 * t) - Math.Sin(lat1 * t) * Math.Cos(lat2 * t) * Math.Cos((lon2 - lon1) * t);
            var deg = (Math.Atan2(y, x) / t + 360) % 360;
            return Dirs[(int)Math.Round(deg / 45) % 8];
        }
    }
}
