# 仿微信截图

一款 Windows 截图工具，使用 Alt+A 启动，支持窗口预选、矩形选区和截图标注。独立开发，与微信及腾讯无关联。

## 使用

双击 AltASnip.exe 启动。按 Alt+A 后，点击高亮窗口选取，或拖动鼠标框选。工具栏提供画笔、圆圈、方框、箭头、马赛克、文字、橡皮、撤销、重做和保存。点击绿色对号或按 Enter 复制，右键或按 Esc 取消。托盘图标的菜单可退出程序。

快捷键被其他程序占用时，请先修改其他程序的快捷键。开机启动可按 Win+R，输入 shell:startup，将程序快捷方式放入打开的文件夹。

## 编译

在 Windows 上的 PowerShell 中运行：

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:winexe /optimize+ /out:AltASnip.exe AltASnip.cs Selection.cs WindowPicker.cs
```

需要 .NET Framework 4.x 及 Windows 桌面环境。
