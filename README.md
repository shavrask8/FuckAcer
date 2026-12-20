# Fuck Acer

A small replacement for Acer Sense / Quick Access on the **Acer Aspire 7 A715-51G**, written in WPF (.NET 10) with the Windows 11 Fluent look (Mica, light/dark).

Unofficial. Not affiliated with or endorsed by Acer. It doesn't touch the BIOS, doesn't install drivers and doesn't need Acer's services.

<p>
  <img src="screenshots/home.png" width="49%" alt="Home: battery, sensors and power modes">
  <img src="screenshots/battery.png" width="49%" alt="Battery: health, charge limit, USB charging">
  <img src="screenshots/automation.png" width="49%" alt="Automation: mode on AC and battery, low-battery rescue">
  <img src="screenshots/settings.png" width="49%" alt="Settings: language, Fn+F, Acer services, tray metrics">
</p>
<p><img src="screenshots/tray-panel.png" alt="Quick panel from the tray: modes and readings"></p>

## What it does
- **Power modes**: Ultra, Eco, Quiet, Balanced, Performance. They're built on Windows power settings and the power-mode overlay, so Intel DTT follows them. There's a turbo-off toggle, and the **Fn+F** mode key works without Acer Quick Access.
- **Soft power cap**: watches CPU package power (Intel RAPL) and lowers the CPU clock and the number of active cores to stay under the cap you choose.
- **Sensors**: CPU and GPU temperature and fan speeds (from Acer's WMI), CPU watts, and battery draw. You can show each one as a colour bar in the tray, plus a hover card that lists all of them.
- **Battery**: charge limit, power-off USB charging, health.
- **Care page**: system info, disk health, cleanup, a blue-light filter.
- **Installer**: choose the folder, shortcuts and autostart, and optionally turn off Acer's services. Uninstalling puts every setting it changed back the way it was.
- **Languages**: Ukrainian, English and 11 more.

## Install
Download `Fuck Acer Setup.exe` from [Releases](../../releases) and run it.

## Build
```powershell
./build.ps1   # -> dist\Fuck Acer Setup.exe
```
You need the .NET 10 SDK.
