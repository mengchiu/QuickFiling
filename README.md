# QuickFiling

Windows 桌面檔案快速分流工具。直接執行 QuickFiling.exe；不需安裝 Python、Visual Studio 或額外 SDK。適用於有 .NET Framework 的 Windows 10/11。

- 只列目前 Windows 桌面的第一層一般檔案，最後修改時間由新到舊。
- 透過 Browse 選擇或貼上目的地；移動檔案、保存常用目的地，下一檔自動反白。
- 1–9 熱鍵、Open、Delete (資源回收筒)、Skip、Undo (最近一次移動)、管理目的地。
- 同名時比較兩個檔案的修改時間與大小，選擇取代、保留兩個或取消。Delete 的還原由 Windows 資源回收筒操作。
- 本備份不包括使用者桌面上的檔案、目的地設定或任何工作資料。

## Build

Windows PowerShell，在此資料夾執行 build.ps1，即使用既有 .NET Framework C# 編譯器建置原生 EXE。備份包含已編譯的 EXE 及 ICO、C# 原始碼。