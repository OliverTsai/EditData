# GameTrainer

這是一個只用於本專案 `TestGame` 的 Windows 記憶體讀寫與測試欄位搜尋示範。

- `TestGame` 配置初始值為 `100` 的金幣，顯示程序 PID 與位址，並提供 First Scan 所用的本機測試欄位。
- `GameTrainer` 確認目標是對應建置輸出的 `TestGame.exe`。手動模式將指定位址的 32 位元整數改為 `9999` 並回讀驗證。選取模式可以搜尋 TestGame 提供的欄位。
- `GameTrainer.WinForms` 提供本機目標選取、初搜、次搜、確認修改、回讀、鎖定及重新定位。

## 需求

- Windows 10/11
- .NET SDK 10
- 兩個程式以相同權限層級執行（一般情況下都用普通終端機即可）

## 建置

在 `D:\TOOL\GameTrainer` 開啟 PowerShell：

```powershell
dotnet build .\GameTrainer.sln
```

## 執行與驗證

### WinForms 圖形介面

先建置方案。從專案根目錄開兩個終端機視窗，在第一個啟動 TestGame。

```powershell
dotnet run --no-build --project .\TestGame\TestGame.csproj
```

在第二個視窗啟動 GameTrainer 的圖形介面。

```powershell
dotnet run --no-build --project .\GameTrainer.WinForms\GameTrainer.WinForms.csproj
```

1. 在左側選取 TestGame 顯示的 PID。搜尋值輸入 `100`，按「初次搜尋」，畫面應列出金幣與干擾欄位 A，共兩筆。
2. 在 TestGame 輸入 `spend`，確認金幣變成 `99`。回到同一個 GameTrainer 視窗，搜尋值輸入 `99`，按「再次搜尋」。畫面應只留下 `coins`。
3. 修改值輸入 `4321`，按「預覽修改」。對照畫面上的原值與新值，再按「確認修改」。圖形介面和 TestGame 都會顯示回讀 `4321`。

完成次搜並確認唯一候選是金幣後，可填入鎖定值並按「鎖定金幣」。按「停止鎖定」後，TestGame 可以繼續扣減金幣。重啟 TestGame 後，按「重新整理」、選取新 PID，再按「重新定位金幣」。

### 命令列示範

1. 在第一個 PowerShell 視窗啟動測試遊戲：

   ```powershell
   dotnet run --project .\TestGame\TestGame.csproj
   ```

2. 記下它顯示的 `PID` 與 `金幣位址`。位址每次執行都可能不同，請使用當次顯示的值。例如：

   ```text
   PID: 12345
   金幣位址: 0x1ABCDEF0123
   金幣初始值: 100
   ```

3. 保持 `TestGame` 執行，整行複製它顯示的 `dotnet run` 指令，貼到工作目錄同為專案根目錄的第二個 PowerShell 視窗。也可以手動輸入當次的 PID 與位址。

   ```powershell
   dotnet run --project .\GameTrainer\GameTrainer.csproj -- 12345 0x1ABCDEF0123
   ```

4. `GameTrainer` 預期顯示：

   ```text
   目前金幣: 100
   修改完成: 100 -> 9999
   ```

   第一個視窗中的 `TestGame` 也會顯示：

   ```text
   偵測到金幣變更: 100 -> 9999
   ```

5. 回到第一個視窗按 `Ctrl+C` 結束測試遊戲。

## 搜尋與選取 TestGame

保持同一建置配置的 TestGame 執行，在另一個 PowerShell 視窗從專案根目錄啟動選取模式。

```powershell
dotnet run --project .\GameTrainer\GameTrainer.csproj -- --targets
```

清單會顯示已登記的本機 TestGame 的 PID 和執行個體識別碼。輸入清單中的 PID 即可選取，輸入 `r` 重新整理，輸入 `q` 離開。選取只在這次工作階段有效，且不會讀寫金幣。目標退出後，下次重新整理或選取時會清除舊選取。

### 第一次搜尋（First Scan）

選取剛啟動的 TestGame 後，在同一個選取畫面輸入 `scan 100`。預期出現 `coins`（金幣）和 `decoy-100`（干擾欄位 A）兩筆。輸入 `scan 99` 會顯示 `decoy-99`（干擾欄位 B）一筆，輸入 `scan 42` 會顯示零筆。

每次 First Scan 都會重新取得當下由 TestGame 提供的三個欄位，比對有號 32 位元整數的精確值。空白或超出範圍時，畫面會顯示錯誤。搜尋結果只包含欄位識別碼、名稱與數值，操作全程唯讀。

### 再次篩選與修改（Next Scan）

1. 重新建置兩個程式，啟動新的 TestGame 並在 GameTrainer 選取它。在 GameTrainer 輸入 `scan 100`，確認金幣和干擾欄位 A 都列在候選中。
2. 在同一個 TestGame 的視窗輸入 `spend`，確認金幣變成 `99`。
3. 回到 GameTrainer 輸入 `next 99`。預期只留下金幣 `coins`。值原本就是 `99` 的干擾欄位 B 不在上一輪的候選內。
4. 輸入 `set 9999` 預覽修改，再輸入 `confirm`。GameTrainer 和 TestGame 會各自顯示回讀值 `9999`。在確認前可輸入 `cancel`。

每次 `next` 只重查上一輪尚存的候選。還有多筆時，可在 TestGame 調整數值後再執行 `next`。零筆、切換目標或確認前金幣已變動時，請用 `scan` 建立新候選。TestGame 的 `spend-both` 可同時降低金幣及干擾欄位 A，用來重現多筆候選。

### 鎖定金幣（Freeze Value）

1. 在新啟動的 TestGame 依前一節操作 `scan 100`、`spend`、`next 99`，確認唯一候選是金幣。
2. 在 GameTrainer 輸入 `freeze 120`。回到 TestGame 輸入 `spend`，金幣會維持 `120`。輸入 `spend-both` 時，仍可降低干擾欄位 A。
3. 在 GameTrainer 輸入 `stop`。再到 TestGame 輸入 `spend`，金幣會降為 `119`。

GameTrainer 會顯示目前的鎖定狀態。鎖定中重複輸入 `freeze` 會保留原值，選取模式的一次金幣修改須等鎖定停止後才可使用。切換目標或離開 GameTrainer 時會解除舊鎖定；TestGame 結束後，可輸入 `r` 刷新清單和狀態。

### 重啟後重新定位金幣（Pointer／動態位置）

1. 在 GameTrainer 選取本機 TestGame，輸入 `locate coins`，確認顯示當次金幣值。
2. 結束 TestGame，再用下列指令啟動另一個測試配置。TestGame 會顯示本次 PID 和金幣測試位址。

   ```powershell
   dotnet run --project .\TestGame\TestGame.csproj -- --alternate-layout
   ```

3. 在 GameTrainer 輸入 `r`，選取新 PID，再輸入 `locate coins`。檢查當次顯示的金幣值，輸入 `set 4321` 預覽，再輸入 `confirm`。兩個程式應顯示回讀值 `4321`。

可用 TestGame 的 `hide-coins` 暫停公開金幣欄位。GameTrainer 會拒絕定位和確認修改。用 `show-coins` 恢復後，請重新輸入 `locate coins`。已失效的修改預覽無法確認。

## 本機回歸驗收

請使用 Windows 上的 PowerShell 7 和 .NET SDK 10，從專案根目錄執行下列指令。

```powershell
pwsh -NoProfile -File .\tests\Invoke-V01Acceptance.ps1
```

[回歸腳本](./tests/Invoke-V01Acceptance.ps1) 會在儲存庫外的獨立暫存工作樹重建方案，只使用本次啟動的 TestGame 驗證 10 項 `V01-*` 案例。輸出包含每項判定、實際訊息、實際與預期結束碼。全部通過時腳本回傳 `0`，任何案例失敗、受阻或清理失敗則回傳 `1`。

加上 `-IncludeV02`，可同時執行 v0.2 的可複製命令、程序選取及無效目標案例，共 13 項。

```powershell
pwsh -NoProfile -File .\tests\Invoke-V01Acceptance.ps1 -IncludeV02
```

加上 `-IncludeV03` 可驗收 v0.3 的 First Scan，並重跑 v0.1、v0.2，共 15 項。

```powershell
pwsh -NoProfile -File .\tests\Invoke-V01Acceptance.ps1 -IncludeV03
```

加上 `-IncludeV04` 可執行 Next Scan 驗收與前三版回歸，共 17 項。

```powershell
pwsh -NoProfile -File .\tests\Invoke-V01Acceptance.ps1 -IncludeV04
```

加上 `-IncludeV05` 可執行 Freeze Value 驗收與前四版回歸，共 19 項。

```powershell
pwsh -NoProfile -File .\tests\Invoke-V01Acceptance.ps1 -IncludeV05
```

加上 `-IncludeV06` 可執行重啟重新定位、失效識別碼與前五版回歸，共 21 項。

```powershell
pwsh -NoProfile -File .\tests\Invoke-V01Acceptance.ps1 -IncludeV06
```

在 Windows 桌面工作階段執行 `-IncludeV10`，可重跑前六版及實際視窗驗收，共 24 項。

```powershell
pwsh -NoProfile -File .\tests\Invoke-V01Acceptance.ps1 -IncludeV10
```

## 常見問題

- `無法開啟 TestGame 程序`：確認 PID 是目前仍在執行的 `TestGame`，且兩個終端機使用相同權限層級。
- `目標程序已結束`：重新啟動本專案的 `TestGame`，使用新顯示的 PID 與金幣位址。
- `目標不是本專案的 TestGame` 或無法確認路徑：請按上述 `dotnet run --project` 方式，或從同一配置的對應建置輸出啟動 `TestGame.exe`。其他位置的同名執行檔，以及用 `dotnet TestGame.dll` 啟動的程序都會被拒絕。
- `讀取金幣失敗`：確認位址完整複製自同一次執行中的 `TestGame`；重新啟動後必須改用新位址。
- `無法讀取搜尋欄位` 時，確認已重建方案，並以相同帳號與權限層級重新啟動對應建置中的兩個程式。

## 使用範圍

此專案只應搭配自己建立、自己執行的 `TestGame` 學習 Windows 程序記憶體 API。請勿用於未獲授權的程式、連線遊戲或反作弊環境。
