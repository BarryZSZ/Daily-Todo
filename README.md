# <img src="assets/Daily-Todo.png" width="48" alt=""> 每日待办 · Daily Todo

一个中文 Windows 桌面待办小组件。把今天的任务留在桌面上，打开其他应用时，它会留在普通窗口后面。程序使用 C# 和 WPF 编写，本地运行，无需账号或网络。

**[下载免安装版](https://github.com/BarryZSZ/Daily-Todo/releases/latest)** · [详细使用说明](使用说明.txt) · [MIT 许可证](LICENSE)

<p>
  <img src="docs/week.png" width="43%" alt="周视图中的示例任务，按完成状态和紧急程度排列">
  <img src="docs/stats-week.png" width="43%" alt="周统计中的完成比例和分级任务数量">
</p>

## 开始使用

1. 在 [Releases](https://github.com/BarryZSZ/Daily-Todo/releases) 下载 `Daily-Todo-Windows.zip`，完整解压到有写入权限的文件夹。
2. 双击 `每日待办.exe`。如果被其他窗口挡住，按 `Win + D` 显示桌面。
3. 输入任务后按回车。点复选框标记完成，点「明天」可提前安排下一天。
4. 拖动标题移动小组件，拖动边框调整大小。点「设置」调整基础颜色、背景和卡片透明度。点「退出」关闭程序。

已在 Windows 11 x64 测试。程序依赖 Windows 的 .NET Framework 和 WPF。发布包未做代码签名，程序不会设置开机自启。

## 任务和统计

- **日、周、月视图**可以切换日期，周历和月历显示每天的已完成数与总数。
- **四级紧急程度**按 1 至 4 级排序，1 级最高，默认 2 级。同级保留添加顺序。
- **重复任务**支持每天、每周多个星期、每月多个日期。可以只删除本次，也可以停止后续重复。
- **未完成任务**自动顺延。顺延与下一次计划在同一天重合时，清单只显示一条。
- **周、月统计**用饼图和柱状图显示完成率及各等级数量。本期只统计到今天，连续顺延只计一次，重复任务按每次计划分别计算。

## 数据与升级

任务以明文 XML 存在程序旁的 `data/` 文件夹中，外观、窗口位置和顺延进度也保存在这里。备份时先退出，再复制整个 `data/`。升级时保留这个文件夹，用新版替换可执行文件。

仓库默认忽略本地数据、构建产物和测试目录。反馈问题时请使用虚构任务，避免上传私人清单或截图。

## 从源码构建

在 64 位 Windows 上，使用 PowerShell 7 进入项目目录。构建脚本调用系统的 `Framework64\v4.0.30319\csc.exe` 和 WPF 程序集，无需下载 NuGet 包。重新编译前请退出同目录的程序。

```powershell
pwsh -NoProfile -File .\build.ps1
& '.\每日待办.exe'
```

## 测试

测试脚本会复制程序，在独立的 `test-<编号>/` 目录创建示例数据，保留截图和结果供检查。请在已解锁的 Windows 桌面运行。最后一条命令会短暂控制鼠标来验证移动和缩放，测试期间请暂停鼠标操作。

```powershell
pwsh -NoProfile -File .\test.ps1 -StatsOnly
pwsh -NoProfile -File .\test.ps1 -TasksOnly
pwsh -NoProfile -File .\test.ps1 -RepeatOnly
pwsh -NoProfile -File .\test.ps1
```
