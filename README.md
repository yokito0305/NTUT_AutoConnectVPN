# NTUT AutoVPN

在 Windows 上使用 OpenConnect 和 PowerShell 連線到臺北科技大學 VPN。可透過免安裝的 `AutoVPN.exe` 查看剩餘時間、接收到期提醒及管理連線，也可繼續使用 BAT。

**[下載 v1.5.1 Windows 64 位元綠色版](https://github.com/yokito0305/NTUT_AutoConnectVPN/releases/download/v1.5.1/NTUT_AutoVPN_v1.5.1.zip)** · [更新說明](https://github.com/yokito0305/NTUT_AutoConnectVPN/releases/tag/v1.5.1) · [升級方式](#從舊版升級) · [移除方式](#移除目前的綠色版)

> **VPN 帳密輸錯 3 次會鎖定帳號，反覆重試可能讓鎖定延長至數小時。** 請停止所有裝置上的自動重試。[北科大計網中心](https://cnc.ntut.edu.tw/p/404-1004-61679.php?Lang=zh-tw)說明，鎖定期間每次嘗試登入都會重新計時，即使密碼正確也一樣。請從最後一次嘗試起至少等滿 1 小時，確認帳密後再登入。

![AutoVPN 系統匣面板示意，顯示下次連線模式、目前傳輸、校網路由與事件紀錄](docs/autovpn-tray.png)

上圖為模擬連線。左側顯示這次已自動切換至 HTTPS，下次連線仍會優先嘗試 ESP。右側可查看切換時間、原因與目前使用的網卡。

## v1.5.1 更新重點

- **修正無法登入的問題。** Windows 重用程序編號（PID）時，舊版可能誤判 VPN 監控服務仍在執行。系統匣和啟動腳本現在會核對程序名稱與啟動時間。若其他程式或後來啟動的 PowerShell 已接手舊編號，AutoVPN 會略過舊紀錄，無須手動刪除 `vpn_service.pid` 或關閉其他程式。
- **修正多螢幕選單顯示。** 副螢幕比主螢幕高時，系統匣選單會調整列高，避免在高縮放比例下裁掉底部選項。

## 快速開始

### Windows 64 位元完整包（建議）

將 [NTUT_AutoVPN_v1.5.1.zip](https://github.com/yokito0305/NTUT_AutoConnectVPN/releases/download/v1.5.1/NTUT_AutoVPN_v1.5.1.zip) 完整解壓縮到可寫入的獨立資料夾。內含 `AutoVPN.exe`、OpenConnect 9.12、相依檔案、路由監控腳本和五個 BAT 入口。系統匣程式使用 .NET Framework 4.8。**解壓縮後直接開啟 `AutoVPN.exe`，無須執行 `Setup.bat` 或另行下載 OpenConnect。**

若要核對下載檔案，在下載目錄執行下列指令，將輸出與 [SHA256SUMS.txt](https://github.com/yokito0305/NTUT_AutoConnectVPN/releases/download/v1.5.1/SHA256SUMS.txt) 比對。

```powershell
Get-FileHash .\NTUT_AutoVPN_v1.5.1.zip -Algorithm SHA256
```

### 從舊版升級

1. 先儲存 SSH 或遠端桌面的工作。等到方便斷線時，從舊版選「中斷連線」或執行 `Stop_VPN.bat`，再結束舊版系統匣。只選「結束系統匣（保留 VPN）」會讓原服務繼續執行。
2. 將新版解壓縮到**新資料夾**。請保留同一版本的 `AutoVPN.exe`、`src`、`config` 和 `bin`。系統匣會核對檔案內容，混用版本可能導致操作取消。
3. 從新資料夾開啟 `AutoVPN.exe`，依照下方步驟設定帳密。若已啟用開機常駐，請從右鍵選單選「切換至此版本」並確認，避免下次仍開啟舊版。

### 從原始碼安裝

Git 儲存庫和 GitHub 自動產生的 Source code 壓縮檔不含 `AutoVPN.exe` 和 OpenConnect。在 PowerShell 執行以下指令，安裝程式會下載 OpenConnect 至 `bin\` 並檢查設定。`Setup.bat` 不會產生 `AutoVPN.exe`。若要使用系統匣，請再依[開發與測試](#開發與測試)編譯。

```powershell
git clone https://github.com/yokito0305/NTUT_AutoConnectVPN.git
cd NTUT_AutoConnectVPN
.\Setup.bat
```

### 第一次連線

**使用系統匣**時，雙擊 `AutoVPN.exe`，在工作列右下角的 **∧** 找到盾牌。右鍵選「設定帳密」並完成本機儲存，再選「連線」一次。依畫面提示完成 Windows 授權及連線確認。看到「已連線」後，再查看面板上的「校網路由」。無須再執行 `Start_VPN.bat`。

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
| `Remove_AutoVPN.bat` | 用同一資料夾的 `AutoVPN.exe` 開啟移除預覽。確認前不會斷線或刪檔。 |

### 選用的 Windows 系統匣程式

請將 `AutoVPN.exe` 和 `src`、`config`、`bin` 一起保留。同一資料夾的 BAT 已啟動 VPN 時，可以直接開啟系統匣程式，不必重連。再次執行會顯示同一個面板。

- **滑鼠停在盾牌上**會顯示連線狀態、剩餘時間和到期時間。正常的路由資訊留在面板，異常時才在提示中標示。
- **左鍵**查看連線時間、到期倒數與校網路由。綠色表示已連線，黃色表示連線中或即將到期，紅色表示失敗或路由異常，灰色表示未連線或狀態不明。路由檢查只讀取本機路由表，無法保證遠端主機可用。
- **右鍵點盾牌或按面板的「⋯」**可開啟同一份選單，直接查看下次連線模式、到期提醒和預估連線時限。未連線時可選「連線」，連線後改為「重新連線」、「中斷連線」和「檢查並修復路由」。這些操作都要先確認，並可能出現 Windows 權限提示。重新連線會中斷目前的 SSH 等工作。
- **到期提醒**預設提前 5 分鐘通知，到期再通知一次。若日誌記有 OpenConnect 回報的驗證到期時間，優先使用該時間。否則從隧道建立時間推算，預設 4 小時，可從選單調整。倒數歸零不代表隧道已斷線。Windows 通知設定可能影響提醒顯示。
- **結束系統匣**會保留 VPN。開啟面板、定時檢查和到期提醒都不會送出帳密或觸發重連。背景服務的斷線處理仍依下方規則執行。使用 BAT 啟動時仍會顯示原本的狀態視窗。

面板以 Segoe UI Semibold 顯示時間，中文使用微軟正黑體。倒數與到期時間並排顯示，方便快速查看。若校內服務無法使用，可從右鍵選單選「檢查並修復路由」，這項操作只處理現有隧道，不會重新登入。

### 選擇連線模式

左鍵點盾牌，按「連線」或「重新連線」右邊的箭頭（也可按 Alt + ↓），選擇下次啟動的模式。右鍵選單也有「下次連線模式」。選擇會立即存到同一資料夾的 `AutoVPN.ini`，不會登入或中斷目前的 VPN。要讓目前的連線切換模式，請先儲存遠端工作，再按「重新連線」並確認模式。

| 選項 | 行為 |
| --- | --- |
| ESP 優先（預設） | OpenConnect 優先使用 ESP / UDP，無法建立時可改走 HTTPS。更新 VPN 金鑰時可能再次嘗試 ESP。 |
| 僅 HTTPS（連線不穩時建議使用） | 加入 [OpenConnect 官方支援的 `--no-dtls`](https://www.infradead.org/openconnect/globalprotect.html)，讓 GlobalProtect 全程使用 HTTPS / TCP。仍會更新金鑰，無法保證不中斷，丟包時串流延遲也可能增加。 |

系統匣及 `Start_VPN.bat` 都會讀取上次儲存的選擇。背景監控自行重連時會沿用該次服務啟動時的模式。自動切換至 HTTPS 不會改寫你的偏好。

### 手動檢查更新

系統匣選單會顯示目前版本。按「檢查更新…」後，程式才會向 GitHub [查詢最新正式版](https://docs.github.com/en/rest/releases/releases#get-the-latest-release)。查詢不會附帶 VPN 帳密或日誌，也不會自動下載或安裝更新。

### 詳細連線資訊

按「詳細連線資訊」可查看 VPN 閘道、隧道 IP、啟動模式、目前傳輸和路由。「最近事件」將最新事件列在最上方。「全部紀錄」會依寫入順序列出最近一次連線嘗試的已辨識事件，每頁最多 13 筆，可按「下一頁」或向下捲動。未連線時，主面板會縮短，按「上次連線資訊」可回顧紀錄，不顯示過期的即時路由。

詳細資訊固定在主面板右側展開，開合時主面板留在原位。如果部分資訊超出螢幕，按住任一面板的標題、文字或空白處往左拖，即可移動整組視窗。按主面板的「收合連線資訊」、詳細資訊右上角的 × 或 Esc 即可收合。系統匣執行期間，在同一螢幕重新開啟面板會沿用拖曳後的位置。

「目前傳輸」依 OpenConnect 的隧道事件判讀，資料不足時顯示「待確認」。若原本選了 ESP 優先，後來因 ESP 連線失敗而改走 HTTPS，主面板會標示「自動切換」。

「校網路由」顯示 VPN 的分流網段、網路介面和選路狀態。例如「區域連線（21）」代表 Windows 中名為「區域連線」的網卡，括號內的編號可與 [Get-NetRoute](https://learn.microsoft.com/en-us/powershell/module/nettcpip/get-netroute) 的 `InterfaceIndex` 核對。名稱過長時會縮短名稱並保留完整編號。查不到名稱時只顯示編號，兩者都無法確認時顯示「—」。

系統匣只依分流網段檢查本機路由，無須指定應用程式或遠端主機。若要排查某台主機的連線問題，可[手動查詢該 IP 的路由](#手動查詢主機路由)。

### 管理員權限

請用一般權限開啟 `AutoVPN.exe`。開機常駐、查看日誌、設定帳密及到期提醒都不會要求提權。第一次手動連線、重連、中斷或修復路由時，Windows 會要求授權。這時會啟動同一份 `AutoVPN.exe` 的管理員控制程序，工作管理員可能看到兩個程序，系統匣仍只有一個圖示。

| 操作 | 結果 |
| --- | --- |
| 取消 Windows 授權 | 取消這次操作，保留既有 VPN，不自動再問，也不啟動登入冷卻。 |
| 同意授權 | 控制程序確認 Windows 使用者和工作階段，再顯示操作確認。此時尚未登入。預設選「否」。 |
| 選單顯示「管理員權限已啟用」 | 後續手動操作仍須逐次確認，控制程序有效時免再同意 UAC。重連會中斷 SSH 等連線。 |
| 釋放管理員權限 | 結束控制程序，保留系統匣。下次管理 VPN 時重新授權。 |
| 結束系統匣（保留 VPN） | 同時結束控制程序。獨立運作的 VPN 監控與路由監控仍保留所需權限和原有重連規則。重新開啟只讀取現況。 |

管理員控制程序只接受連線、重連、中斷、修復路由，以及移除前停止 VPN 並核對路由清理這五種操作。個人資料與程式檔案一律由一般權限程序處理。要求逾時、連線身分改變或通訊中斷時，不會自動補送指令。**未收到結果時，原操作可能已經執行**，請先確認選單狀態與日誌。

請以同一個 Windows 帳戶授權。使用其他管理員帳戶無法解密原帳戶的 VPN 憑證，系統匣會停止操作。重連前也會在本機檢查憑證能否讀取，失敗時保留原連線。這項檢查無法確認學校是否接受密碼。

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

### 移除目前的綠色版

**v1.3.0 起的綠色版**

右鍵點選系統匣盾牌，選「移除 AutoVPN…」，或雙擊同一資料夾的 `Remove_AutoVPN.bat`。兩個選項預設都不勾選，按 Enter 預設取消。開啟預覽不需授權、不斷線、不刪檔。選擇模式後，請核對資料夾路徑和「將移除」「將保留」「需要處理」三份清單。

| 模式 | 確認後會處理的項目 |
| --- | --- |
| 僅清除個人資料 | 移除指向這一份的啟動捷徑、已儲存的帳密、偏好設定、日誌及核對過的監控紀錄。結束系統匣，保留程式及連線工具。 |
| 完整移除 | 一併移除符合內嵌發行清單的程式檔案及隨附的 OpenConnect，等系統匣退出後再移除 `AutoVPN.exe`。只有清空的專屬資料夾才會移除。 |

兩種模式都可以勾選「保留連線日誌」。**資料會直接刪除，請先備份需要保留的內容。** 自行加入或修改的程式檔案、其他副本、系統安裝的 OpenConnect 和共用驅動程式都會保留。保留日誌或其他檔案時，資料夾也會留下。

若「完整移除」無法選取，請確認使用的是完整綠色包，且解壓縮位置在 Git 工作目錄以外。Git 工作目錄和一般開發建置只開放「僅清除個人資料」，避免刪到原始碼。

**若這份 VPN 正在連線，兩種模式都會先中斷 VPN。** 請先儲存 SSH、遠端桌面等工作。只有需要停止 VPN 或清理路由時才需管理員確認。取消授權會取消操作。若路由清理失敗，程式會保留復原檔案，不會為了清理而登入或重連。

如有檔案被占用或中途改動，請查看結果清單，解除占用後重新預覽。若 BAT 已移除而 EXE 還在，可從該資料夾執行 `.\AutoVPN.exe --remove`。若設定檔已移除，程式會保留無法核對的帳密和日誌。詳見[移除機制與保護範圍](docs/removal-design.md)。

**v1.2.0 等沒有移除選單的版本**

1. 先儲存 SSH、遠端桌面等工作。若這份 AutoVPN 正在連線，選「中斷連線」或執行 `Stop_VPN.bat`，等待路由清理完成。只結束系統匣會讓 VPN 繼續運作。如果清理失敗，請保留程式和路由紀錄，先查看[路由清理說明](#斷線與重連時的路由清理)。
2. 取消勾選「登入 Windows 時啟動系統匣」，再結束系統匣。若程式已刪除，可在檔案總管開啟 `shell:startup`，確認 `NTUT AutoVPN.lnk` 的目標是要移除的那一份才刪除。
3. 確認解壓縮的資料夾只放這份軟體，並決定是否要保留帳密、偏好和日誌，再移除該副本。若使用 Git 工作目錄或與其他檔案共用資料夾，請勿整個刪除。無須移除系統上的其他 VPN 或共用驅動程式。

## 登入與重連規則

服務以無 BOM 的 UTF-8 寫入一行密碼，接著關閉標準輸入。OpenConnect 使用非互動模式，不會由腳本自動補送第二行密碼。

驗證失敗後請先查看 `vpn_history.log`。用「設定帳密」修正本機資料不會登入，也不會解除校方鎖定。請勿反覆按「連線」、「重新連線」或執行 `Start_VPN.bat`。若其他裝置仍持續嘗試，鎖定時間可能延長到數小時。

| 情況 | 服務行為 |
| --- | --- |
| 初次驗證失敗、收到 HTTP 512 或要求額外輸入 | 停止，不重試。 |
| 60 秒內未收到 `Configured as …, with SSL` | 停止，避免把仍在執行的程序誤判為已連線。 |
| 確認建立隧道後未滿 30 秒就結束 | 停止，避免短時間反覆登入。 |
| 路由清理失敗或等待逾時 | 取消自動重連。下一次啟動若仍無法確認舊路由已清理，會在送出帳密前停止。 |
| 隧道維持至少 30 秒後中斷，且未偵測到驗證或路由檢查錯誤 | 預設等待 5 秒後重連一次。重連失敗就停止。 |

重連延遲可在 [config/config.ps1](config/config.ps1) 的 `Config_ReconnectDelaySeconds` 調整。調整延遲不會讓登入失敗觸發重試。

### 排查串流短暫中斷

即使 OpenConnect 程序一直在執行，底層連線仍可能重建。請在 `vpn_history.log` 找到中斷前後的 `OpenConnect event`，用本機時間比對串流紀錄。診斷會記錄啟動模式、已辨識的事件、閘道 IPv4 與連接埠及計時設定，不保存 OpenConnect 原始輸出。

| 事件 | 如何判讀 |
|---|---|
| `Tunnel timeout`、`HIP interval` | 伺服器下發的隧道逾時及主機狀態檢查間隔，單位為分鐘。與帳號驗證到期時間分開判讀。 |
| `HIP check due`、`Rekey due` | 到了主機狀態檢查或換鑰時間。[OpenConnect 9.12](https://gitlab.com/openconnect/openconnect/-/blob/v9.12/gpst.c) 在 HTTPS 模式下可能因此重建連線。 |
| `GPST peer timeout`、`ESP peer timeout` | 對端未按時回應。單憑這筆紀錄無法判定是哪一段網路出問題。 |
| `TLS read error`、`TLS write error`、`Reconnect failed` | 加密連線讀寫或內部重連失敗。 |
| `HTTPS connected` | 隧道首次建立後又有 HTTPS 連線建立，可能是控制請求。仍需比對串流主機恢復時間。 |

這些事件不會觸發 AutoVPN 額外登入或修復路由。若 OpenConnect 未輸出相符的英文訊息，日誌可能沒有對應事件。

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

### 手動查詢主機路由

如需確認 Windows 會選擇哪條路徑，在 PowerShell 執行以下指令並輸入目標主機的 IPv4 位址。檢查 `InterfaceAlias` 和 `DestinationPrefix` 是否指向預期的 VPN 介面與校網網段。[Find-NetRoute](https://learn.microsoft.com/en-us/powershell/module/nettcpip/find-netroute) 只查詢路由，不會重新登入 VPN 或將主機位址寫入 AutoVPN 設定。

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
| `Ignoring stale VPN monitor PID` | 舊的程序編號已由其他程式使用。AutoVPN 會自動略過這筆紀錄，請查看後續日誌確認連線結果。 |
| 啟動後沒有新日誌 | 檢查權限提示、資料夾寫入權限和 `bin\openconnect.exe`。若安裝失敗，請參閱[安裝指南](https://github.com/yokito0305/NTUT_AutoConnectVPN/blob/v1.5.1/setup/README.md)。 |
| 右鍵選單找不到「移除 AutoVPN…」 | 可能仍在執行舊版。先選「結束系統匣（保留 VPN）」，再從要管理的資料夾開啟新版。開啟其他副本不會接管原副本的連線。 |
| 程式檔案缺少或版本不符 | 請重新完整解壓縮同一版本。自行修改 `config\config.ps1` 或程式腳本後，需用原始碼重新編譯系統匣。 |

### 為什麼相同帳密在部分 Windows 電腦上會失敗？

在系統字碼頁為 UTF-8（65001）的測試環境中，Windows PowerShell 5.1 建立子程序時會在密碼前寫入 BOM（`EF BB BF`）。離線測試重現了接收端讀到額外字元的情況，即使假密碼只包含 ASCII 字元也會發生。

修正後，服務會在建立程序前指定無 BOM 的 UTF-8。Windows PowerShell 5.1 會在啟動後還原原本的主控台輸入編碼。使用者不必變更 Windows 系統字碼頁或重新編譯 OpenConnect。此修正已在 Windows PowerShell 5.1 搭配 OpenConnect 9.12 的環境中成功建立 NTUT VPN 隧道。其他驗證錯誤仍須依日誌判斷。

## 本機檔案與隱私

- `vpn_cred.xml` 包含帳號和加密後的密碼。請在同一台電腦上使用相同的 Windows 帳戶。更換電腦或帳戶時請重新設定。
- `vpn_history.log` 記錄連線狀態。回報問題時只附必要的片段，先遮蔽帳號、主機名稱和其他識別資訊。
- 新事件逐筆追加到日誌檔尾。啟動新的監控服務時，若日誌超過 1 MiB，會將它移到 `vpn_history.previous.log`，取代上一份備份。連線中或背景重連時不會切檔，因此容量可能暫時超過門檻。若無法輪替，服務仍會繼續啟動。移除時勾選「保留連線日誌」可同時保留這兩份檔案。
- `AutoVPN.ini` 存放提醒、預估時限、圖示偏好和下次連線模式（`transport=EspPreferred` 或 `transport=HttpsOnly`），不含帳密。新版會忽略舊版的主機位址，下一次儲存偏好時會移除該欄位。
- 請勿上傳憑證、密碼或完整的驗證流量。

## 開發與測試

系統匣程式使用 64 位元 Windows 的 .NET Framework 4.8 內建 C# 編譯器。重新編譯前先結束系統匣，VPN 可繼續運作。以下指令依序產生根目錄的 `AutoVPN.exe` 並執行離線檢查。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tray\build.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tray\build.ps1 -Test
```

請先備妥完整的 `bin\` 再編譯。系統匣版連線需要本機的 `openconnect.exe` 和 `vpnc-script-win.js`。編譯時會把 `config\config.ps1`、管理 VPN 所需腳本與 OpenConnect 相依檔的 SHA-256 寫入 EXE。檔案缺少或內容不符時會停止相應操作。這項檢查只能辨識檔案是否符合建置時的版本，請只使用可信來源的套件和原始碼。

若要修改這些檔案，請先在方便時中斷 VPN，再確認修改內容並重新編譯。由新版系統匣啟動的監控會保留檔案的讀取鎖，直到監控結束。一般的 `AutoVPN.ini`、帳密及日誌更新不需要重新編譯。

要建置支援完整移除的綠色包，請先備妥 OpenConnect 9.12 的 `bin\`，並將 `-PortableDirectory` 指向 **Git 工作目錄以外、尚不存在** 的新資料夾。建置只複製指定的發行檔案並把相對路徑及 SHA-256 嵌入 EXE，不會複製帳密、日誌或捷徑，也不會上傳 GitHub。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tray\build.ps1 -PortableDirectory "$env:TEMP\NTUT-AutoVPN-portable"
```

另有選用的 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tray\build.ps1 -TestElevation`。請在一般權限的終端機執行。它會要求一次真正的 Windows UAC 授權，測試程序會拒絕兩次模擬操作，再檢查能否正常退出。這個測試不讀取 VPN 帳密，也不啟動 VPN。

在專案根目錄使用 Windows PowerShell 5.1 和 Pester 3.4.0 執行離線測試。測試使用假帳密和本機替身，涵蓋密碼位元組、延遲驗證失敗、逾時與重連停止條件。

```powershell
Import-Module Pester -RequiredVersion 3.4.0
Invoke-Pester -Script ./test
```

- [測試說明](https://github.com/yokito0305/NTUT_AutoConnectVPN/blob/v1.5.1/test/TEST_SUITE.md) · [設定參考](config/README.md) · [快速設定](config/QUICKREF.md)
- [OpenConnect 官網](https://www.infradead.org/openconnect) · [NTUT VPN 入口](https://vpn.ntut.edu.tw) · [回報問題](https://github.com/yokito0305/NTUT_AutoConnectVPN/issues)

AutoVPN 採用 [MIT 授權條款](LICENSE)。綠色包隨附的 OpenConnect 授權文件位於 `bin\COPYING`。
