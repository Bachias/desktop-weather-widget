# Desktop Weather Widget

An ad-free weather widget for the Windows desktop, built natively with WPF (.NET 10).
It sits on the desktop layer behind your windows like a Rainmeter skin, stays visible
when you press Win+D, and hides to the system tray.

## What it shows

- Current conditions from the nearest National Weather Service observation station
- 12-hour strip and a 24-hour temperature / rain-chance chart (NWS hourly forecast)
- 7-day forecast with low-to-high range bars (NWS)
- Model check: GFS, ECMWF and ICON daily highs next to NWS (Open-Meteo)
- UV index, air quality, sunrise and sunset (Open-Meteo)
- Active NWS alerts, with a Windows notification for new ones
- Radar: RainViewer over a CARTO map, or the NWS station loop
- Animated icons, seasonal skies, snow/rain/storm scenes, Christmas lights and New Year fireworks

Data refreshes every 15 minutes by default (5, 10, 15 or 30 in Settings).

## Animations

Animations play for 5 minutes, then pause so the widget uses almost no CPU.
Click anywhere on the widget to play them for another 5 minutes. The length
(1, 5, 10, 30 minutes or always) and an off switch are in Settings.

## Placement

Use the pin button (or right-click the widget) to choose:

- **On the desktop**: behind all windows, survives Show Desktop (default)
- **Normal window**
- **Always on top**

Drag any empty part of the widget to move it (or right-click > Move to corner), drag the corner grip to resize, and lock the position from the right-click menu or Settings.
Left-click the tray icon to show or hide it.

## Updates

Every push to `main` builds a new release (tagged `v1.0.N`) with GitHub Actions. The widget checks
the latest release a minute after it starts and every 6 hours, downloads the new `DesktopWeather.exe`,
swaps it in place and restarts. Turn this off, or check right away, in Settings or from the tray menu.

## Build

```
dotnet publish src/DesktopWeather/DesktopWeather.csproj -c Release -r win-x64 -o dist
```

This produces a single self-contained `dist/DesktopWeather.exe` (no .NET install needed).
GitHub Actions builds the same exe on every push (see the Actions tab, artifact `DesktopWeather-win-x64`).

Settings live in `%APPDATA%\DesktopWeatherWidget\settings.json`; errors are logged to `error.log` in the same folder.

## Data sources

- National Weather Service API (api.weather.gov, radar.weather.gov)
- Open-Meteo (forecast models, UV, air quality)
- RainViewer radar tiles, CARTO / OpenStreetMap base map
- OpenStreetMap Nominatim for ZIP / city lookup
