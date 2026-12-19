# NTUT AutoVPN

在 Windows 上使用 OpenConnect 和 PowerShell 連線到臺北科技大學 VPN。預設採用 GlobalProtect 協定，連線建立後由背景服務監控。

> **登入失敗三次可能導致 IP 被封鎖。** 若啟動後沒有看到視窗，請先查看 `vpn_history.log`。每次手動執行 `Start_VPN.bat` 都可能再次送出帳密，請勿連續點擊。

## 快速開始

### Windows 64 位元完整包（建議）

從 [GitHub Releases](https://github.com/yokito0305/NTUT_AutoConnectVPN/releases/latest) 下載 `NTUT_AutoVPN_v1.0.1.zip`，完整解壓縮至可寫入的資料夾。內含 OpenConnect 9.12、相依檔案與路由監控腳本，無須另外下載 `openconnect-core-win64.zip` 或執行 `Setup.bat`。

**從舊版升級**時，請先結束舊版服務，再將新版解壓縮至新資料夾。請勿混用不同版本的 `src` 和 `bin`。若想核對下載檔案，在下載目錄執行下列指令，將輸出與同一版的 `SHA256SUMS.txt` 比對。

```powershell
Get-FileHash .\NTUT_AutoVPN_v1.0.1.zip -Algorithm SHA256
```

### 從原始碼安裝

Git 儲存庫和 GitHub 自動產生的 Source code 壓縮檔不含 OpenConnect。在 PowerShell 執行以下指令，安裝程式會下載 OpenConnect 至 `bin\` 並檢查設定。

```powershell
git clone https://github.com/yokito0305/NTUT_AutoConnectVPN.git
cd NTUT_AutoConnectVPN
.\Setup.bat
```

### 第一次連線

1. 執行 `Set_VPN_Credential.bat`，輸入學校 VPN 帳號與密碼。密碼輸入時會隱藏。這一步只在本機儲存，**不會向學校驗證帳密**。
2. 視窗可能在輸入後立即關閉。確認專案目錄下的 `vpn_cred.xml` 已建立或更新，再執行一次 `Start_VPN.bat` 並同意系統管理員權限要求。
3. 查看 `vpn_history.log` 最新一筆啟動紀錄。`VPN tunnel established.` 代表隧道已建立。若仍無法使用校內服務，請接著查看路由檢查結果。

也可以直接執行 `Start_VPN.bat`。若沒有可用的憑證，服務會開啟設定視窗，儲存完成後接著登入，無須再次啟動。

## 日常操作

| 批次檔 | 用途 |
| --- | --- |
| `Start_VPN.bat` | 在背景啟動服務。已有監控服務或 OpenConnect 程序時，略過新登入。 |
| `Check_VPN.bat` | 查看 OpenConnect 程序與執行時間。請搭配日誌確認隧道是否建立。 |
| `Stop_VPN.bat` | 停止監控服務及所有 OpenConnect 程序。若有其他 OpenConnect 連線，也會一併中斷。 |
| `Set_VPN_Credential.bat` | 更新本機帳密，服務下次啟動時讀取。 |

## 登入與重連規則

服務以無 BOM 的 UTF-8 寫入一行密碼，接著關閉標準輸入。OpenConnect 使用非互動模式，不會由腳本自動補送第二行密碼。

| 情況 | 服務行為 |
| --- | --- |
| 初次驗證失敗、收到 HTTP 512 或要求額外輸入 | 停止，不重試。 |
| 60 秒內未收到 `Configured as …, with SSL` | 停止，避免把仍在執行的程序誤判為已連線。 |
| 確認建立隧道後未滿 30 秒就結束 | 停止，避免短時間反覆登入。 |
| 隧道維持至少 30 秒後中斷，且未偵測到驗證或路由檢查錯誤 | 預設等待 5 秒後重連一次。重連失敗就停止。 |

重連延遲可在 [config/config.ps1](config/config.ps1) 的 `Config_ReconnectDelaySeconds` 調整。調整延遲不會讓登入失敗觸發重試。

## Windows 校網路由

部分 Windows 電腦在建立隧道後，仍會將校網流量送往原本的預設閘道。服務會依 OpenConnect 回報的 IPv4 位址辨識 VPN 介面，查看該介面上以隧道自身位址為下一跳的分流路由。選路檢查只查詢 Windows 路由表，不會連線到任何指定的校內主機。

如果 Windows 選到了其他網卡上更廣的路由，服務會把原網段分成兩半，只為選路異常的部分加入更明確的直連路由。例如，原本的 `/16` 可由兩條 `/17` 涵蓋。這項修正適用於 `/8` 至 `/30` 的 IPv4 分流路由，保留原路由、預設閘道及 VPN 伺服器的 `/32` 例外。

| 日誌 | 含義 |
| --- | --- |
| `Verified temporary VPN routes` | Windows 已選用新增的直連路由。個別服務是否可用仍須另行確認。 |
| `No eligible split route requires repair` | 沒有符合修正條件的路由，未修改設定。 |
| `Route check failed` | 檢查或修正失敗，停止自動重連，請先查看本次日誌。 |

`Watch_VpnRoutes.ps1` 會隨這次 OpenConnect 程序結束而清理新增的路由。這些路由只存於 ActiveStore，每 30 秒續期一次。若監控程序意外中止，路由會在最後一次續期後 90 秒內失效。更新時請一起保留 `src/Watch_VpnRoutes.ps1` 和 `src/lib/vpn_routes.ps1`。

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
- 請勿上傳憑證、密碼或完整的驗證流量。

## 開發與測試

在專案根目錄使用 Windows PowerShell 5.1 和 Pester 3.4.0 執行離線測試。測試使用假帳密和本機替身，涵蓋密碼位元組、延遲驗證失敗、逾時與重連停止條件。

```powershell
Import-Module Pester -RequiredVersion 3.4.0
Invoke-Pester -Script ./test
```

- [測試說明](test/TEST_SUITE.md) · [設定參考](config/README.md) · [快速設定](config/QUICKREF.md)
- [OpenConnect 官網](https://www.infradead.org/openconnect) · [NTUT VPN 入口](https://vpn.ntut.edu.tw) · [回報問題](https://github.com/yokito0305/NTUT_AutoConnectVPN/issues)

本專案採用 [MIT 授權條款](LICENSE)。
