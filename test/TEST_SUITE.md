# AutoVPN 單元測試文檔

## 測試覆蓋概覽

| 測試檔案 | 測試數量 | 狀態 | 用途 |
|---------|--------|------|------|
| `AutoVPN_Service.Tests.ps1` | 39 | ✅ 通過 | 連線模式、VPN 監控、PID 重用、隧道診斷、管理員程序交接、檔案驗證及登入保護 |
| `Check_VPN_Status.Tests.ps1` | 2 | ✅ 通過 | VPN 狀態查詢與多進程處理 |
| `Set_VPN_Credential.Tests.ps1` | 3 | ✅ 通過 | 本機憑證儲存與輸入驗證 |
| `Stop_VPN_Logic.Tests.ps1` | 3 | ✅ 通過 | VPN 停止邏輯與程序身分檢查 |
| `VpnCommon.Tests.ps1` | 6 | ✅ 通過 | 共用函式、日誌追加與啟動時輪替 |
| `VpnRoutes.Tests.ps1` | 14 | ✅ 通過 | 預設校網直連路由、選路與衝突保護 |
| `VpnRouteReadiness.Tests.ps1` | 12 | ✅ 通過 | 位址與分流路由延遲、逾時、程序退出和日誌 |
| `VpnCleanup.Tests.ps1` | 20 | ✅ 通過 | 模擬直連路由續期、清理、異常退出與舊紀錄復原 |
| `TrayAction.Tests.ps1` | 8 | ✅ 通過 | 模擬中斷、重連模式交接、憑證無法解密、修復、清理逾時與程序身分變更 |
| `Removal.Tests.ps1` | 10 | ✅ 通過 | 移除前的程序歸屬、停止順序、清理失敗、路由租期與 BAT 入口 |
| **Pester 合計** | **117** | **✅ 全部通過** | - |

### 系統匣測試

在專案根目錄執行 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tray\build.ps1 -Test`。獨立的 `Tray.Tests.cs` 使用模擬日誌檢查連線狀態、到期時間、提醒去重、選單保護及圖示，再離屏繪製面板。

選路測試使用模擬的本機位址和路由表，涵蓋同張網卡殘留舊下一跳、來源 IP 不符、預設閘道、部分網段修復、缺少直連路由和前次連線的舊紀錄。僅憑「未新增路由」的日誌不能判定正常。

自啟測試會在暫存資料夾操作真正的 Windows 捷徑，檢查選單預設值、目標程式、參數、工作目錄、取消自啟、切換版本與同名檔案保護。測試完成後會移除測試捷徑，不會修改使用者的啟動資料夾。

`Admin.Tests.cs` 使用同一個測試執行檔的兩個一般權限程序，透過本機 Named Pipe 驗證請求順序、逾時、取消、重複操作、連線變更、權限釋放及回覆遺失。PowerShell 交接測試只執行暫存目錄內的替身腳本。限制跨程序通訊的沙箱可能阻擋 Named Pipe 測試。

`Removal.Tests.cs` 以暫存檔案、專用互斥鎖及模擬連線狀態檢查移除預覽、捷徑、保留日誌、Git 工作目錄、PID 重用、路由清理失敗、鎖定與替換檔案、部分完成後重跑等情境。

`Transport.Tests.cs` 驗證偏好持久化、舊設定相容性、管理員確認和連線參數一致，以及傳輸事件判讀。測試確認讀取舊設定時不會改寫檔案，儲存偏好時不再寫入個人主機位址。`Tray.Tests.cs` 另檢查校網選路只使用 VPN 分流網段推算的位址。

介面測試使用五種縮放比例和窄螢幕模擬選單收合、連線、重連、事件翻頁及忙碌狀態。模擬螢幕高度會配合 Windows 視窗高度上限，並檢查詳細面板能完整放入視窗。另檢查未連線版面、拖曳邊界、重新開啟的位置，以及右側資訊超出螢幕後能否拖回。開合時會監測視窗移動、縮放和主面板顯示狀態，並確認收合後右側區域不會攔截點擊。

`TrayMenu.Tests.cs` 以隱藏選單檢查連線前後可用的操作、管理員權限、倒數更新、子選單選取狀態和文字寬度。按鈕只呼叫測試替身，不會操作 VPN 或寫入使用者設定。`Tray.Tests.cs` 也會檢查 VPN 網路介面名稱、名稱缺漏和其他網卡接手流量時的顯示。

事件測試涵蓋最近四筆、完整紀錄順序、同秒事件、換頁、追加和開始新連線。移除預覽另檢查現用與上一份日誌能一起保留。所有系統匣測試共 559 項離線檢查，另有面板繪製測試。

版本檢查會驗證測試程序以 .NET Framework 4.8 為目標，並由 Windows 選擇 TLS 版本。測試用模擬回應檢查版本比較、排除草稿與預發版、取消和查詢限制，不會連上 GitHub。另測試從主頁和系統匣開啟更新視窗、保留已展開的詳細資訊，以及再次點選時恢復被 Windows 隱藏的視窗且不重複查詢。

移除視窗以模擬的 100%、125%、150%、175% 和 200% 縮放測試。檢查長路徑換行、預覽清單與按鈕分離、縮小視窗後仍能捲到底部，以及系統匣的兩行鎖定警告能完整顯示。測試使用隱藏視窗，不會按下移除按鈕或更動 Windows 顯示設定。

### 綠色包移除測試

在一般權限的 Windows PowerShell 執行 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\test\Check-Portable.ps1`。需有完整的 OpenConnect 9.12 `bin\` 與允許建立目錄連結的本機暫存目錄。

測試在暫存目錄建置綠色包，先核對 `AutoVPN.exe` 的目標為 .NET Framework 4.8，再唯讀核對兩個內嵌資源和套件檔案，最後將測試目錄中的 EXE 換成 `PortableProbe.cs` 專用進入點。使用假連線與假啟動資料夾，不會執行正常系統匣、OpenConnect、提權或登入。測試確認取消時不會刪檔，確認後先移除清單內的檔案，最後由獨立程序等待測試 EXE 退出再移除。使用者檔案、硬連結與目錄連結的目標必須保留。

### 選用的互動與現有連線測試

要確認實際的 HTTPS 連線，請直接啟動剛建置的 `AutoVPN.exe`，從系統匣選「檢查更新…」。確認「GitHub 最新正式版」符合[最新發行頁](https://github.com/yokito0305/NTUT_AutoConnectVPN/releases/latest)，並核對比對結果。這一步會查詢 GitHub，無須連上 VPN。

`-TestElevation` 是獨立的互動測試。從一般權限的 Windows PowerShell 執行時，會使用 `UacProbe.cs` 要求一次 UAC，核對提權後的使用者與程序，拒絕兩次模擬操作後結束。一般 `-Test` 不觸發 UAC。兩者都不會使用真實憑證或啟動 VPN。

若目前已有連線，可將 `-Test` 改為 `-Live`，額外唯讀檢查本機監控程序、OpenConnect 子程序、日誌及每個分流網段兩個範例位址的來源、網卡和下一跳。測試會比對面板狀態和本機選路結果，通過時面板仍可能顯示「待確認」。可加上 `-Preview "$env:TEMP\AutoVPN-preview.png"` 輸出面板。測試不會啟動 VPN 或傳送登入請求。

---

## 詳細測試清單

### 1. AutoVPN_Service.Tests.ps1 (39 個測試)

監控與系統匣都會檢查 PID 是否由其他程式或較晚啟動的 PowerShell 重用。測試另確認，原監控可能仍在執行時，服務會保留 PID 檔並在讀取帳密前停止。

系統匣模式新增四項檢查，涵蓋憑證無效時停止、監控保留已驗證檔案、檔案遭修改時釋放已取得的鎖，以及缺少驗證資料時停止。使用未命名測試鎖，避免干擾正在運作的監控。

#### 1.1 認證處理 (3 個測試)

| 測試名稱 | 測試對象 | 預期行為 | 驗證方式 |
|---------|---------|--------|--------|
| **returns null when no credential candidate exists** | `Load-Credential` | 當所有認證檔案不存在時返回 null | 驗證返回值為 null |
| **imports the first available credential file** | `Load-Credential` | 從多個候選檔案中載入第一個有效的認證 | 驗證返回路徑和使用者名稱 |
| **returns null when credential file is corrupted or invalid type** | `Load-Credential` | 無效或損壞的認證檔案返回 null | 驗證返回值為 null |

**目的**：確保認證載入邏輯的容錯能力

```powershell
# 測試範例
$result = Load-Credential -Candidates @('C:/nonexistent/path.xml')
$result | Should Be $null
```

---

#### 1.2 工作上下文管理 (2 個測試)

| 測試名稱 | 測試對象 | 預期行為 | 驗證方式 |
|---------|---------|--------|--------|
| **writes PID to specified file** | `Set-WorkingContext` | 將服務 PID 寫入指定檔案 | 驗證檔案存在且內容正確 |
| **changes working directory to specified path** | `Set-WorkingContext` | 變更當前工作目錄 | 驗證 `Get-Location` 返回正確路徑 |

**目的**：確保服務初始化的正確性

```powershell
# 測試範例
Set-WorkingContext -PidPath $testPidFile -WorkingDirectory $TestDrive
Test-Path $testPidFile | Should Be $true
```

---

#### 1.3 OpenConnect 操作 (2 個測試)

| 測試名稱 | 測試對象 | 預期行為 | 驗證方式 |
|---------|---------|--------|--------|
| **Start-OpenConnect returns object with Process and Started properties** | `Start-OpenConnect` | 返回包含 Process 和 Started 屬性的物件 | 驗證物件結構和屬性型態 |
| **Start-OpenConnect configures ProcessStartInfo correctly** | `Start-OpenConnect` | ProcessStartInfo 配置正確（重定向輸入、無視窗、不使用 ShellExecute） | 驗證所有配置設定 |

**目的**：確保 VPN 進程啟動的正確設定

```powershell
# 測試範例
$result = Start-OpenConnect -Executable 'cmd.exe' -Username 'user' -TargetServer 'vpn.test.com'
$result.Started | Should Be $true
$result.Process.StartInfo.RedirectStandardInput | Should Be $true
```

---

#### 1.4 認證資料檢索 (2 個測試)

| 測試名稱 | 測試對象 | 預期行為 | 驗證方式 |
|---------|---------|--------|--------|
| **returns credential data when valid credential exists** | `Get-CredentialData` | 返回包含認證物件和路徑的資料結構 | 驗證返回物件的屬性 |
| **prefers first valid credential when multiple exist** | `Get-CredentialData` | 多個認證存在時選擇第一個有效的 | 驗證使用者名稱和路徑匹配第一個 |

**目的**：確保認證檢索的優先順序正確

```powershell
# 測試範例
$result = Get-CredentialData -Candidates @($cred1Path, $cred2Path) -SetupScript $setupScript
$result.Credential.UserName | Should Be 'user1'
```

---

#### 1.5 路由紀錄交接、離線登入與重連保護（23 個測試）

測試會用 `Add-Type` 在 Pester 的暫存目錄編譯本機接收程式。它只讀取假密碼的位元組並輸出預設的測試訊息，不會連線 VPN。服務測試會模擬程序查詢、日誌寫入和狀態視窗。

- 驗證 UTF-8 無 BOM、單行輸入、啟動成功與失敗後還原編碼。
- 使用本機替身檢查僅 HTTPS 模式才加入 `--no-dtls`，並確認背景重連保留原模式、閘道紀錄只接受有效 IPv4 和連接埠。
- 比對 OpenConnect 內部連線事件、計時參數及不符合格式的訊息。確認日誌略過敏感內容，寫入失敗不會終止監控，內部重連不會重啟路由檢查。
- 模擬超過三秒才收到 HTTP 512、無法確認成功、啟動逾時，以及隧道建立後收到驗證錯誤。
- 檢查穩定連線才允許重連、短暫連線立即結束時停止，以及已有 OpenConnect 時不重複啟動。
- 檢查初次失敗只啟動一次、重連失敗不再啟動，並確認移除 PID 檔。
- 確認服務將隧道位址交給路由監控程序。若監控無法啟動或因等待逾時回傳非零退出碼，即使隧道曾穩定連線，也不會自動重新登入。
- 確認監控收到本次程序啟動時間和先前已存在的相符路由，並驗證清理檢查失敗時不會啟動登入程序。

---

### 2. Check_VPN_Status.Tests.ps1 (2 個測試)

#### 測試清單

| 測試名稱 | 測試對象 | 預期行為 | 驗證方式 |
|---------|---------|--------|--------|
| **handles disconnected and connected states** | `Show-VpnStatus` | 處理 VPN 斷開和連接的狀態 | 使用 Mock 驗證函式呼叫 |
| **handles multiple OpenConnect processes** | `Show-VpnStatus` | 正確顯示多個 OpenConnect 進程 | Mock 多個進程物件並驗證輸出 |

**目的**：確保 VPN 狀態查詢能正確處理單一和多進程情況

```powershell
# 測試範例
$mockProc1 = New-Object PSObject -Property @{Id = 111; StartTime = [DateTime]::Now}
$mockProc2 = New-Object PSObject -Property @{Id = 222; StartTime = [DateTime]::Now}
Mock -CommandName Get-Process -MockWith { @($mockProc1, $mockProc2) }
Show-VpnStatus -ProcessName 'openconnect'
```

---

### 3. Set_VPN_Credential.Tests.ps1（3 個測試）

- 在暫存目錄加密儲存假密碼並確認能讀回。
- 確認格式錯誤的帳號不會寫入檔案。
- 檢查設定流程不含線上驗證或重試迴圈。

---

### 4. Stop_VPN_Logic.Tests.ps1 (3 個測試)

#### 測試清單

| 測試名稱 | 測試對象 | 預期行為 | 驗證方式 |
|---------|---------|--------|--------|
| **logs missing PID files gracefully** | `Invoke-StopVpnLogic` | PID 檔案不存在時優雅地記錄錯誤 | 驗證日誌包含特定文字 |
| **stops the monitored pair then waits for cleanup** | `Invoke-StopVpnLogic` | 停止服務與所屬隧道後等待清理 | 檢查模擬事件順序 |
| **does not stop a foreign service or its tunnel when a PID is stale** | `Invoke-StopVpnLogic` | 當 PID 已被其他程序使用時取消操作 | 確認沒有終止任何程序 |

---

### 5. VpnCommon.Tests.ps1 (6 個測試)

四項輪替測試以暫存檔驗證首次啟動、1 MiB 邊界、只保留上一份、舊檔鎖定時仍能追加。服務測試另確認自動重連時不再輪替。

#### 測試清單

| 測試名稱 | 測試對象 | 預期行為 | 驗證方式 |
|---------|---------|--------|--------|
| **writes timestamped lines to the specified log file** | `Write-Log` | 將帶時間戳的日誌寫入檔案 | 驗證日誌內容包含訊息和日期格式 |
| **converts secure strings back to plaintext** | `SecureStringToPlainText` | 將加密的字串轉換回純文本 | 驗證轉換結果正確 |

**目的**：確保共用函式庫的核心功能正常運作

```powershell
# 測試範例
Write-Log -Message 'hello world' -LogPath $logPath
$content | Should Match 'hello world'
$content | Should Match '\d{4}-\d{2}-\d{2}'  # 日期格式

SecureStringToPlainText $secure | Should Be 'p@ssw0rd'
```

---

### 6. VpnRoutes.Tests.ps1（14 個測試）

北科校網測試涵蓋原本的 `/16` 已生效、選到同一張網卡的舊下一跳、位址或網卡不符、已有可用的 `/17`，以及與其他網卡或永久路由衝突的情況。

以測試用路由表取代 Windows 網路命令，檢查網段二分、健康路徑、其他網卡、主機例外與衝突處理。若新路由驗證失敗，測試會確認程式只回收自己建立的臨時項目，保留永久路由。

### 7. VpnRouteReadiness.Tests.ps1（12 個測試）

模擬手動重連時同一張網卡保留舊路由、新位址從尚未出現轉為 `Tentative` 和 `Preferred`，以及分流路由稍後才出現的情況。另測試查詢次數上限、重複位址、程序退出與 CIM 錯誤。用模擬程序和網路命令執行監控腳本，檢查成功與逾時的日誌及退出碼。

### 8. VpnCleanup.Tests.ps1（20 個測試）

以模擬隧道驗證兩條校網 `/17` 從建立、每 30 秒續期到斷線清理的順序。另模擬第二個半區選到錯誤來源 IP，確認程式撤回兩條新路由，停用自動重連。

使用暫存目錄、獨立互斥鎖和模擬程序執行路由監控腳本。測試只操作記憶體內的路由表，驗證連線前已存在的路由、永久路由、其他網卡和不同下一跳都受到保護。另測試暫時直連路由與分流路由的清理順序、舊紀錄復原、紀錄損壞、程序 ID 重用、移除失敗和期限保護。

### 9. TrayAction.Tests.ps1（8 個測試）

以隔離副本模擬中斷、手動重連和修復。重連前若無法解密憑證，舊隧道必須保留。重連前須先完成舊連線清理，若清理逾時則不得啟動新服務。

## 測試執行

從專案根目錄使用 Windows PowerShell 5.1 和 Pester 3.4.0 執行。測試僅使用本機替身，無須實際帳密或 VPN 連線。

```powershell
Import-Module Pester -RequiredVersion 3.4.0
Invoke-Pester -Script ./test

# 只執行登入安全測試
Invoke-Pester -Script ./test/AutoVPN_Service.Tests.ps1 -TestName 'AutoVPN_Service offline login safety'
```

測試通過代表本機輸入與重連條件符合預期。測試沒有驗證伺服器是否接受帳密，也未涵蓋所有版本的 OpenConnect 輸出格式。

## 測試維護指南

### 新增測試時

1. 確定測試所屬的功能區塊
2. 遵循命名規範：`It 'should [expected behavior]'`
3. 包含適當的註解說明測試目的
4. 驗證新測試不破壞現有測試
5. 更新本文檔

### 修改現有測試

1. 檢查是否有其他測試依賴該測試
2. 執行完整測試套件驗證
3. 更新本文檔中的測試清單

### 故障排除

如果測試失敗：

1. 檢查是否安裝了必要的依賴（Pester 3.4.0+）
2. 驗證 PowerShell 執行原則設定為 `Bypass`
3. 確保沒有正在執行的 VPN 進程影響測試
4. 檢查 `$TestDrive` 的寫入權限

---

## 參考資源

- [Pester 文檔](https://pester.dev/)
- [PowerShell 單元測試最佳實踐](https://docs.microsoft.com/en-us/powershell/scripting/learn/ps101/10-discovery-exercises)
- 項目 README：[README.md](../README.md)
