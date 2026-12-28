Custom build of [libusb/hidapi](https://github.com/libusb/hidapi) 0.14.0 with hotplugging support, taken unchanged from [andyvorld/LGSTrayBattery](https://github.com/andyvorld/LGSTrayBattery).

| | |
|-|-|
| Source | [`1b0b6acce5505aaa66b550f648c7662a03a53f7e`](https://github.com/libusb/hidapi/tree/1b0b6acce5505aaa66b550f648c7662a03a53f7e/windows), "hotplug: Add ability to register device connection/disconnection callback (#299)" |
| Built | 2023-11-15, Visual Studio 2022, Release x64, not signed |
| SHA-256 | `38bda32f593c054cacaf95bebce36f9bacc7fbd0740f7b6f72f6d368fbc84b4d` |
| License | [GPL-3.0, BSD or the original HIDAPI license](https://github.com/libusb/hidapi/blob/1b0b6acce5505aaa66b550f648c7662a03a53f7e/LICENSE.txt), used under GPL-3.0 here |

The source commit is not recorded in the file. It was determined by decompiling it: all 27 exports and the hotplug callback use the same system functions and strings as that commit, nothing was added. It is the only commit of hidapi with hotplug support for Windows at the time of the build. This is not a proof of a byte for byte identical build.

Things to be aware of when using it
- A handle must not be used by several threads at once, not even for reading and writing. Each call frees the last error of the handle without locking.
- There is no arrival event if a device can't be opened at the moment it is plugged in.
- Registering and deregistering hotplug callbacks is not thread safe.
