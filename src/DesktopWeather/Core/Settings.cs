using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace DesktopWeather.Core
{
    /// <summary>Where the widget should sit relative to other windows.</summary>
    public enum Placement { Desktop, Normal, OnTop }

    public sealed class Location
    {
        public string Where { get; set; } = "";
        public string Lat { get; set; } = "";
        public string Lon { get; set; } = "";
        public string Name { get; set; } = "";
        public string Forecast { get; set; } = "";
        public string Hourly { get; set; } = "";
        public List<string> Stations { get; set; } = new();
        public string TimeZone { get; set; } = "";
        public string Radar { get; set; } = "";
    }

    public sealed class Settings
    {
        public Location Loc { get; set; }
        public int RefreshMinutes { get; set; } = 15;
        public bool NotifyAlerts { get; set; } = true;
        public bool Animate { get; set; } = true;
        /// <summary>How long animations run after start or a click. 0 means always.</summary>
        public int AnimateMinutes { get; set; } = 5;
        public bool Holidays { get; set; } = true;
        public string Scene { get; set; } = "auto";
        public string Font { get; set; } = "segoe";
        public Placement Placement { get; set; } = Placement.Desktop;
        public bool LockPosition { get; set; }
        public double Scale { get; set; } = 1.0;
        public bool StartWithWindows { get; set; } = true;
        public bool AutoUpdate { get; set; } = true;
        public string RadarMode { get; set; } = "map";
        /// <summary>Set once the full-detail radar has been switched on for this user.</summary>
        public bool HiResRadarSeen { get; set; }
        public double? Left { get; set; }
        public double? Top { get; set; }
        public double? Height { get; set; }
        public double? Width { get; set; }
        /// <summary>The monitor the widget was last placed on by the user (e.g. \\.\DISPLAY1).</summary>
        public string Monitor { get; set; }
        public List<string> SeenAlerts { get; set; } = new();

        static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };

        public static string Folder
        {
            get
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DesktopWeatherWidget");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        static string FilePath => Path.Combine(Folder, "settings.json");

        public static Settings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Opts) ?? new Settings();
            }
            catch { }
            return new Settings();
        }

        public void Save()
        {
            try
            {
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(this, Opts));
                File.Move(tmp, FilePath, true);
            }
            catch { }
        }
    }
}
