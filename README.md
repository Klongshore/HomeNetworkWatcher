# Home Network Watcher

A Windows app that lists every device on your home network, tells you when a new one joins, and shows
which apps on this PC use the most bandwidth. It sits in the tray and checks the network every few minutes.
Nothing it finds leaves your PC.

## Run it on Windows

This repo holds the source only, not ready-made exe files. Build one first (see [Build from source](#build-from-source)). There are two kinds:

| Build | Size | Needs |
| --- | --- | --- |
| Standalone | ~52 MB | Nothing. Just run it. |
| Small | ~4.5 MB | The free **.NET 10 Desktop Runtime (x64)** from Microsoft. Windows offers to download it the first time if it's missing. |

1. Copy the exe somewhere permanent, e.g. `C:\Tools\HomeNetworkWatcher\`.
2. Double-click it. Windows SmartScreen may say "Windows protected your PC" because the exe isn't
   code-signed; choose **More info → Run anyway**.
3. The first scan starts a couple of seconds after it opens and takes 10 to 30 seconds. Windows Firewall
   may ask whether the app can use the network; allow it on **private** networks so devices' name replies get
   through.
4. Closing the window keeps it running in the tray. Right-click the tray icon and choose **Exit** to stop it.

**Administrator or not?** Everything about devices works as a normal user. Per-app download and upload
numbers come from Windows' own kernel network events, which only an administrator can read. Without
administrator rights the Apps tab still shows the whole PC's speed and how many connections each app has open,
plus a **Restart as administrator** button.

## Devices tab

- Every device found on your network, with its name, a best guess at its type (phone, TV, printer, smart
  plug…), IP address, maker, whether it's online, and when it was first seen.
- Devices you haven't marked as known are shown in **bold** on a pale orange background.
- Click a device to give it your own name, tick **I know this device**, add notes, or **Forget** it.
  Right-click for quick "mark as known" and copy options.
- **Network** picks between networks if this is a laptop that visits other places; each network (told apart by
  its router) has its own list, so a café's devices never mix with yours. **Rename network** gives it a
  friendly name.
- Phones, tablets and many laptops use a **private (randomized) hardware address** on Wi-Fi. Those can't be
  matched to a maker, and a phone may get a new one if you "forget" and rejoin the network, so it then shows up
  as new.

## Alerts

- The very first scan of a network just records what's there, with one notification saying how many devices it
  found. Mark the ones you recognize as known.
- After that, a tray notification appears whenever a device that has never been on this network before
  joins. Click it to jump to that device. Four or more at once come as one notification.
- Optional (Settings): also notify each time a device you haven't marked as known comes back online.
- Tray menu → **Pause notifications for 1 hour**.

## Apps tab

- Download and upload speed per app right now (averaged over 5 seconds), how much each app has downloaded
  and uploaded today, and its open connections. Speeds are in bits per second (Mbps), the unit internet plans
  use; amounts are in bytes (MB, GB).
- "Today" starts at midnight, or when the watcher started if that was later. Daily totals per app are kept for
  60 days in the data folder.
- The chart shows the whole PC's traffic per minute for the last hour.

## History tab

A chart of how many devices were online after each scan (24 hours, 7 or 14 days), with devices not marked as
known shaded orange, and a list of what happened: new devices, devices coming and going, and address changes.
Double-click an entry to open that device.

## How it finds devices, and what it won't do

1. It works out which adapter carries your internet connection and that adapter's subnet (e.g.
   192.168.1.0/24).
2. It pings each address on that subnet, at most 40 a second and 16 at a time. Pinging also makes Windows ask
   each address for its hardware address (ARP), so devices that ignore pings are still found.
3. It reads Windows' ARP table during and after the sweep. A device counts as online if it answered the ping
   or answered ARP in the last few seconds.
4. It asks the devices that are online for their names, at most once an hour each: a Bonjour (mDNS) name
   lookup, a Windows file-sharing (NetBIOS) name lookup, one UPnP search on the network (then it reads the
   small description file each UPnP device points to), and your router's DNS.
5. It looks up the maker from the first half of the hardware address in the IEEE list built into the app.

Limits it keeps to: only your own subnet; only private home address ranges (10.x, 172.16–31.x, 192.168.x),
otherwise it only lists devices your PC already knows about; at most about 1,000 addresses (a larger network
only gets your own /24 checked); no port scanning; no logging in to anything. The vendor list is offline, and no
data is sent anywhere.

A device counts as offline after 2 scans in a row miss it (phones doze on Wi-Fi). You can change that and the
scan interval (default every 5 minutes) in Settings. It also rescans 10 seconds after your PC's network changes.

## Settings

Scan interval, offline after N missed scans, notifications, whether to ask devices for their names, start when
you sign in to Windows (adds an entry to your own Run key, starting in the tray), and start in the tray.

## Where your data lives

`%LOCALAPPDATA%\HomeNetworkWatcher\` (Watcher menu → **Open data folder**)

- `inventory.json` every network, its devices, your names and notes, events and history
- `settings.json`
- `usage\yyyy-mm-dd.json` bytes per app for each day

Delete the folder to start over. Times are shown as yyyy-mm-dd and the 24-hour clock in your PC's time zone.

## What was and wasn't tested

The app was built on Linux, where the MSTest and Moq tests of its core logic run. **It hasn't been run on
Windows yet**, so the windows, network scans, notifications and per-app traffic counts
haven't been tried on a real PC. Please treat the first session as a trial.

## Build from source

Requires the .NET 10 SDK. It builds on Windows, macOS or Linux (it uses `EnableWindowsTargeting`), but only
runs on Windows.

```
dotnet test
dotnet publish src/HomeNetworkWatcher.App -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -p:DebugType=none -o publish
```

For the standalone build, add `-p:SelfContained=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true`.

### Layout

- `src/HomeNetworkWatcher.Core` plain .NET with no Windows calls: the scanner (`DeviceScanner`,
  `SweepPlanner`), name lookups and their packet formats (`DnsCodec`, `NetBiosCodec`, `SsdpCodec`, the
  `*NameSource` classes), the vendor list (`OuiDatabase`, from the `oui-data` package's copy of the IEEE
  registry, BSD-2-Clause, see `Vendors/OUI-DATA-LICENSE.txt`), the device list and change detection
  (`InventoryUpdater`, `DeviceClassifier`, `AlertPolicy`, `NetworkWatcher`), bandwidth bookkeeping
  (`BandwidthTracker`) and JSON storage. Everything that touches the system is behind an interface
  (`INetworkInfoProvider`, `INeighborTable`, `IPinger`, `IUdpExchange`, `ITrafficSource`, …).
- `src/HomeNetworkWatcher.App` the Windows part: `Windows\` has the ARP table reader (`GetIpNetTable2`), the
  adapter picker, the per-app traffic counter (Microsoft-Windows-Kernel-Network events through TraceEvent), the
  connection counter (`GetExtendedTcpTable`/`GetExtendedUdpTable`) and process naming; `Ui\` has the windows.
- `tests/HomeNetworkWatcher.Core.Tests` MSTest + Moq tests for the core (253 tests).
