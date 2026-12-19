using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace DesktopWeather.Core
{
    public sealed class Period
    {
        public string Name { get; set; } = "";
        public DateTimeOffset Start { get; set; }
        public bool IsDay { get; set; } = true;
        public double? Temp { get; set; }
        public string Short { get; set; } = "";
        public string Detailed { get; set; } = "";
        public string Icon { get; set; } = "";
        public double? Pop { get; set; }
        public double? Humidity { get; set; }
        public string Wind { get; set; } = "";
    }

    public sealed class Observation
    {
        public string Station { get; set; } = "";
        public DateTimeOffset? Time { get; set; }
        public string Text { get; set; } = "";
        public string Icon { get; set; } = "";
        public double? TempC { get; set; }
        public double? DewC { get; set; }
        public double? WindKmh { get; set; }
        public double? WindDir { get; set; }
        public double? GustKmh { get; set; }
        public double? Humidity { get; set; }
        public double? PressurePa { get; set; }
        public double? VisibilityM { get; set; }
        public double? HeatIndexC { get; set; }
        public double? WindChillC { get; set; }
    }

    public sealed class WeatherAlert
    {
        public string Id { get; set; } = "";
        public string Event { get; set; } = "";
        public string Severity { get; set; } = "";
        public string Headline { get; set; } = "";
        public string Description { get; set; } = "";
        public string Instruction { get; set; } = "";
    }

    public sealed class ModelHighs
    {
        public List<string> Dates { get; set; } = new();
        /// <summary>Model id to daily highs (°F), aligned with Dates.</summary>
        public Dictionary<string, List<double?>> Highs { get; set; } = new();
    }

    public sealed class WeatherData
    {
        public Observation Obs { get; set; }
        public List<Period> Hourly { get; set; } = new();
        public List<Period> Daily { get; set; } = new();
        public List<WeatherAlert> Alerts { get; set; } = new();
        public ModelHighs Models { get; set; }
        public double? UvNow { get; set; }
        public double? UvMax { get; set; }
        public string Sunrise { get; set; }
        public string Sunset { get; set; }
        public double? Aqi { get; set; }
        public double? CloudCover { get; set; }
        public DateTime FetchedAt { get; set; }

        static string CachePath => Path.Combine(Settings.Folder, "last-weather.json");

        public static WeatherData LoadCache()
        {
            try
            {
                if (File.Exists(CachePath))
                    return JsonSerializer.Deserialize<WeatherData>(File.ReadAllText(CachePath));
            }
            catch { }
            return null;
        }

        public void SaveCache()
        {
            try { File.WriteAllText(CachePath, JsonSerializer.Serialize(this)); } catch { }
        }
    }
}
