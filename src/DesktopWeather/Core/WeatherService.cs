using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace DesktopWeather.Core
{
    /// <summary>Talks to weather.gov, Open-Meteo and Nominatim. Only these hosts are ever contacted.</summary>
    public static class WeatherService
    {
        public const string UserAgent = "DesktopWeatherWidget/1.0 (personal desktop app)";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static readonly HttpClient Http = CreateClient();

        static HttpClient CreateClient()
        {
            var h = new HttpClient(new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            })
            { Timeout = TimeSpan.FromSeconds(30) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
            h.DefaultRequestHeaders.Accept.ParseAdd("application/geo+json, application/json");
            return h;
        }

        public static async Task<JsonElement> GetJson(string url)
        {
            using var res = await Http.GetAsync(url).ConfigureAwait(false);
            var body = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
            JsonElement j;
            try { j = JsonDocument.Parse(body).RootElement.Clone(); }
            catch { throw new Exception("The weather service sent an unreadable reply"); }
            if (!res.IsSuccessStatusCode)
            {
                var msg = Str(j, "detail") ?? Str(j, "title") ?? ("Weather service error " + (int)res.StatusCode);
                throw new Exception(msg);
            }
            return j;
        }

        // ---------- JSON helpers ----------
        public static JsonElement? Get(JsonElement e, params string[] path)
        {
            foreach (var p in path)
            {
                if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(p, out var n)) return null;
                e = n;
            }
            return e;
        }
        public static string Str(JsonElement e, params string[] path)
        {
            var n = Get(e, path);
            return n is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
        }
        public static double? Num(JsonElement e, params string[] path)
        {
            var n = Get(e, path);
            return n is { ValueKind: JsonValueKind.Number } v ? v.GetDouble() : null;
        }
        static IEnumerable<JsonElement> Arr(JsonElement e, params string[] path)
        {
            var n = Get(e, path);
            return n is { ValueKind: JsonValueKind.Array } v ? v.EnumerateArray() : Enumerable.Empty<JsonElement>();
        }

        // ---------- location ----------
        static async Task<(double lat, double lon)> Geocode(string text)
        {
            var t = text.Trim();
            var ll = Regex.Match(t, @"^(-?\d{1,2}(?:\.\d+)?)\s*,\s*(-?\d{1,3}(?:\.\d+)?)$");
            if (ll.Success) return (double.Parse(ll.Groups[1].Value, Inv), double.Parse(ll.Groups[2].Value, Inv));
            var url = "https://nominatim.openstreetmap.org/search?format=json&limit=1&countrycodes=us&addressdetails=0";
            if (Regex.IsMatch(t, @"^\d{5}$")) url += "&postalcode=" + t;
            else
            {
                var q = Regex.Replace(t, @"[^A-Za-z0-9 ,.\-]", "");
                if (q.Length > 80) q = q[..80];
                if (q.Length == 0) throw new Exception("Type a ZIP code, a city like Denver, CO, or lat,lon");
                url += "&q=" + Uri.EscapeDataString(q);
            }
            var res = await GetJson(url);
            var first = res.ValueKind == JsonValueKind.Array ? res.EnumerateArray().FirstOrDefault() : default;
            if (first.ValueKind != JsonValueKind.Object) throw new Exception("Could not find that place. Try a 5-digit ZIP code.");
            return (double.Parse(Str(first, "lat"), Inv), double.Parse(Str(first, "lon"), Inv));
        }

        public static async Task<Location> Setup(string where)
        {
            var (la, lo) = await Geocode(where);
            string lat = la.ToString("F4", Inv), lon = lo.ToString("F4", Inv);
            var p = await GetJson($"https://api.weather.gov/points/{lat},{lon}");
            var pr = Get(p, "properties") ?? default;
            var forecast = Str(pr, "forecast");
            if (string.IsNullOrEmpty(forecast)) throw new Exception("NWS has no forecast for that spot (US locations only).");
            var city = Str(pr, "relativeLocation", "properties", "city");
            var state = Str(pr, "relativeLocation", "properties", "state");
            var stationsUrl = Str(pr, "observationStations");
            var stations = new List<string>();
            if (!string.IsNullOrEmpty(stationsUrl))
            {
                var st = await GetJson(stationsUrl);
                stations = Arr(st, "features").Select(f => Str(f, "properties", "stationIdentifier")).Where(s => !string.IsNullOrEmpty(s)).Take(3).ToList();
            }
            return new Location
            {
                Where = where, Lat = lat, Lon = lon,
                Name = city != null ? $"{city}, {state}" : where,
                Forecast = forecast, Hourly = Str(pr, "forecastHourly") ?? "",
                Stations = stations, TimeZone = Str(pr, "timeZone") ?? "", Radar = Str(pr, "radarStation") ?? ""
            };
        }

        // ---------- forecast load ----------
        static List<Period> Periods(JsonElement j) => Arr(j, "properties", "periods").Select(x => new Period
        {
            Name = Str(x, "name") ?? "",
            Start = DateTimeOffset.TryParse(Str(x, "startTime"), Inv, DateTimeStyles.None, out var s) ? s : DateTimeOffset.Now,
            IsDay = Get(x, "isDaytime") is { ValueKind: JsonValueKind.True } || Get(x, "isDaytime") is not { ValueKind: JsonValueKind.False },
            Temp = Num(x, "temperature"),
            Short = Str(x, "shortForecast") ?? "",
            Detailed = Str(x, "detailedForecast") ?? "",
            Icon = Str(x, "icon") ?? "",
            Pop = Num(x, "probabilityOfPrecipitation", "value"),
            Humidity = Num(x, "relativeHumidity", "value"),
            Wind = Str(x, "windSpeed") ?? ""
        }).ToList();

        static async Task<JsonElement?> Try(string url)
        {
            try { return await GetJson(url); } catch { return null; }
        }

        static readonly string[] ModelIds = { "gfs_seamless", "ecmwf_ifs025", "icon_seamless" };

        public static async Task<WeatherData> LoadAll(Location L)
        {
            var hourlyT = Try(L.Hourly);
            var dailyT = GetJson(L.Forecast);
            var alertsT = Try($"https://api.weather.gov/alerts/active?point={L.Lat},{L.Lon}");
            var q = $"latitude={L.Lat}&longitude={L.Lon}";
            var modelsT = Try($"https://api.open-meteo.com/v1/forecast?{q}&daily=temperature_2m_max,temperature_2m_min&models={string.Join(",", ModelIds)}&temperature_unit=fahrenheit&timezone=auto&forecast_days=7");
            var uvT = Try($"https://api.open-meteo.com/v1/forecast?{q}&current=uv_index,cloud_cover&daily=uv_index_max,sunrise,sunset&timezone=auto&forecast_days=1");
            var aqT = Try($"https://air-quality-api.open-meteo.com/v1/air-quality?{q}&current=us_aqi,pm2_5,ozone&timezone=auto");

            Observation obs = null;
            foreach (var id in L.Stations ?? new List<string>())
            {
                var o = await Try($"https://api.weather.gov/stations/{id}/observations/latest");
                if (o is not JsonElement oj) continue;
                var p = Get(oj, "properties") ?? default;
                if (Num(p, "temperature", "value") == null) continue;
                obs = new Observation
                {
                    Station = id,
                    Time = DateTimeOffset.TryParse(Str(p, "timestamp"), Inv, DateTimeStyles.None, out var ts) ? ts : null,
                    Text = Str(p, "textDescription") ?? "",
                    Icon = Str(p, "icon") ?? "",
                    TempC = Num(p, "temperature", "value"),
                    DewC = Num(p, "dewpoint", "value"),
                    WindKmh = Num(p, "windSpeed", "value"),
                    WindDir = Num(p, "windDirection", "value"),
                    GustKmh = Num(p, "windGust", "value"),
                    Humidity = Num(p, "relativeHumidity", "value"),
                    PressurePa = Num(p, "barometricPressure", "value") ?? Num(p, "seaLevelPressure", "value"),
                    VisibilityM = Num(p, "visibility", "value"),
                    HeatIndexC = Num(p, "heatIndex", "value"),
                    WindChillC = Num(p, "windChill", "value"),
                };
                break;
            }

            var d = new WeatherData { Obs = obs, FetchedAt = DateTime.Now };
            d.Daily = Periods(await dailyT);
            if (await hourlyT is JsonElement hj) d.Hourly = Periods(hj);
            if (await alertsT is JsonElement aj)
                d.Alerts = Arr(aj, "features").Select(f => Get(f, "properties") ?? default).Where(p => p.ValueKind == JsonValueKind.Object).Select(p => new WeatherAlert
                {
                    Id = Str(p, "id") ?? "", Event = Str(p, "event") ?? "Alert", Severity = Str(p, "severity") ?? "Unknown",
                    Headline = Str(p, "headline") ?? "", Description = Str(p, "description") ?? "", Instruction = Str(p, "instruction") ?? ""
                }).ToList();
            if (await modelsT is JsonElement mj && Get(mj, "daily") is JsonElement md)
            {
                var m = new ModelHighs { Dates = Arr(md, "time").Select(x => x.GetString()).Take(7).ToList() };
                foreach (var id in ModelIds)
                    m.Highs[id] = Arr(md, "temperature_2m_max_" + id).Select(x => x.ValueKind == JsonValueKind.Number ? x.GetDouble() : (double?)null).ToList();
                d.Models = m;
            }
            if (await uvT is JsonElement uj)
            {
                d.UvNow = Num(uj, "current", "uv_index");
                d.CloudCover = Num(uj, "current", "cloud_cover");
                d.UvMax = Arr(uj, "daily", "uv_index_max").Select(x => x.ValueKind == JsonValueKind.Number ? x.GetDouble() : (double?)null).FirstOrDefault();
                d.Sunrise = Arr(uj, "daily", "sunrise").Select(x => x.GetString()).FirstOrDefault();
                d.Sunset = Arr(uj, "daily", "sunset").Select(x => x.GetString()).FirstOrDefault();
            }
            if (await aqT is JsonElement qj) d.Aqi = Num(qj, "current", "us_aqi");
            return d;
        }
    }
}
