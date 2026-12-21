# Desktop Weather Widget

**An ad-free weather widget for the Windows desktop, powered by the National Weather Service.**

It sits on the desktop behind your windows like a phone widget (or a Rainmeter skin), stays visible when you press
Win+D, refreshes every 15 minutes, and hides to the system tray. Native WPF on .NET 10, one self-contained exe,
no account, no API key, no ads.

<p align="center">
  <img src="docs/screenshots/hero.png" alt="Desktop Weather showing current conditions, radar, model check and a snow scene" width="900">
</p>

<p align="center">
  <a href="https://github.com/Bachias/desktop-weather-widget/releases/latest"><b>Download the latest DesktopWeather.exe</b></a>
  &nbsp;·&nbsp; Windows 10 / 11, 64-bit &nbsp;·&nbsp; no install needed
</p>

---

## What it shows

<table>
  <tr>
    <td width="50%" valign="top">
      <img src="docs/screenshots/widget-full.png" alt="The whole widget, top to bottom" width="100%">
    </td>
    <td width="50%" valign="top">

**Right now**<br>
Temperature, conditions and today's high and low from the nearest NWS observation station, with a large animated icon.

**Alerts**<br>
Active NWS watches, warnings and advisories in a red banner (click for the full text), plus a Windows notification when a new one is issued.

**Next 12 hours**<br>
Hour-by-hour tiles with icon, temperature and chance of rain.

**7-day forecast**<br>
NWS daily forecast with low-to-high range bars colored by temperature.

**24-hour graph**<br>
Real degree scale, line colored by temperature, dashed feels-like line, freezing line, night shading, rain bars, and a readout as you hover.

**Details**<br>
Feels like, wind and gusts, humidity, dew point, pressure, visibility, UV index, air quality, sunrise and sunset, daylight, moon phase and cloud cover.

**Radar**<br>
A full-detail NWS radar map (rain, mix and snow in their own colors) or the station's own NWS loop.

**Traffic cameras**<br>
Nearby Washington State DOT cameras (free access code from WSDOT).

**Model check**<br>
GFS, ECMWF and ICON daily highs next to the NWS forecast, so you can see how sure the forecast is.

**Statements banner**<br>
A scrolling ticker of key lines from the local NWS office: alerts, the Hazardous Weather Outlook and the forecasters' discussion.

</td>
  </tr>
</table>

## Weather you can see

The background follows the real sky: the sun moves across it, golden hour glows, stars and the actual moon phase come out at
night, and clouds, rain, snow, fog and lightning appear when the weather calls for it. Holidays get their own touches.
Try any of them from **Settings > Preview a look**.

<table>
  <tr>
    <td align="center"><img src="docs/screenshots/scene-snow.png" width="200" alt="Snow"><br>Snow</td>
    <td align="center"><img src="docs/screenshots/scene-storm.png" width="200" alt="Thunderstorm"><br>Thunderstorm</td>
    <td align="center"><img src="docs/screenshots/scene-night.png" width="200" alt="Clear night"><br>Night and moon</td>
    <td align="center"><img src="docs/screenshots/scene-windy.png" width="200" alt="Windy fall day"><br>Windy fall day</td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/scene-rain.png" width="200" alt="Rain"><br>Rain on the glass</td>
    <td align="center"><img src="docs/screenshots/scene-fireflies.png" width="200" alt="Summer night with fireflies"><br>Summer fireflies</td>
    <td align="center"><img src="docs/screenshots/scene-christmas.png" width="200" alt="Christmas lights"><br>Christmas lights</td>
    <td align="center"><img src="docs/screenshots/scene-newyear.png" width="200" alt="New Year fireworks"><br>New Year fireworks</td>
  </tr>
</table>

Animations play for 5 minutes, then pause so the widget uses almost no CPU. Click anywhere on the widget to play
them again. The length (1, 5, 10, 30 minutes or always) and an off switch are in Settings.

## Pick a font

Four built-in looks, bundled so they appear the same on any PC: **Standard** (Segoe UI), **Rounded** (Nunito),
**Modern** (Outfit) and **Station** (Barlow).

<p align="center"><img src="docs/screenshots/fonts.png" alt="The four font choices side by side" width="900"></p>

## Getting started

1. Download `DesktopWeather.exe` from the [latest release](https://github.com/Bachias/desktop-weather-widget/releases/latest) and put it in a folder you'll keep, such as `Documents\DesktopWeather`.
2. Double-click it. (Windows SmartScreen may ask first: choose **More info > Run anyway**.)
3. Type a ZIP code, a city like `Denver, CO`, or `lat,lon`, and press **Save**.

That's it. It starts with Windows, adds a **Desktop Weather** entry to the Start menu, and keeps itself up to date.

<table>
  <tr>
    <td width="260" valign="top"><img src="docs/screenshots/settings.png" width="240" alt="Settings panel"></td>
    <td valign="top">

### Settings

Click the gear on the widget (or right-click the tray icon) to change the location, how often it refreshes
(5, 10, 15 or 30 minutes), its size, where it sits, the font, animations, holiday touches, alert pop-ups,
traffic cameras, start with Windows and automatic updates.

### Where it sits

Use the pin button (or right-click the widget) to choose:

- **On the desktop**: behind all windows, and still there after Win+D (default)
- **Normal window**
- **Always on top**

Drag any empty part of the widget to move it (or right-click > **Move to corner**), drag the corner grip to
resize, and lock it in place from the right-click menu or Settings. Left-click the tray icon to show or hide it.

</td>
  </tr>
</table>

## Updates

Every push to `main` builds a new release (tagged `v1.0.N`) with GitHub Actions. The widget checks the latest
release a minute after it starts and every 6 hours, downloads the new `DesktopWeather.exe`, swaps it in place and
restarts. Turn this off, or check right away, in Settings or from the tray menu.

## Data sources

| What | Where it comes from |
| --- | --- |
| Current conditions, forecasts, alerts, office discussions | [National Weather Service API](https://www.weather.gov/documentation/services-web-api) (api.weather.gov) |
| Radar | NWS radar ([radar.weather.gov](https://radar.weather.gov)) over an Esri dark gray base map |
| Model check, UV index, air quality, sunrise and sunset | [Open-Meteo](https://open-meteo.com) |
| Traffic cameras | [WSDOT Traveler Information API](https://wsdot.wa.gov/traffic/api/) |
| ZIP and city lookup | [OpenStreetMap Nominatim](https://nominatim.openstreetmap.org) |

The widget also checks GitHub releases for updates. It sends nothing about you anywhere. Settings live in `%APPDATA%\DesktopWeatherWidget\settings.json`,
and errors are logged to `error.log` in the same folder.

## Build it yourself

```
dotnet publish src/DesktopWeather/DesktopWeather.csproj -c Release -r win-x64 -o dist
```

This produces a single self-contained `dist/DesktopWeather.exe` (no .NET install needed). It also builds on
Linux or macOS with `-p:EnableWindowsTargeting=true`. GitHub Actions builds the same exe on every push (see the
Actions tab, artifact `DesktopWeather-win-x64`).

### Refreshing these screenshots

The images in `docs/screenshots` are rendered by the app itself with live NWS data:

```
DesktopWeather.exe --snapshot docs\screenshots --where "47.6062,-122.3321"
```

It uses a throwaway profile (your own settings are untouched), renders the widget in each look, and quits.
The **Screenshots** workflow in the Actions tab does this on a Windows runner and commits the new images.

## Project layout

```
src/DesktopWeather/
  App.xaml.cs              tray icon, single instance, start with Windows, updates
  MainWindow.*             the widget, settings panel, cameras and screenshot mode
  Core/                    NWS, radar, camera and statements services, settings, self-updater
  Ui/                      icons, sky, clouds and effects, charts, ticker, fonts, desktop pinning
  Assets/Fonts/            bundled Nunito, Outfit and Barlow (SIL Open Font License)
```
