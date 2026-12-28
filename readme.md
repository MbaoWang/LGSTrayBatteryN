# LGSTrayBatteryN

在 Windows 系統匣顯示羅技滑鼠、鍵盤和耳機的電量。插上充電線、拔線、切換無線都會自動偵測，不需要安裝 G HUB。

這是 [andyvorld/LGSTrayBattery](https://github.com/andyvorld/LGSTrayBattery) v3.0.3 的修改版，主要修正**充電時抓不到裝置**的問題。

| <img src="Assets/icon_100.png" width="48"> | <img src="Assets/icon_50.png" width="48"> | <img src="Assets/icon_30.png" width="48"> | <img src="Assets/icon_10.png" width="48"> | <img src="Assets/icon_charging.png" width="48"> | <img src="Assets/icon_unknown.png" width="48"> |
|:-:|:-:|:-:|:-:|:-:|:-:|
| 85% 以上 | 50% 到 84% | 10% 到 49% | 低於 10% | 充電中 | 電量不明 |

## 和原版的差別

| | 原版 v3.0.3 | 這個版本 |
|-|-|-|
| 插線充電 | 找不到裝置，背景程式可能崩潰 | 自動偵測，顯示充電中 |
| 拔掉充電線 | 最多等 10 分鐘才更新 | 數秒內回到無線電量 |
| 低電量通知 | 沒有 | 低於 10% 時通知一次 |
| 多個裝置同時更新 | 可能漏掉更新 | 不會漏 |
| 背景程式崩潰 | 累計幾次後不再重啟 | 一律自動重啟 |
| G HUB 重新開啟 | 不會恢復更新 | 自動重新連線 |
| 執行環境 | .NET 8、自訂的 hidapi | .NET 10、官方 hidapi 0.16.0 |

## 安裝

需要 64 位元的 Windows 10 或 11。

1. 到 [Releases](https://github.com/MbaoWang/LGSTrayBatteryN/releases/latest) 下載壓縮檔：
   - `-standalone` 版可以直接執行，不確定選哪個就選這個。
   - 另一個檔案小很多，但要先安裝 [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)。
2. 解壓縮到一個固定的資料夾，執行 `LGSTray.exe`。
3. 在系統匣圖示按右鍵，從 **Devices** 勾選要顯示的裝置。勾選一次就會記住。

程式沒有數位簽章，第一次執行時 Windows 可能會跳出警告，按「其他資訊」再按「仍要執行」。

**更新版本**：先從右鍵選單按 **Exit** 關閉程式，再解壓縮到同一個資料夾覆蓋，已勾選的裝置會保留。`appsettings.toml` 也會被覆蓋，改過的設定要重新改。

## 使用方式

把滑鼠游標移到圖示上，會顯示裝置名稱、電量和是否正在充電。右鍵選單有這些功能：

| 選單 | 功能 |
|-|-|
| Devices | 勾選要顯示的裝置，每個裝置會有自己的圖示 |
| Rediscover Devices | 重新偵測所有裝置 |
| Display Numeric Icon | 圖示改成顯示電量數字，這時不會顯示充電狀態 |
| Autostart with Windows | 開機時自動啟動。搬動資料夾後要取消再勾選一次 |

圖示會跟著裝置種類和 Windows 的深色、淺色主題改變：

| <img src="Assets/icon_100.png" width="48"> | <img src="Assets/icon_keyboard.png" width="48"> | <img src="Assets/icon_headset.png" width="48"> | ![數字圖示](Assets/numerical_icon.png) | ![多個裝置](Assets/multi_icon.png) |
|:-:|:-:|:-:|:-:|:-:|
| 滑鼠 | 鍵盤 | 耳機 | 數字圖示 | 多個裝置 |

### 電量多久更新一次
- 沒充電時每 10 分鐘讀取一次，避免影響裝置省電。
- 充電時每 60 秒讀取一次。
- 插線、拔線、重新連線，或裝置主動回報時會立刻更新。

### 低電量通知
已勾選的裝置電量低於 10% 時會跳出通知，開啟程式時已經低於 10% 也會。每次只通知一次，充回 15% 以上才會重新計算，充電中不會通知。

## 設定

設定檔是程式資料夾裡的 `appsettings.toml`，修改後要重新開啟程式。檔案格式有錯時，程式會詢問是否還原成預設值。

| 區段 | 設定 | 預設值 | 說明 |
|-|-|-|-|
| `[UI]` | `enableRichToolTips` | `true` | 使用跟隨主題的提示框，`false` 則使用 Windows 內建的樣式 |
| | `lowBatteryThreshold` | `10` | 電量低於多少 % 時通知，`0` 為關閉 |
| `[HTTPServer]` | `enabled` | `true` | 開啟[網頁 API](#網頁-api) |
| | `addr` | `"localhost"` | 監聽的位址 |
| | `port` | `12321` | 監聽的連接埠 |
| | `useIpv6` | `true` | 同時使用 IPv6，連線有問題時可以關閉 |
| `[GHub]` | `enabled` | `true` | 從 G HUB 讀取裝置 |
| `[Native]` | `enabled` | `true` | 直接從裝置讀取 |
| | `retryTime` | `10` | 讀取失敗後幾秒重試，持續失敗會逐漸拉長到 60 秒 |
| | `pollPeriod` | `600` | 每隔幾秒讀取一次電量，設得太短會比較耗裝置的電 |
| | `disabledDevices` | `[]` | 要忽略的裝置，填名稱的一部分，例如 `["G403", "G502"]` |
| | `diagnosticLog` | `false` | 把偵測過程寫到 `LGSTrayHID.log` |

## 裝置來源

電量有兩個來源，可以分別關閉：

- **直接讀取**（`[Native]`）：透過羅技的 HID++ 協定和裝置溝通，不需要 G HUB。
- **G HUB**（`[GHub]`）：電腦有執行 G HUB 時，也會讀取它提供的電量。

兩個來源都開啟時，同一個裝置會在選單裡列出兩筆，勾選其中一筆就好。只想留一種的話，把另一種的 `enabled` 改成 `false`。

## 已測試的裝置

| 裝置 | 版本 | 測試內容 |
|-|-|-|
| G304X LIGHTSPEED | v3.2.0 測試版 | 無線使用、插線充電、電量上升、拔線、快速插拔、睡眠喚醒和低電量通知都正常 |

原版作者測試過 G403 Wireless 和 MX Anywhere 2。沒有列出的裝置不代表不能用，歡迎[回報測試結果](https://github.com/MbaoWang/LGSTrayBatteryN/issues)。

## 常見問題

### 抓不到裝置
1. 從右鍵選單按 **Rediscover Devices**。
2. 還是沒有的話，把 `diagnosticLog` 改成 `true`，重新開啟程式並重新插拔裝置。
3. 帶著 `LGSTrayHID.log` 和裝置型號[回報問題](https://github.com/MbaoWang/LGSTrayBatteryN/issues)。

### 裝置在選單裡，但電量一直是問號
沒有電池的有線裝置也會列出來，但沒有電量可以顯示。有電池的裝置如果使用不支援的回報方式，也會這樣，可以改用 G HUB 來源。直接讀取支援的是 HID++ 2.0 的 `0x1000`、`0x1001` 和 `0x1004`，較舊的 HID++ 1.0 裝置不支援。

### 充電時電量不動，或是一插線就跳高
這和裝置回報電量的方式有關，可以在 `LGSTrayHID.log` 裡找 `uses battery feature` 查看：
- `0x1004`：回報實際電量，充電時會正常上升。
- `0x1001`：只回報電壓，電量是估算的。充電時電壓偏高，所以插線會跳高，拔線後會掉回來。
- `0x1000`：充電時可能不回報電量，這時會維持插線前的數字，充飽才變成 100%。

### 電量和 G HUB 顯示的不一樣
只回報電壓的裝置，這個程式用一般鋰電池的曲線估算，G HUB 則有各型號專用的對照表，所以會有落差。

## 網頁 API

其他程式可以從 `http://localhost:12321` 讀取電量：

- `/devices`：列出所有裝置。
- `/device/{裝置 ID 或名稱}`：以 XML 回傳單一裝置的狀態。

```xml
<?xml version="1.0" encoding="UTF-8"?>
<xml>
  <device_id>AABBCCDD-4079C08800</device_id>
  <device_name>PRO X SUPERLIGHT</device_name>
  <device_type>Mouse</device_type>
  <battery_percent>55.00</battery_percent>
  <battery_voltage>0.00</battery_voltage>
  <mileage>-1.00</mileage>
  <charging>True</charging>
  <last_update>12/28/2026 03:04:05 +00:00</last_update>
</xml>
```

- `battery_percent`：還沒讀到電量時是 `-1.00`。
- `battery_voltage`：只有直接讀取且會回報電壓的裝置才有，其他是 `0.00`。
- `mileage`：G HUB 估計的剩餘使用時間，直接讀取的裝置是 `-1.00`。
- `device_id`：`dev` 開頭的來自 G HUB，其他是直接讀取的裝置。

預設只有這台電腦可以連線。把 `addr` 改成 `"0.0.0.0"` 可以讓其他電腦連線，但可能需要系統管理員權限，而且**沒有密碼保護**，只建議在信任的網路使用。

## 自行建置

需要 Windows、[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) 和 Python 3：

```
python publish.py
```

壓縮檔會產生在 `bin/Release/publish`。

| 專案 | 內容 |
|-|-|
| `LGSTrayUI` | 系統匣圖示、選單和通知 |
| `LGSTrayHID` | 直接讀取裝置的背景程式 |
| `LGSTrayCore` | G HUB 連線、背景程式管理和網頁 API |
| `LGSTrayPrimitives` | 共用的設定，以及背景程式和介面之間的傳輸 |

每次推送都會由 [GitHub Actions](https://github.com/MbaoWang/LGSTrayBatteryN/actions/workflows/build.yml) 在 Windows 上建置並測試。`main` 以外的分支會產生版本號帶 `-test` 的測試版，並預設開啟診斷記錄。

要發佈新版本，先修改 `LGSTrayUI/LGSTrayUI.csproj` 的 `VersionPrefix`，再到 Releases 頁面建立相同版本號的標籤，例如 `v3.3.0`。測試通過後，壓縮檔會自動加到那個 Release。

## 更新記錄

### v3.2.0
- 新增低電量通知。
- 升級到 .NET 10，並改用官方的 hidapi 0.16.0。
- 直接接收 Windows 的插拔通知，剛插上時打不開的裝置會自動重試。
- 修正讀寫裝置時可能造成背景程式崩潰的問題。
- 修正拔線後可能停在充電中、多次睡眠喚醒後恢復變慢，以及休眠的裝置可能一直找不到的問題。
- 在同一個資料夾更新版本時會保留設定。
- 關機的裝置會逐漸減少讀取次數。

### v3.1.0
- 修正插線充電時抓不到裝置，以及插線時背景程式崩潰的問題。
- 拔線後立刻切回無線電量，充電狀態改變時立刻更新。
- 支援只有長封包介面的裝置，偵測失敗會自動重試。
- 修正多個裝置同時更新時會漏掉更新、同一個裝置重複出現的問題。
- 背景程式崩潰後一律自動重啟，G HUB 重新開啟後自動連線。

更早的版本請看[原版的 Releases](https://github.com/andyvorld/LGSTrayBattery/releases)。

## 授權與致謝

以 [GPL-3.0](LICENSE) 授權，沿用原版的授權方式。

- [andyvorld/LGSTrayBattery](https://github.com/andyvorld/LGSTrayBattery)：這個專案的基礎，大部分的介面和功能都來自原作者。
- [Solaar](https://github.com/pwr-Solaar/Solaar) 和 [Linux 核心的羅技驅動程式](https://github.com/torvalds/linux/blob/master/drivers/hid/hid-logitech-hidpp.c)：HID++ 協定的參考資料。
- [HIDAPI](https://github.com/libusb/hidapi)：存取 HID 裝置，來源記錄在 [libhidapi](LGSTrayHID/libhidapi/readme.md)。
- [XB1ControllerBatteryIndicator](https://github.com/NiyaShy/XB1ControllerBatteryIndicator)：圖示的構想和基礎。
- [The Noun Project](https://thenounproject.com/)：基礎圖示，滑鼠由 projecthayat 製作、鍵盤由 HideMaru 製作、耳機由 Peter Lakenbrink 製作。
