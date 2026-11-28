# WfTool · 星际战甲工具箱

WfTool 是一款 Windows x64 便携工具。它用 Windows 自带的 OCR 在本机读取遗物奖励和仓库截图，向 warframe.market 查询在线挂单，并在每张奖励卡上方显示参考价格。主页还可查看裂缝、仲裁、开放世界昼夜循环和钢铁侵袭。

## 开始使用

1. 在本仓库的 **Releases** 下载 `WfTool-1.7.8-Windows-x64.zip`，解压到可写文件夹，运行 `WfTool.exe`。识别简体中文或英文需要 Windows 安装对应语言的 OCR 组件。
2. **比较遗物奖励**　在游戏奖励选择页按 **Ctrl+F8**。也可以在「遗物奖励」勾选「自动识别」。每张卡会显示部件名称与在线买卖价，挂单价格仅供参考。
3. **管理库存**　在「部件仓库」导入全屏截图，核对名称、数量，再确认入账。请完整露出首排部件名称和左上角数量，否则就遮住文字，但要截全屏。在仓库页，识别快捷键用于扫描库存。
4. **调整或排查浮窗**　按 **Ctrl+F9** 唤回主窗口。在「设置」可修改快捷键、绑定游戏窗口或预览浮窗。只想处理已有截图，可启动 `ScreenshotsOnly.cmd`。

库存及设置保存在程序目录，升级前请备份，尤其是 `inventory-v1.txt`。

## 从源码构建

在 Windows x64 上，从仓库根目录打开 PowerShell，运行：

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
~~~

生成的程序位于 `dist/v1.7.8/WfTool.exe`。构建脚本调用系统的 .NET Framework 64 位 C# 编译器和 Windows WinMetadata。

## 数据来源

物品目录及挂单来自 [warframe.market](https://warframe.market/)，世界状态来自 [Warframe PC 世界状态](https://content.warframe.com/dynamic/worldState.php)，轮换预测来自 [browse.wf](https://browse.wf/)。WfTool 是玩家制作的工具，浮窗通过桌面截图运行。游戏第三方软件政策见 [Warframe 官方说明](https://support.warframe.com/hc/en-us/articles/360030014351-Third-Party-Software-and-You)。
