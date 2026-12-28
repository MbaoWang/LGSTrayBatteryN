# LGS Tray Battery

A rewrite/combination of my two programs [LGSTrayBattery](https://github.com/andyvorld/LGSTrayBattery) and [LGSTrayBattery_GHUB](https://github.com/andyvorld/LGSTrayBattery_GHUB), which should allow for interaction via both the native HID and Logitech GaminG Hub websockets.

*This is a fork of [andyvorld/LGSTrayBattery](https://github.com/andyvorld/LGSTrayBattery) v3.0.3, focused on fixing the device detection.*

## How to install

Open the latest successful run of the [Build workflow](https://github.com/MbaoWang/LGSTrayBatteryN/actions/workflows/build.yml) and download one of its zip files. Builds with the `-standalone` suffix are pre-bundled with .Net 10 and does not require any further dependencies, the non-standalone version requires the .Net 10 Desktop Runtime to be pre-installed (https://dotnet.microsoft.com/en-us/download/dotnet/10.0).

## Changes in v3.2.0
- Moved to .Net 10, support for .Net 8 has ended
- Shows a notification if the battery of a selected device is low
- Settings of the previous version are taken over, if it is replaced in the same folder
- Replaced the custom build of hidapi with the official version 0.16.0, plugged in devices are detected with the notifications of Windows
- Reading from and writing to a device no longer share a handle, which could crash the background process
- Sleeping devices behind receivers that do not announce them are found once they wake up
- Devices that are turned off are polled less often
- Fixed a wrong charging state after unplugging, and 0% being shown if the level is unknown

## Changes in v3.1.0
### Devices not detected while charging
- Devices connected by cable (or bluetooth/dongles without a receiver) are addressed directly, previously only receiver slots were checked
- Plugging in a device no longer crashes the background process
- Devices with only a long HID++ endpoint are supported
- Failed detections are retried, and interfaces missed by hotplug are picked up by a periodic scan
- Unplugging the cable switches back to the wireless connection without waiting for the next poll
- Charging state is updated as soon as the device reports a change

### Other fixes
- Battery updates no longer get lost if multiple messages are sent to the UI at once
- The background process is always restarted after a crash, instead of giving up after a few times
- G Hub: reconnects after G Hub was started later/restarted, reacts to device changes, handles updates with missing fields
- Same device no longer shows up twice if it is detected via receiver and cable at the same time
- Devices without a unique id are remembered between restarts
- Device names are escaped in the XML response of the web server

## Changes from V2
*When migrating from earlier versions, device ids may have changed.*
- Moved to .Net 8
- Realtime reactive icons and rich tooltips
    - Light/Dark theme is now reactive in realtime
- Rewritten to use hidapi directly for hotplug support
    - Wired/Wireless devices like the G403 should behave like a single device
- Multi-device mode
- Numerical Icons
- HID.NET manager has been deprecated
- Migrated to using a `.toml` for appsettings

## Features
### Tray Indicator
![image](https://user-images.githubusercontent.com/24492062/138280300-6966b6a4-ff6d-46e6-9698-d2c8d612eb11.png)

Battery percentage and voltage (if supported) in a tray tooltip with notification icon.

Right-click for more options.

### Multiple Icons
![image](Assets/multi_icon.png)

Depending on the number of devices selected in the context menu, multiple devices can be seen simultatniously

### Numerical Icons
![image](Assets/numerical_icon.png)

Display the current battery percentage as a number.

*In numerical display mode, charging status will not be displayed*

### Reactive Icons
![image](https://user-images.githubusercontent.com/24492062/138284660-95949372-c59a-4569-9545-0cfe0506d1fb.png)

*Icon changes to match devices type (Current supported: mouse, keyboard and headsets)*

![image](https://user-images.githubusercontent.com/24492062/138285048-ad229703-5c4e-430e-b107-c50eb341e46b.png)

*Icon changes to match light/dark system theme*

![image](Assets/charging_icon.png)

*Icon changes to reflect current charging status*

### Http/Web "server" api
By default the running of the http server is enabled. The IP address and port used for bindings are under `addr` and `port` respectively with the defaults being `localhost` and `12321`.

`addr` accepts either a hostname (`DESKTOP-1234`) or an IP address (`127.0.0.1`) to bind to, if you are not sure use `localhost` or if you have admin permission `0.0.0.0` to bind to all interfaces.

IPv6 can also be disabled with `useIpv6` in the event that dual stack networking is causing issues.

If any issues arise from running the server, it can be turned off by the `enable` value in `appsettings.toml` under `[HTTPServer]`.

![image](Assets/server_index.png)

Visit `http://{addr}:{port}/` on your browser to view the list of devices available.

![image](https://user-images.githubusercontent.com/24492062/138281030-f40ba805-69bf-48ac-a126-6f58f9ca7828.png)

With the `deviceID`, a HTTP/GET request to `{addr}:{port}/device/{deviceID}`, will result in an xml document of the name and battery status of the device. Devices that do not support `battery_voltage` will report 0.00.

Device ids starting with `dev` originates from tapping into Logitech GHUB's own drivers, while random numbers are from the natively implement HID++ code. Thus, there are some fields that different between the two,

|                 | GHUB* | Native  |
|-----------------|-------|---------|
| device_id       | ✔️   | ✔️     |
| device_name     | ✔️   | ✔️     |
| device_type     | ✔️   | ✔️     |
| battery_percent | ✔️   | ✔️     |
| battery_voltage | ❌   | ✔️**   |
| mileage***      | ✔️   | ❌     |
| charging        | ✔️   | ✔️     |

\* - Requires Logitech G Hub Installed

\** - Depends on the device

\*** - Logitech G Hub's metric of estimated life left on the battery

## HID++ Device Sources
As of v3.0.0, there are 2 sources in which the program will pull battery status,

- Logitech G Hub via Websockets
- Native HID, hidapi via PInvoke (Called "Native" in settings)

These sources can be individually disabled/enabled before runtime via `appsettings.toml`, in the their respective sections,

```
[GHub]
enabled = true

[Native]
enabled = true
```

*GHub is Logitech G Hub, Native is hidapi*

## appsettings.toml
Refer to https://toml.io/en/ for a guide on toml syntax.

*Note the `"` around strings*

In the event of an invalid settings, at launch the app will prompt you for a reset to the default settings.


### `[UI]` settings
- `lowBatteryThreshold` - Shows a notification if the battery of a selected device is below this percentage, either when the app is started or while using it. This is done once until the device is charged by at least 5% above it, and not while charging. `0` disables it.

### `[Native]` settings
- `retryTime` - The time in seconds to re-try a device on a failed device state query; usually the device is asleep.
- `pollPeriod` - The time in seconds to request an update from the device, keep this as high as possible as it may interfere with the default power saving sleep modes of devices.
- `disabledDevices` - If all else fails, and the addition of a new device has caused the app to be unusable. Adding a part of the device name into this list will prevent the device from being polled. E.g. The following will disable the G403 and G502,
```
disabledDevices = [
    "G403",
    "G502"
]
```
- `diagnosticLog` - Set to `true` to write details about the device detection to `LGSTrayHID.log`, useful if a device does not show up.

## Known Issues
### Common
- Native HID and GHUB do not provide similar percentages, this is due to how native and GHUB calculates percentages from the device's voltages. Native uses an average curve of a 3.7V lipo battery, while GHUB will use a lookup table specific to the device.

### Native HID (hidapi)
- Device and protocol discovery changed from the previous method, some devices like the G533 headsets might not be detected, try the GHUB based manager.

### GHUB
- Future GHUB version may change IPC protocol/endpoints (currently websocket)

## Working with
- G403 Wireless
- MX Anywhere 2

### Community Tested
*HID Backend has changed, would need restesting of devices, please raise a PR to add to this list*


## How to Build project
Requires the .Net 10 SDK (see `global.json`) and Python 3 on Windows. The zip files are created in `bin/Release/publish`.
```
python publish.py
```

## Acknowledgements
This project began as a task with me messing around with my mouse for battery tracking.

- [Solaar](https://github.com/pwr-Solaar/Solaar), for the source code to base the HID++ paramters and reverse engineering of the protocol.
- [HIDAPI](https://github.com/libusb/hidapi), for the access to HID devices. See [libhidapi](LGSTrayHID/libhidapi/readme.md) for the source of the included `hidapi.dll`.
- [XB1ControllerBatteryIndicator](https://github.com/NiyaShy/XB1ControllerBatteryIndicator), for the idea and base of the icons
- [The Noun Project](https://thenounproject.com/), for base icons
    - Mouse, By projecthayat, ID, In the Technology & computer hardware Collection
    - Keyboard, By HideMaru, ID, In the Electronic BL.2 Collection
    - Headphones, By Peter Lakenbrink, DE, In the School and Online Learning Glyph Collection
