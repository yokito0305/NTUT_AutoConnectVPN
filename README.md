# NTUT AutoVPN

在 Windows 上使用 OpenConnect 和 PowerShell 連線到臺北科技大學 VPN。可透過免安裝的 `AutoVPN.exe` 查看剩餘時間、接收到期提醒及管理連線，也可繼續使用 BAT。

**v1.2.0 新增「登入 Windows 時啟動系統匣」**。預設關閉。勾選後只讓圖示常駐，仍需手動連線 VPN。

> **登入失敗三次可能導致 IP 被封鎖。** 若連線未成功，請先查看 `vpn_history.log`。請勿反覆按「連線」、「重新連線」或執行 `Start_VPN.bat`。

![AutoVPN 系統匣面板示意，顯示倒數、預估到期時間與路由狀態](docs/autovpn-tray.png)

## 快速開始

### Windows 64 位元完整包（建議）

下載 [NTUT_AutoVPN_v1.2.0.zip](https://github.com/yokito0305/NTUT_AutoConnectVPN/releases/download/v1.2.0/NTUT_AutoVPN_v1.2.0.zip)，完整解壓縮至可寫入的資料夾。內含 `AutoVPN.exe`、OpenConnect 9.12、相依檔案、路由監控腳本和四個 BAT 入口，無須另外下載 `openconnect-core-win64.zip` 或執行 `Setup.bat`。系統匣程式使用 .NET Framework 4.8。

**從舊版升級**時，請在方便中斷連線時停止舊版 VPN 服務，並結束舊版系統匣。將新版完整解壓縮至新資料夾，請勿混用不同版本的 `src` 和 `bin`。

若要核對下載檔案，在下載目錄執行下列指令，將輸出與 [SHA256SUMS.txt](https://github.com/yokito0305/NTUT_AutoConnectVPN/releases/download/v1.2.0/SHA256SUMS.txt) 比對。

```powershell
Get-FileHash .\NTUT_AutoVPN_v1.2.0.zip -Algorithm SHA256
```

### 從原始碼安裝

Git 儲存庫和 GitHub 自動產生的 Source code 壓縮檔不含 `AutoVPN.exe` 和 OpenConnect。在 PowerShell 執行以下指令，安裝程式會下載 OpenConnect 至 `bin\` 並檢查設定。若要使用系統匣，請再依[開發與測試](#開發與測試)編譯。

```powershell
git clone https://github.com/yokito0305/NTUT_AutoConnectVPN.git
cd NTUT_AutoConnectVPN
.\Setup.bat
```

### 第一次連線

**使用系統匣**時，雙擊 `AutoVPN.exe`，在工作列右下角的 **∧** 找到盾牌。右鍵選「設定帳密」並完成本機儲存，再選「連線」一次，確認後同意 Windows 權限要求。看到「已連線」後即可使用校網。無須再執行 `Start_VPN.bat`。

**使用 BAT** 時請依序執行下列步驟。

1. 執行 `Set_VPN_Credential.bat`，輸入學校 VPN 帳號與密碼。密碼輸入時會隱藏。這一步只在本機儲存，**不會向學校驗證帳密**。
2. 視窗可能在輸入後立即關閉。確認專案目錄下的 `vpn_cred.xml` 已建立或更新，再執行一次 `Start_VPN.bat` 並同意系統管理員權限要求。
3. 查看 `vpn_history.log` 最新一筆啟動紀錄。`VPN tunnel established.` 代表隧道已建立。若仍無法使用校內服務，請接著查看路由檢查結果。

也可以直接執行 `Start_VPN.bat`。若沒有可用的憑證，服務會開啟設定視窗，儲存完成後接著登入，無須再次啟動。

## 日常操作

| 批次檔 | 用途 |
| --- | --- |
| `Start_VPN.bat` | 在背景啟動服務。已有監控服務或 OpenConnect 程序時，略過新登入。 |
| `Check_VPN.bat` | 查看 OpenConnect 程序與執行時間。請搭配日誌確認隧道是否建立。 |
| `Stop_VPN.bat` | 核對本專案的監控程序和所屬 OpenConnect，停止後等待清理路由。無法確認身分時會取消操作。 |
| `Set_VPN_Credential.bat` | 更新本機帳密，服務下次啟動時讀取。 |

### 選用的 Windows 系統匣程式

請將 `AutoVPN.exe` 和 `src`、`config`、`bin` 一起保留。同一資料夾的 BAT 已啟動 VPN 時，可以直接開啟系統匣程式，不必重連。再次執行會顯示同一個面板。

- **滑鼠停在盾牌上**會顯示連線狀態、剩餘時間和到期時間。正常的路由資訊留在面板，異常時才在提示中標示。
- **左鍵**查看連線時間、到期倒數與校網路由。綠色表示已連線，黃色表示連線中或即將到期，紅色表示失敗或路由異常，灰色表示未連線或狀態不明。路由檢查只讀取本機路由表，無法保證遠端主機可用。
- **右鍵**可設定帳密、開啟日誌、調整提醒、將圖示切換為剩餘分鐘。連線、中斷、重連與修復路由都要先確認，並可能出現 Windows 權限提示。重新連線會中斷目前的 SSH 等工作。
- **到期提醒**預設提前 5 分鐘通知，到期再通知一次。若日誌記有 OpenConnect 回報的驗證到期時間，優先使用該時間。否則從隧道建立時間推算，預設 4 小時，可從選單調整。倒數歸零不代表隧道已斷線。Windows 通知設定可能影響提醒顯示。
- **結束系統匣**會保留 VPN。開啟面板、定時檢查和到期提醒都不會送出帳密或觸發重連。背景服務的斷線處理仍依下方規則執行。使用 BAT 啟動時仍會顯示原本的狀態視窗。

面板以 Segoe UI Semibold 顯示時間，中文使用微軟正黑體。倒數與到期時間並排顯示，方便快速查看。若校內服務無法使用，可從右鍵選單選「檢查並修復路由」，這項操作只處理現有隧道，不會重新登入。

### 如何看校網路由

「已連線」表示 OpenConnect 已建立隧道。「校網路由」顯示 Windows 目前為校網流量選擇的路徑。系統匣會定期查詢本機選路，不會傳送測試封包或嘗試登入 SSH。

| 校網路由 | 含義 |
| --- | --- |
| 檢查中 | 正在等待網卡與分流路由就緒。 |
| 正常 | 本機選路檢查通過。連線時預設建立的兩條校網 `/17` 也屬於正常狀態。 |
| 已修復 | 手動修復或其他網段的自動修復已生效，其餘抽查路徑也通過檢查。 |
| 待確認 | 例如重連後仍選到舊的下一跳，或本機資訊不足。校內服務可能仍可使用，無須為了這個提示反覆登入。 |
| 異常 | 例如路由檢查失敗、已修復的路徑失效，或流量回到其他網卡的預設閘道。請先查看日誌。 |

### 登入 Windows 時啟動系統匣

雙擊 `AutoVPN.exe`，在工作列右下角右鍵點選盾牌，勾選 **登入 Windows 時啟動系統匣**。此選項預設關閉，只對目前的 Windows 使用者生效。下次登入 Windows 時，程式會在系統匣常駐，不彈出面板、不讀取 VPN 帳密，也不會啟動 VPN 服務。

| 操作 | 結果 |
| --- | --- |
| 勾選或取消勾選 | 在個人的[啟動資料夾](https://support.microsoft.com/en-gb/windows/experience/startup-boot/configure-startup-applications-in-windows)建立或移除 `NTUT AutoVPN.lnk`。捷徑只執行 `AutoVPN.exe --startup`，複製 `AutoVPN.ini` 不會啟用此功能。 |
| 結束系統匣（保留 VPN） | 圖示與提醒關閉。背景 VPN 服務繼續運作，下次登入 Windows 時的啟動設定也會保留。 |
| 手動重開同一資料夾的程式 | 回到系統匣並讀取目前狀態。若原隧道仍在，倒數會沿用原本的建立時間。若已斷線，不會因為重開程式而登入。 |
| 程式已常駐時再次啟動 | 手動雙擊會顯示面板。Windows 自動啟動時則安靜退出第二個程序。 |
| 搬移或升級 | 結束舊版系統匣後，從新資料夾開啟程式。若捷徑仍指向舊版，點選「切換至此版本」並確認。同名的其他捷徑不會被覆寫。 |

刪除程式前請先取消勾選。若已刪除程式，可在檔案總管的網址列輸入 `shell:startup`，手動移除 `NTUT AutoVPN.lnk`。

## 登入與重連規則

服務以無 BOM 的 UTF-8 寫入一行密碼，接著關閉標準輸入。OpenConnect 使用非互動模式，不會由腳本自動補送第二行密碼。

| 情況 | 服務行為 |
| --- | --- |
| 初次驗證失敗、收到 HTTP 512 或要求額外輸入 | 停止，不重試。 |
| 60 秒內未收到 `Configured as …, with SSL` | 停止，避免把仍在執行的程序誤判為已連線。 |
| 確認建立隧道後未滿 30 秒就結束 | 停止，避免短時間反覆登入。 |
| 路由清理失敗或等待逾時 | 取消自動重連。下一次啟動若仍無法確認舊路由已清理，會在送出帳密前停止。 |
| 隧道維持至少 30 秒後中斷，且未偵測到驗證或路由檢查錯誤 | 預設等待 5 秒後重連一次。重連失敗就停止。 |

重連延遲可在 [config/config.ps1](config/config.ps1) 的 `Config_ReconnectDelaySeconds` 調整。調整延遲不會讓登入失敗觸發重試。

## Windows 校網路由

部分 Windows 電腦在建立隧道後，仍會將校網流量送往原本的預設閘道。服務會依 OpenConnect 回報的 IPv4 位址辨識 VPN 介面，查看該介面上以隧道自身位址為下一跳的分流路由。選路檢查只查詢 Windows 路由表，不會連線到任何指定的校內主機。

從系統匣按「重新連線」後，Windows 可能還在設定新的 VPN 位址。監控會在隧道建立後立即檢查，必要時每隔約 0.5 秒再查一次，最多等待約 15 秒。只有本次 IPv4 位址在唯一一張網卡上進入 `Preferred` 狀態，且該網卡出現對應的分流路由，才會進行選路檢查。等待期間只查詢本機，不會再次登入。

當本次 VPN 介面出現 OpenConnect 配置的 `140.124.0.0/16`，服務會預設建立兩條暫時直連路由。即使 Windows 已選用 VPN 網卡，也會這樣做，以免重連後仍選到上一次的下一跳。

| 預設直連路由 | 涵蓋的校網位址 |
| --- | --- |
| `140.124.0.0/17` | `140.124.0.0` 至 `140.124.127.255` |
| `140.124.128.0/17` | `140.124.128.0` 至 `140.124.255.255` |

服務保留原本的 `/16`、預設閘道和 VPN 伺服器的 `/32` 例外，並抽查兩個半區的來源 IP、網卡、網段和下一跳。若已有符合條件的直連路由，服務只檢查它，不會接管續期或清理。遇到衝突或相符的永久路由會停止，不覆蓋原設定。驗證失敗時會嘗試撤回本次新增的直連路由，並停用自動重連。

這項預設只適用於北科校網。其他 `/8` 至 `/30` 的 IPv4 分流網段沿用原本的判斷，只有 Windows 選到其他網卡上更廣的路由時才修復。

| 日誌 | 含義 |
| --- | --- |
| `Waiting for VPN network configuration` | 正在等 Windows 備妥位址或分流路由，每次等待只記錄一次。 |
| `Verified default VPN routes` | 已確認兩個校網半區都選用本次 VPN 的直連路徑。個別服務是否可用仍須另行確認。 |
| `Verified temporary VPN routes` | 已確認手動修復或其他分流網段的修復生效。 |
| `VPN route scope` | 記錄本次網卡編號和分流網段，供系統匣比對，不記錄分配給使用者的 VPN 位址。 |
| `No eligible split route requires repair` | 無須額外修復。預設的校網直連路由可能已經建立。 |
| `VPN network configuration timed out` | 逾時仍未就緒，括號內會列出原因。本次停止自動重連，請先查閱日誌，避免連續手動登入。 |
| `Route check failed` | 檢查或修正失敗，停止自動重連，請先查看本次日誌。 |

### 斷線與重連時的路由清理

新版服務會在啟動 OpenConnect 前記下現有路由，等隧道就緒後，比對哪些分流路由是這次新增的。**更新前就存在的路由會保留**，包括舊版留下但沒有建立紀錄的項目。已在執行的舊版服務不會補建紀錄，這項功能從新版服務下一次建立連線開始生效。

從系統匣中斷、按「重新連線」、執行 `Stop_VPN.bat` 或隧道到期時，監控會等 OpenConnect 結束，先移除自己補上的直連路由（例如兩條 `/17`），再核對並清理本次新增的分流路由（例如 `/16`）。即使沒有補上直連路由，也會監看這次新增的分流路由。結束系統匣並保留 VPN 不會觸發清理。

- 清理只針對 Windows 的暫時路由。網卡身分、網段、下一跳、路由來源和量值必須符合紀錄。永久路由、預設閘道和 VPN 伺服器的 `/32` 例外不納入清理。
- `vpn_routes.state` 是由 Windows 為目前使用者加密保護的清理紀錄，不含登入帳密。清理完成後會移除。如果監控意外退出，下次啟動會先核對此紀錄，確認舊位址未被使用後才清理。若無法確認歸屬，會保留路由並停止登入。不要手動刪除或分享此檔。
- 只有程式補上的直連路由採用 90 秒期限，每 30 秒續期一次。若移除失敗，`vpn_routes.state.lease` 會暫時阻止重連。請等至少 90 秒，下一次啟動會檢查並移除過期標記。

日誌出現 `VPN split route cleanup completed` 表示已核對完成。若出現 `Route cleanup failed`，請先檢查日誌，避免連續手動登入。更新時請保留完整的 `src` 目錄，包含 `lib/vpn_cleanup.ps1`。

### 隧道已建立，但校內 SSH 逾時

在本次 Windows 實測中，校網的 `/16` 路由已存在，Windows 仍選擇家用網路。沿用同一條 VPN 隧道，加入兩條 `/17` 直連路由後，已確認可登入校內 SSH 主機。這項修正不需要把個人主機位址寫進腳本。

如需確認自己的連線路徑，在 PowerShell 執行以下指令並輸入目標主機的 IPv4 位址。檢查 `InterfaceAlias` 和 `DestinationPrefix` 是否指向預期的 VPN 介面與校網網段。指令只查詢本機路由，不會重新登入。

```powershell
$target = Read-Host '請輸入校內主機的 IPv4 位址'
Find-NetRoute -RemoteIPAddress $target |
    Format-List InterfaceAlias, InterfaceIndex, IPAddress, DestinationPrefix, NextHop
```

## 故障排除

在專案目錄執行以下指令可以查看近期紀錄，不會啟動 VPN。

```powershell
Get-Content .\vpn_history.log -Tail 15
```

| 日誌或症狀 | 建議處理 |
| --- | --- |
| `Authentication failed or additional input required.` | 先停止嘗試並核對帳密。需要修改時，執行 `Set_VPN_Credential.bat`。 |
| `Tunnel setup timed out.` | 檢查網路和 OpenConnect 版本。若輸出語系或格式不同，服務可能無法辨識隧道建立訊息。 |
| `OpenConnect is already running.` | 先確認是否已有其他 VPN 連線，不要重複啟動。 |
| 啟動後沒有新日誌 | 檢查權限提示、資料夾寫入權限和 `bin\openconnect.exe`。若安裝失敗，請參閱[安裝指南](setup/README.md)。 |

### 為什麼相同帳密在部分 Windows 電腦上會失敗？

在系統字碼頁為 UTF-8（65001）的測試環境中，Windows PowerShell 5.1 建立子程序時會在密碼前寫入 BOM（`EF BB BF`）。離線測試重現了接收端讀到額外字元的情況，即使假密碼只包含 ASCII 字元也會發生。

修正後，服務會在建立程序前指定無 BOM 的 UTF-8。Windows PowerShell 5.1 會在啟動後還原原本的主控台輸入編碼。使用者不必變更 Windows 系統字碼頁或重新編譯 OpenConnect。此修正已在 Windows PowerShell 5.1 搭配 OpenConnect 9.12 的環境中成功建立 NTUT VPN 隧道。其他驗證錯誤仍須依日誌判斷。

## 本機檔案與隱私

- `vpn_cred.xml` 包含帳號和加密後的密碼。請在同一台電腦上使用相同的 Windows 帳戶。更換電腦或帳戶時請重新設定。
- `vpn_history.log` 記錄連線狀態。回報問題時只附必要的片段，先遮蔽帳號、主機名稱和其他識別資訊。
- `AutoVPN.ini` 存放系統匣的提醒、預估時限和圖示偏好，不含帳密。
- 請勿上傳憑證、密碼或完整的驗證流量。

## 開發與測試

系統匣程式使用 64 位元 Windows 的 .NET Framework 4.8 內建 C# 編譯器。重新編譯前先結束系統匣，VPN 可繼續運作。以下指令依序產生根目錄的 `AutoVPN.exe` 並執行離線檢查。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tray\build.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tray\build.ps1 -Test
```

在專案根目錄使用 Windows PowerShell 5.1 和 Pester 3.4.0 執行離線測試。測試使用假帳密和本機替身，涵蓋密碼位元組、延遲驗證失敗、逾時與重連停止條件。

```powershell
Import-Module Pester -RequiredVersion 3.4.0
Invoke-Pester -Script ./test
```

- [測試說明](test/TEST_SUITE.md) · [設定參考](config/README.md) · [快速設定](config/QUICKREF.md)
- [OpenConnect 官網](https://www.infradead.org/openconnect) · [NTUT VPN 入口](https://vpn.ntut.edu.tw) · [回報問題](https://github.com/yokito0305/NTUT_AutoConnectVPN/issues)

本專案採用 [MIT 授權條款](LICENSE)。
