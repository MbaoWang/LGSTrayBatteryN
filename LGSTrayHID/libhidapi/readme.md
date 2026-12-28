Official build of [libusb/hidapi](https://github.com/libusb/hidapi) 0.16.0, `x64/hidapi.dll` of [hidapi-win.zip](https://github.com/libusb/hidapi/releases/tag/hidapi-0.16.0).

| | |
|-|-|
| Source | [`750c87abb03282a237297052b84522e6bb3c0616`](https://github.com/libusb/hidapi/tree/750c87abb03282a237297052b84522e6bb3c0616) |
| SHA-256 of hidapi.dll | `29e62f1c97c15656e396765795535a688a1a2e130d60f2fb6217ab3f0fd6f11b` |
| SHA-256 of hidapi-win.zip | `ba51f9953914bb5071e8ca7b264271564f186d12f6e6c530f08c61f62e7fab3e` |
| License | [GPL-3.0, BSD or the original HIDAPI license](https://github.com/libusb/hidapi/blob/750c87abb03282a237297052b84522e6bb3c0616/LICENSE.txt), used under GPL-3.0 here |

Up to v3.2.0-test.10 a custom build of an unreleased hotplug branch was used. hidapi has no release with hotplug support, so `HidApi/HidNotification.cs` gets the notifications from Windows (`CM_Register_Notification`) instead.
