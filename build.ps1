$ErrorActionPreference='Stop'
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$md="$env:windir\System32\WinMetadata"
$refs=@('Windows.Foundation','Windows.Globalization','Windows.Graphics','Windows.Media','Windows.Storage') | ForEach-Object { "/r:$md\$_.winmd" }
$refs+=@('System.Runtime','System.Runtime.WindowsRuntime','System.Runtime.InteropServices.WindowsRuntime','System.ObjectModel') | ForEach-Object { "/r:$fx\$_.dll" }
$out=Join-Path $PSScriptRoot 'dist/v1.7.8'
New-Item -Force -ItemType Directory $out | Out-Null
$homeSources=@(foreach($name in 'HomePanel.cs','WorldFeed.cs','HomeLayout.cs') { $file=Join-Path $PSScriptRoot $name; if(Test-Path -LiteralPath $file -PathType Leaf){ $file } })
& "$fx\csc.exe" /nologo /langversion:5 /codepage:65001 /optimize+ /target:winexe "/win32icon:$PSScriptRoot\wftool.ico" /platform:x64 /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll @refs "/resource:$PSScriptRoot\market-items.tsv,RelicInfo.market-items.tsv" "/resource:$PSScriptRoot\rotation-schedule.tsv,rotation-schedule.tsv" "/out:$out\WfTool.exe" "$PSScriptRoot\Hotkeys.cs" "$PSScriptRoot\Program.cs" "$PSScriptRoot\Brand.cs" "$PSScriptRoot\Desktop.cs" "$PSScriptRoot\Market.cs" "$PSScriptRoot\Ocr.cs" "$PSScriptRoot\InventoryBook.cs" "$PSScriptRoot\InventoryVision.cs" "$PSScriptRoot\InventoryPanel.cs" "$PSScriptRoot\InventoryAudit.cs" "$PSScriptRoot\SettingsPanel.cs" "$PSScriptRoot\HudGeometry.cs" "$PSScriptRoot\Dashboard.cs" "$PSScriptRoot\WindowTheme.cs" @homeSources "$PSScriptRoot\RotationFeed.cs"
if($LASTEXITCODE -ne 0){throw 'Build failed'}
Write-Host "Built $out\WfTool.exe"