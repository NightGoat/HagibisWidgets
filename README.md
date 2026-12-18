# Hagibis Widgets

A Windows dashboard for a 960 × 640 Hagibis secondary display. Keep the time,
weather, calendar, and CPU and RAM usage in view while you work.

### Alerts

When a calendar is configured, five seconds without Windows-reported Internet
access replaces events with an outage timer. The date stays visible. On
reconnection a green confirmation appears for three seconds as events refresh.

The system tile overrides music and system stats after ten seconds at or
above the configured threshold (CPU 95 °C, GPU 85 °C by default). The warning
clears more than 5 °C below that threshold. These are display settings only.
NVIDIA GPUs use NVML. The app also reads WMI sensors from LibreHardwareMonitor
or OpenHardwareMonitor. Missing readings disable the corresponding warning. Open Settings → Sensors
to see available readings and adjust the alert thresholds.

![Hagibis Widgets showing the clock, weather, CPU and RAM usage, date, and animated cat](dashboard.png)

Choose which widgets to show, customize their colors, and schedule night dimming.
The dashboard can display a local photo slideshow in place of the cat and
show the current Spotify track in place of system stats. The interface supports
English, Russian, and Swedish.

## Build and run

You'll need Windows 10 or 11, the .NET SDK, and the .NET Framework 4.8
Developer Pack. The first build downloads dependencies from NuGet.

Run these commands in PowerShell from the project directory.

```powershell
.\build.ps1
.\Hagibis.exe
```

The build script copies the executable and their dependencies to the project
directory. On startup, the app looks for a 960 × 640 display. Left-click
the system tray icon to choose another monitor or change widget settings.

## Set up your widgets

- **Photos.** Create a `Photos` folder next to `Hagibis.exe` and add images,
  or select another folder in Settings. Leave the folder empty to see the cat.
- **Weather.** Stockholm is the default city. The app sends city searches
  and the selected city's coordinates to [Open-Meteo](https://open-meteo.com/)
  to retrieve local weather.
- **Google Calendar.** Follow the setup guide in Settings to import a Google
  OAuth desktop client JSON file, or paste your calendar's secret iCal address.
- **Spotify.** Play a track in the Spotify desktop app. The dashboard reads
  playback information through Windows media controls.

## Privacy and development

The app stores settings in `settings.json` next to the executable. Keep this
file, your OAuth credentials, and private calendar links out of version control.

The repository uses an allowlist in `.gitignore` to keep local data private.
When adding a C# source file, include it in both `.gitignore` and the compile
list in `Hagibis.csproj`.

## Tests

On Windows, build the test executable and run it from an ignored output
directory. The tests use generated data and mock HTTP responses.

```powershell
dotnet build Hagibis.csproj -c Release -p:Check=true
if ($LASTEXITCODE -ne 0) { throw "Test build failed" }
Push-Location bin\Release\net48
try {
    & .\AgendaTest.exe
    if ($LASTEXITCODE -ne 0) { throw "Main tests failed" }
    foreach ($suite in '--weather', '--alerts', '--sensor-settings') {
        & .\AgendaTest.exe $suite
        if ($LASTEXITCODE -ne 0) { throw "Test suite failed ($suite)" }
    }
} finally {
    Pop-Location
}
```

The alerts suite also reads the available Windows temperature sensors and
connectivity status locally.

## License

[Zero-Clause BSD (0BSD)](LICENSE) allows you to use, modify, and distribute
the code for any purpose, including commercial use. Dependencies retain
their own licenses.
