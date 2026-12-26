# Agent Island 原生版 v0.13.0

Windows 原生 WPF/.NET 8 实现。正式发布包不包含 Electron 或 Chromium；旧版源码保留供参考与回退。

v0.13.0 重做为单一用途：只显示正在运行的 Agent、它们的额度，以及需要你知道的提醒。移除待办、剪贴板历史、Windows Forms 和通知脚本进程。保留 v0.12.2 的拖动与四边吸附。

## 下载与运行

推荐选择 self-contained ZIP：包含运行时，完整解压后运行 `AgentIsland.Native.exe`。framework-dependent ZIP 更小，需要先安装 .NET 8 Desktop Runtime（x64）。两者都支持 Windows 10/11 x64。请核对对应 SHA-256，不要只复制 EXE。

从 Electron 版升级前先退出旧版。原生版复用 `%APPDATA%\agent-island\settings.json`，默认端口为 17321。快捷方式/开机启动项需要指向新的 EXE；托盘可设置启动项。旧版仍可从 v0.11.3 Release 下载。开发目录中的 `rollback.ps1` 仅在 `dist/win-unpacked` 仍有旧程序时适用，不会改动设置。

## 构建

需要 .NET 8 SDK，不需要 Node.js：

```powershell
.\native\build.ps1
.\native\build.ps1 -SelfContained -OutputDirectory artifacts/native-self-contained
```

默认输出 `dist/native`，依赖共享桌面运行时。`-Dotnet` 可指定已有 SDK 的 dotnet.exe；默认预编译以加快首次展开，`-NoReadyToRun` 可关闭。可选图标生成工具使用 Electron，但不进入原生产品运行时。

## 功能和边界

- **识别**：每 10 秒以及切换窗口、展开小岛时读取一次进程表，只显示正在运行的 Agent。`node`、`bun` 里的命令行 Agent 按命令行区分。经共享文件夹接入的 Claude 在其宿主窗口（如 Cage）运行或有活动会话时显示。
- **排序**：等你处理的在前，其次工作中，再按最近使用。
- **额度**：Codex 只在运行时解析会话记录，2.5 秒兜底检查；Claude 来自桥接插件。超过重置时间的旧数值显示“已重置”。没有本机额度记录的 Agent 显示“暂无额度数据”。
- **形态**：细线、悬停卡、提醒卡、展开面板共用一个窗口和一组弹簧，动画途中改变目标会带着速度转向。只在变化时逐帧绘制，静止时不绘制、无定时轮询鼠标。
- **伙伴**：跟随排第一的 Agent 表演状态，也出现在提醒卡、紧凑胶囊和空卡片上；胶囊可能长时间停留，因此只摆姿势不循环动画。
- **绘制**：默认由 CPU 绘制。分层窗口本来就要经过内存，实测帧率与显卡绘制相同，私有内存少约 70 MB。`--hardware` 可切换对比。
- **通知**：可选，默认关闭，升级保留已保存的选择。在进程内直接调用 WinRT 接口；先看系统通知库的提交计数，有变化才查询。捕获不能阻止 Windows 自身的横幅。
- **拖动与吸附**：卡片任意位置、面板顶部横条可拖动，移到边缘时可选吸附或自由位置，确认框限制在屏幕内。
- 点击 Agent 或提醒会激活应用窗口，不保证定位到具体的 CLI 子任务。
- 兼容本地 REST 事件、决策、Claude 权限 Hook、Codex Hook；仅监听回环地址，拒绝带 Origin 的浏览器请求，请求限 512 KiB、并发限 32。
- 没有账号、遥测或远程日志系统。错误日志留在本机，分享前需移除路径等私人信息。

## 验证

```powershell
.\dist\native\AgentIsland.Native.exe --self-test --output=artifacts/native-self-test
.\dist\native\AgentIsland.Native.exe --diagnose --output=artifacts/native-diagnostics
```

自测使用临时会话和随机端口，只读一次进程表。诊断使用模拟 Agent 和额度，不读取真实会话，不捕获系统通知，不修改正式设置。输出 UI 检查、四边布局检查、模拟截图、帧间隔以及静止时的 CPU 与内存样本。

WPF 帧回调不等同屏幕呈现的完整 ETW 测量；短时样本不代表数小时闲置效果或所有硬件表现。小体积包依赖共享运行时，不能把它与包含全部运行时的包直接比较。

隐私完整边界见 [PRIVACY.md](../PRIVACY.md)，下载、集成与迁移见根目录 README。

### 拖拽修复（2026-10-03）

补全透明胶囊的命中区域与展开面板的独立拖动入口。使用 WPF 鼠标捕获、系统拖动阈值和 DPI 换算；按住期间暂停悬停/隐藏状态切换，丢失捕获时清理状态并保留已移动的位置。拖动完成不强制折叠面板。吸附确认改为短生命周期 Popup，独立于透明画布且做屏幕边界限制。

参考 [Microsoft WPF 窗口输入实现](https://github.com/dotnet/wpf/blob/main/src/Microsoft.DotNet.Wpf/src/PresentationFramework/System/Windows/Window.cs) 与 [EchoIsland 交互状态分离](https://github.com/FunplayAI/EchoIsland/blob/main/apps/desktop/src-tauri/src/native_panel_core/interaction.rs)。本实现沿用原生 WPF，不引入新的运行时依赖或拖动轮询。

隔离诊断新增空白命中、拖动阈值、拖动状态保护、DPI 位移、捕获丢失、四边确认和展开拖动入口检查。`--diagnose --manual-ui --output=...` 可启动隔离的手动测试窗口；只有此测试模式显示任务栏窗口，不影响正式版的托盘行为。
