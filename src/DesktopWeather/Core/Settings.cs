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
        /// <summary>Free WSDOT Traveler Information API access code for the camera strip.</summary>
        public string CameraCode { get; set; } = "";
        /// <summary>Show cameras within this many miles. 0 turns the strip off.</summary>
        public int CameraRadius { get; set; } = 15;
        public double? Left { get; set; }
        public double? Top { get; set; }
        public double? Height { get; set; }
        public double? Width { get; set; }
        /// <summary>The monitor the widget was last placed on by the user (e.g. \\.\DISPLAY1).</summary>
        public string Monitor { get; set; }
        public List<string> SeenAlerts { get; set; } = new();

        static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };

        /// <summary>Screenshot mode keeps its settings and cache away from the real ones.</summary>
        public static string FolderOverride { get; set; }

        public static string Folder
        {
            get
            {
                var dir = FolderOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DesktopWeatherWidget");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        static string FilePath => Path.Combine(Folder, "settings.json");

        public static Settings Load()
        {
            Settings s = null;
            try
            {
                if (File.Exists(FilePath))
                    s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Opts);
            }
            catch { }
            s ??= new Settings();
            s.ImportCameraCode();
            return s;
        }

        /// <summary>
        /// A camera access code can also be dropped in as wsdot-code.txt next to settings.json or the exe;
        /// it is used whenever no code has been entered in Settings.
        /// </summary>
        void ImportCameraCode()
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(CameraCode)) return;
                var f = Path.Combine(Folder, "wsdot-code.txt");
                // AppContext.BaseDirectory is the self-extract temp folder in a single-file build, so use the exe's own folder
                if (!File.Exists(f) && Environment.ProcessPath is string exe) f = Path.Combine(Path.GetDirectoryName(exe) ?? "", "wsdot-code.txt");
                if (!File.Exists(f)) return;
                var code = File.ReadAllText(f).Trim();
                if (code.Length is > 0 and < 64) { CameraCode = code; Save(); }
            }
            catch { }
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
