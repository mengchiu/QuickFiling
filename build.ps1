$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
  $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
  if (-not (Test-Path -LiteralPath $csc)) { throw 'Windows .NET Framework C# compiler not found.' }
  & $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /out:QuickFiling.exe /win32icon:quickfiling.ico /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.VisualBasic.dll QuickFiling.cs
  if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
} finally { Pop-Location }