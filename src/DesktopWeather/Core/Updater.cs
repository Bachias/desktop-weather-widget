using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;

namespace DesktopWeather.Core
{
    /// <summary>
    /// Checks the GitHub repo's latest release and, if it is newer, downloads DesktopWeather.exe,
    /// swaps it in next to the running copy and restarts. Running exes can be renamed on Windows,
    /// so the old file is moved aside and deleted on the next start.
    /// </summary>
    public static class Updater
    {
        const string Repo = "Bachias/desktop-weather-widget";
        const string AssetName = "DesktopWeather.exe";

        public static Version Current => Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);

        static string ExePath => Environment.ProcessPath;
        static string OldPath => Path.Combine(Path.GetDirectoryName(ExePath), "DesktopWeather.old.exe");
        static string NewPath => Path.Combine(Path.GetDirectoryName(ExePath), "DesktopWeather.update.exe");

        /// <summary>Remove files left over from the last update.</summary>
        public static void CleanUp()
        {
            foreach (var f in new[] { OldPath, NewPath })
                try { if (File.Exists(f)) File.Delete(f); } catch { }
        }

        static Version ParseTag(string tag)
        {
            var t = (tag ?? "").TrimStart('v', 'V');
            return Version.TryParse(t, out var v) ? v : null;
        }

        /// <summary>Returns the newer version if one was installed (the caller should restart), otherwise null.</summary>
        public static async Task<Version> CheckAndInstall()
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repo}/releases/latest");
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var res = await WeatherService.Http.SendAsync(req);
            if (!res.IsSuccessStatusCode) return null;
            var j = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
            var latest = ParseTag(WeatherService.Str(j, "tag_name"));
            if (latest == null || latest <= Current) return null;
            if (!j.TryGetProperty("assets", out var assets)) return null;
            var asset = assets.EnumerateArray().FirstOrDefault(a => WeatherService.Str(a, "name") == AssetName);
            var url = asset.ValueKind == JsonValueKind.Object ? WeatherService.Str(asset, "browser_download_url") : null;
            var size = asset.ValueKind == JsonValueKind.Object ? WeatherService.Num(asset, "size") : null;
            if (string.IsNullOrEmpty(url) || !url.StartsWith("https://github.com/" + Repo + "/releases/download/", StringComparison.OrdinalIgnoreCase)) return null;

            using (var dl = await WeatherService.Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
            {
                if (!dl.IsSuccessStatusCode) return null;
                await using var src = await dl.Content.ReadAsStreamAsync();
                await using var dst = File.Create(NewPath);
                await src.CopyToAsync(dst);
            }
            var got = new FileInfo(NewPath).Length;
            if ((size != null && got != (long)size.Value) || got < 1_000_000) { CleanUp(); return null; }
            // A Windows exe starts with "MZ"
            using (var f = File.OpenRead(NewPath)) { if (f.ReadByte() != 'M' || f.ReadByte() != 'Z') { f.Close(); CleanUp(); return null; } }

            if (File.Exists(OldPath)) File.Delete(OldPath);
            File.Move(ExePath, OldPath);
            File.Move(NewPath, ExePath);
            return latest;
        }

        /// <summary>Start the freshly installed exe; it closes this copy through the single-instance handoff.</summary>
        public static void Relaunch()
        {
            Process.Start(new ProcessStartInfo(ExePath) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(ExePath) });
        }
    }
}
