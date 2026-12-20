# 日常管家 2.2 源码

Windows x64，使用 .NET Framework 4.8 的 C# 编译器和 WPF。解压到独立目录，在包含 Build.ps1 的文件夹打开 PowerShell。

- 运行 `.\Build.ps1 -Destination .\bin` 会编译独立的 DailyQueue.exe。图标和五个 XAML 界面均嵌入 EXE。
- 本机测试使用 `.\Build.ps1 -Destination .\bin -Test`。路径和预设校验依赖示例路径中的五个助手文件、日志目录和实例名称。测试在源码目录生成替身程序、测试配置和界面预览。不要将源码解压到真实助手目录。
- 测试过程中不会开启真实游戏。模拟超时用例会强制结束测试创建的 SecondMock.exe。PopupCheck.cs 是独立的可选测试，需单独与 Dialogs.cs 编译，引用 System.Windows.Forms、WindowsBase、UIAutomationClient 和 UIAutomationTypes。它会短暂显示两个模拟窗口，不执行提示中描述的操作。
- Core.cs 包含配置、旧版迁移和日志跟踪。Batch.cs、Engine.cs 和 Session.cs 负责两个模块、串行执行及本轮进程归属核验。Dialogs.cs 负责普通弹窗规则。App.cs、View.cs 与 XAML 负责交互、进度和记录。Overlay.cs 负责只读悬浮窗和点击穿透，OverlayCheck.cs 是独立窗口测试。Daily.cs 和 Calendar.cs 负责每日记录与调度。Figures.cs、FigureView.cs 只读取并展示助手日志。
- Tests.cs 用模拟实例检查卡死重启、单次重试和失败上限。测试编译时定义 TEST 来加快轮询，正式 EXE 使用正常时间。DayTests.cs 检查旧记录导入、日期切换、五种助手日志和存储异常，并在隔离目录运行模拟任务验证倒计时和重启后的去重。测试预览可能包含本机助手的真实汇总，分发源码时不应包含这些图片、日志或配置。
- 使用时请只替换 EXE，保留原目录的 queue.json、history.log 及 daily.json。
