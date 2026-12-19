using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace DesktopWeather.Core
{
    public enum StatementKind { Warning, Advisory, Statement, Outlook, Forecaster }

    public sealed class WeatherStatement
    {
        public StatementKind Kind { get; init; }
        public string Label { get; init; } = "";
        public string Text { get; init; } = "";
    }

    /// <summary>
    /// Gathers short weather statements for the scrolling banner: every active NWS alert
    /// (warnings, advisories, special weather statements), the local Hazardous Weather Outlook,
    /// and the forecasters' key messages or notable lines (atmospheric rivers, wind events,
    /// heavy rain, snow...) from the Area Forecast Discussion.
    /// </summary>
    public static class Statements
    {
        static readonly string[] Keywords =
        {
            "atmospheric river", "high wind", "damaging wind", "strong wind", "wind event", "gusts", "windstorm",
            "winter storm", "heavy snow", "snow level", "lowland snow", "heavy rain", "flood", "freezing rain", "ice storm",
            "king tide", "coastal flood", "high surf", "heat", "red flag", "fire weather", "thunderstorm", "severe",
            "tornado", "blizzard", "arctic", "wind chill", "record", "air stagnation", "dense fog", "landslide",
            "lowland snow", "mountain snow", "convergence zone", "snow", "freezing", "cold", "breezy", "windy", "rain"
        };

        /// <summary>Weather forecast office (e.g. SEW) from the NWS forecast URL.</summary>
        public static string OfficeOf(Location loc)
        {
            var m = Regex.Match(loc?.Forecast ?? "", @"/gridpoints/([A-Z]{3})/");
            return m.Success ? m.Groups[1].Value : null;
        }

        static string Clean(string s) => Regex.Replace(s ?? "", @"\s+", " ").Trim();

        static string Cap(string s, int n)
        {
            s = Clean(s);
            if (s.Length <= n) return s;
            var cut = s.LastIndexOf(' ', n);
            return s[..(cut > n / 2 ? cut : n)].TrimEnd(',', ';', ' ') + "…";
        }

        /// <summary>NWS products are often ALL CAPS; make them easier to read.</summary>
        static string Sentence(string s)
        {
            s = Clean(s);
            int letters = s.Count(char.IsLetter);
            if (letters == 0 || s.Count(char.IsUpper) < letters * .7) return s;
            var lower = s.ToLowerInvariant();
            lower = Regex.Replace(lower, @"(^|[.!?]\s+)([a-z])", m => m.Groups[1].Value + m.Groups[2].Value.ToUpperInvariant());
            lower = Regex.Replace(lower, @"\b(monday|tuesday|wednesday|thursday|friday|saturday|sunday|january|february|march|april|june|july|august|september|october|november|december|christmas)\b",
                m => char.ToUpperInvariant(m.Value[0]) + m.Value[1..]);
            // keep common abbreviations upper case
            return Regex.Replace(lower, @"\b(nws|mph|pst|pdt|mst|mdt|cst|cdt|est|edt|am|pm|wa|or|ca|id|us|i-\d+)\b", m => m.Value.ToUpperInvariant());
        }

        static async Task<string> LatestProductText(string type, string office)
        {
            var list = await WeatherService.GetJson($"https://api.weather.gov/products/types/{type}/locations/{office}");
            var first = WeatherService.Get(list, "@graph") is { ValueKind: JsonValueKind.Array } g ? g.EnumerateArray().FirstOrDefault() : default;
            if (first.ValueKind != JsonValueKind.Object) return null;
            var issued = WeatherService.Str(first, "issuanceTime");
            if (DateTimeOffset.TryParse(issued, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) && DateTimeOffset.UtcNow - t > TimeSpan.FromHours(36)) return null;
            var id = WeatherService.Str(first, "id");
            if (string.IsNullOrEmpty(id) || !Regex.IsMatch(id, "^[A-Za-z0-9-]+$")) return null;
            var p = await WeatherService.GetJson($"https://api.weather.gov/products/{id}");
            return WeatherService.Str(p, "productText");
        }

        /// <summary>Text of a ".SECTION..." block, up to the next section or "&&" / "$$" marker.</summary>
        static string Section(string text, string header)
        {
            var m = Regex.Match(text, @"^\s*\." + header + @"[.\s]*(.*?)(?=^\s*\.[A-Z][A-Z /]+\.\.\.|^\s*&&|^\s*\$\$|\z)", RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : null;
        }

        static IEnumerable<WeatherStatement> FromAlerts(JsonElement j)
        {
            var feats = WeatherService.Get(j, "features") is { ValueKind: JsonValueKind.Array } f ? f.EnumerateArray() : Enumerable.Empty<JsonElement>();
            var rank = new Dictionary<string, int> { ["Extreme"] = 0, ["Severe"] = 1, ["Moderate"] = 2, ["Minor"] = 3 };
            foreach (var p in feats.Select(x => WeatherService.Get(x, "properties") ?? default).Where(p => p.ValueKind == JsonValueKind.Object)
                         .OrderBy(p => rank.TryGetValue(WeatherService.Str(p, "severity") ?? "", out var r) ? r : 4))
            {
                var ev = WeatherService.Str(p, "event") ?? "Alert";
                string head = null;
                if (WeatherService.Get(p, "parameters", "NWSheadline") is { ValueKind: JsonValueKind.Array } nh)
                    head = nh.EnumerateArray().Select(x => x.GetString()).FirstOrDefault();
                if (string.IsNullOrWhiteSpace(head))
                {
                    // Special weather statements often have no headline: use the first lines of the description
                    var desc = WeatherService.Str(p, "description") ?? "";
                    desc = Regex.Replace(desc, @"^\s*\*\s*WHAT\.\.\.", "", RegexOptions.Multiline);
                    head = desc;
                }
                var kind = ev.EndsWith("Warning", StringComparison.OrdinalIgnoreCase) ? StatementKind.Warning
                         : ev.EndsWith("Advisory", StringComparison.OrdinalIgnoreCase) || ev.EndsWith("Watch", StringComparison.OrdinalIgnoreCase) ? StatementKind.Advisory
                         : StatementKind.Statement;
                yield return new WeatherStatement { Kind = kind, Label = ev, Text = Cap(Sentence(head), 240) };
            }
        }

        static IEnumerable<WeatherStatement> FromOutlook(string hwo)
        {
            if (string.IsNullOrEmpty(hwo)) yield break;
            foreach (var (hdr, label) in new[] { ("DAY ONE", "Today's outlook"), ("DAYS TWO THROUGH SEVEN", "Week ahead") })
            {
                var s = Section(hwo, hdr);
                if (string.IsNullOrWhiteSpace(s)) continue;
                s = Clean(s);
                if (Regex.IsMatch(s, @"^(hazardous weather is not expected|no hazardous weather is expected)", RegexOptions.IgnoreCase)) continue;
                yield return new WeatherStatement { Kind = StatementKind.Outlook, Label = label, Text = Cap(Sentence(s), 260) };
            }
        }

        static IEnumerable<WeatherStatement> FromDiscussion(string afd)
        {
            if (string.IsNullOrEmpty(afd)) yield break;
            var key = Section(afd, "KEY MESSAGES");
            var found = new List<string>();
            if (!string.IsNullOrWhiteSpace(key))
            {
                foreach (Match m in Regex.Matches(key, @"(?:^|\n)\s*(?:-|\*|\d\))\s*(.+?)(?=\n\s*(?:-|\*|\d\))|\z)", RegexOptions.Singleline))
                    found.Add(m.Groups[1].Value);
                if (found.Count == 0) found.Add(key);
            }
            else
            {
                // No key messages: pick the most notable sentences, in order of how serious the keyword is
                var body = string.Join(" ", new[] { "UPDATE", "SYNOPSIS", "SHORT TERM", "LONG TERM", "DISCUSSION" }.Select(h => Section(afd, h)).Where(x => x != null));
                if (body.Length == 0) body = afd;
                var ranked = Regex.Split(Clean(body), @"(?<=[.!?])\s+")
                    .Where(sent => sent.Length > 30 && sent.Length < 400 && !Regex.IsMatch(sent, @"^(refer|see|please see)\b", RegexOptions.IgnoreCase))
                    .Select((sent, order) => (sent, order, rank: Array.FindIndex(Keywords, k => sent.Contains(k, StringComparison.OrdinalIgnoreCase))))
                    .Where(x => x.rank >= 0)
                    .OrderBy(x => x.rank).ThenBy(x => x.order)
                    .Take(3)
                    .OrderBy(x => x.order);
                found.AddRange(ranked.Select(x => x.sent));
            }
            foreach (var f in found.Select(Clean).Where(f => f.Length > 15).Distinct().Take(3))
                yield return new WeatherStatement { Kind = StatementKind.Forecaster, Label = "Forecasters", Text = Cap(Sentence(f), 240) };
        }

        public static async Task<List<WeatherStatement>> Load(Location loc)
        {
            var list = new List<WeatherStatement>();
            if (loc == null) return list;
            var office = OfficeOf(loc);
            var alertsT = Safe(() => WeatherService.GetJson($"https://api.weather.gov/alerts/active?point={loc.Lat},{loc.Lon}"));
            var hwoT = office == null ? Task.FromResult<string>(null) : Safe(() => LatestProductText("HWO", office));
            var afdT = office == null ? Task.FromResult<string>(null) : Safe(() => LatestProductText("AFD", office));
            if (await alertsT is JsonElement aj) list.AddRange(FromAlerts(aj));
            list.AddRange(FromOutlook(await hwoT));
            list.AddRange(FromDiscussion(await afdT));
            return list;
        }

        static async Task<T> Safe<T>(Func<Task<T>> f)
        {
            try { return await f(); } catch { return default; }
        }
    }
}
