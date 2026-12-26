# Agent Island（灵动岛）

**把 AI 编程助手的工作状态，放进 Windows 灵动岛。**

[下载 Windows 版](https://github.com/Earr22/agent-island/releases/latest) · [English](README.md) · [反馈问题](https://github.com/Earr22/agent-island/issues/new/choose) · [参与讨论](https://github.com/Earr22/agent-island/discussions)

现在哪个 Agent 在运行、在做什么、还剩多少额度，一眼看完；任务一结束就提醒你。静止时只是一条细线，不占 CPU。

![灵动岛从细线展开，展示正在运行的 Agent 与额度、任务完成提醒和模拟的 Claude Code 授权请求](docs/images/demo.gif)

*真实原生界面，任务、额度和授权请求均为模拟数据。宣传说明均为中英双语；应用实际中文界面保持原样，并附关键按钮英文对照。[观看或下载 15 秒演示视频](https://github.com/Earr22/agent-island/raw/refs/heads/main/docs/images/demo.mp4)。没有录制私人桌面或账户数据。*

原生 WPF/.NET 8 · Windows 10/11 x64 · 免安装 · MIT 开源 · 无遥测

## 三步开始使用

1. **[下载 Windows 完整运行包](https://github.com/Earr22/agent-island/releases/download/v0.13.0/Agent-Island-Native-0.13.0-win-x64-self-contained.zip)**，同时下载 [SHA-256 校验文件](https://github.com/Earr22/agent-island/releases/download/v0.13.0/Agent-Island-Native-0.13.0-win-x64-self-contained.zip.sha256)。推荐这个版本，已包含所需 .NET 桌面运行时。
2. 核对校验值，将 ZIP **完整解压**到可写文件夹。不要只移动 EXE；同目录的 DLL、运行时和托盘图标都需要保留。
3. 运行 `AgentIsland.Native.exe`，把鼠标移到屏幕顶部的细线上展开小岛，点一下查看重置时间和最近提醒。

无需安装器或管理员权限。Codex Desktop 状态来自本机会话记录；Claude Code 授权处理需要[配置 Hook](README.md#claude-code)。其他 Agent 需要接入插件或本地 API，不能仅凭检测到进程就获得完整任务状态。

**安全提示：**当前构建未进行代码签名，Windows SmartScreen 可能提示“未知发布者”。请先核对 SHA-256；也可以[从源码构建](#从源码运行)。

如果已经安装 .NET 8 Desktop Runtime（x64），可选[小体积运行包](https://github.com/Earr22/agent-island/releases/download/v0.13.0/Agent-Island-Native-0.13.0-win-x64-framework-dependent.zip)。所有运行包与校验文件见 [Releases](https://github.com/Earr22/agent-island/releases/latest)。

## 实际用起来是什么样

### 只显示正在运行的 Agent

每个正在运行的 Agent 占一行：自己的图标、正在做的事、5 小时与本周剩余额度。关掉它，这一行就消失。等你处理的排最前，其次是正在工作的。Claude（经桥接插件）或 Codex 同时跑几个任务时，每个任务单独一行，写明已经跑了多久、哪个在等你。数值来自各 Agent 自己的记录，不做估算；本机没有额度记录的会直接写明。

![正在运行的 Agent，并行任务各占一行，附剩余额度和内存](docs/images/quota.png)

### 任务一结束就知道

像素伙伴举着 Agent 的图标滑出来，附上结果的开头；经桥接插件接入的 Claude 还会写明用时。点一下跳到它的窗口；不保证定位到具体的终端标签。

![Claude 的任务完成提醒](docs/images/notice.png)

### 在岛上处理 Claude Code 授权

配置 Claude Code 权限 Hook 后，可以直接点击“允许”或“拒绝”，结果会返回 Claude Code。**Codex 的批准请求仍需回到 Codex 处理。**

![灵动岛中模拟的 Claude Code 授权卡片，提供允许与拒绝按钮](docs/images/decision.png)

### 点一下看细节

展开面板会显示每项额度的重置时间，并保留最近的提醒。点击打开对应应用，右键移除。

![展开面板：额度、重置时间和最近提醒](docs/images/work.png)

### 不用你操心的提醒

- 某项额度只剩 10% 时提醒一次并写明恢复时间，恢复后再告诉你可以继续。
- 内存快用完时提醒，并指出占用最多的程序；点一下打开任务管理器。展开的卡片上也有剩余内存，电池供电时显示电量。

两项默认开启，可在托盘菜单关闭。

### 轻到可以忘记它

在一台 143 Hz 显示器的 Windows 10 电脑上实测：静止时私有内存约 20 MB，v0.12.2 连同通知脚本是 226 MB；动画跟随显示器刷新率，静止时窗口不重绘。细线的颜色就是状态：Agent 的颜色表示在工作，琥珀色表示等你处理，灰色表示空闲。

- 像素伙伴有自己的位置，演出排第一的 Agent 的状态：工作时蹦跳，等你处理时拍手，空闲时打瞌睡；只在看得见时才动。
- 顶部、底部、左右侧和自由位置，支持靠边吸附。展开的卡片任意位置可拖动，面板拖顶部横条。
- 可选的 Windows 通知集中显示，默认关闭；在应用内读取，不再另开进程。
- 遇到全屏应用自动让开，提醒仍会出现。

## 接入方式与边界

| 工具 | 支持内容 | 接入方式 |
| --- | --- | --- |
| Codex | 工作/空闲状态、可见任务正文、5 小时与每周额度 | Codex 运行时自动读取；可选生命周期 Hook |
| Claude Code | Hook 工作事件和权限决策 | 配置 Claude Code Hook |
| 虚拟机、WSL 或容器中的 Claude | 工作状态、任务结束提醒、5 小时与每周额度 | 安装[桥接插件](README.md#claude-in-a-vm-wsl-or-container)，托盘选择同一共享文件夹 |
| OpenCode | 示例插件发送的事件 | 安装示例插件 |
| Gemini、WorkBuddy、Cursor、Windsurf | 运行时显示并可跳转；本机没有可读取的额度 | 自动 |
| 其他本地 Agent | REST 事件 | 通过集成或脚本发送事件 |

具体步骤见[英文接入文档](README.md#agent-integrations)。Agent Island 是独立社区项目，与 OpenAI、Anthropic、Google、腾讯、Cursor、OpenCode 或 Microsoft 不存在官方隶属或背书关系。图标仅用于标识对应产品，权利归各自所有者。

## 隐私默认值

- 识别 Agent 时读取进程名，以及 `node`、`bun` 进程的命令行；不保存。
- Codex 提示正文默认显示，用于识别正在执行的任务；在本地解析 5 小时与每周额度和重置时间，忽略推理记录。
- 最新额度快照会包含在仅限回环地址的 `/v1/state` 响应中；同一 Windows 用户下的本地程序仍可能访问该接口。
- Windows 通知捕获默认关闭；捕获后从通知中心删除必须单独开启。
- 本地 API 只监听 `127.0.0.1:17321`，并关闭浏览器跨域访问。
- 没有遥测、分析 SDK、云端账号或后台上传。

完整说明见 [PRIVACY.md](PRIVACY.md)。

## 从 v0.12 升级

v0.13.0 只做一件事，移除了待办和剪贴板历史。已有的 `%APPDATA%\agent-island\todos.json` 原样保留；剪贴板历史可以用 Windows 自带的 Win+V。原有设置继续使用，通知脚本不再需要。

## 从 Electron 升级

v0.12.0 已重构为 WPF/.NET 8 原生应用，正式下载包不再内嵌 Electron 或 Chromium。旧 Electron 源码保留在 `src/`，便于参考与回退。

先退出旧版再启动原生版，两者使用同一个 17321 端口与 `%APPDATA%\agent-island` 设置目录。原有快捷方式和开机启动项若仍指向旧版，需要改为新 EXE；原生版托盘可设置开机启动。需要回退时先退出原生版，再运行 [v0.11.3](https://github.com/Earr22/agent-island/releases/tag/v0.11.3)。

原生版移除了发送到 Notion；当前额度栏不再显示旧版 Credits/上下文用量。通知捕获不能阻止 Windows 原生横幅，若只想在岛内看到通知，需自行调整系统通知设置。

## 从源码运行

需要 Windows 10/11 和 .NET 8 SDK：

```powershell
git clone https://github.com/Earr22/agent-island.git
cd agent-island
.\native\build.ps1
.\dist\native\AgentIsland.Native.exe
```

验证和构建：

```powershell
.\dist\native\AgentIsland.Native.exe --self-test --output=artifacts/native-self-test
.\dist\native\AgentIsland.Native.exe --diagnose --output=artifacts/native-diagnostics
.\native\build.ps1 -SelfContained -OutputDirectory artifacts/native-self-contained
```

原生构建说明见 [native/README.zh-CN.md](native/README.zh-CN.md)。Node.js/Electron 仅用于可选的图标生成与旧版开发。Agent 接入示例与 HTTP API 说明见 [英文 README](README.md)。

### 重新生成公开演示

演示直接渲染真实 WPF 界面，使用隔离的虚构任务与额度，不录桌面。渲染器不启动真实会话监控、系统通知捕获或 HTTP 监听，也不读取正式设置。

安装 .NET 8 SDK，并在 Python 环境中准备 Pillow 后运行：

```powershell
.\scripts\render-showcase.ps1
```

可用 `-Dotnet`、`-Python` 指定已有运行环境。MP4 编码可选：在指定 Python 环境中准备 `imageio-ffmpeg`，或用 `-Ffmpeg` 指定已有编码器。临时帧和虚构数据保留在已忽略的 `artifacts/`；只公开审核后的 `docs/images/` 素材，不公开诊断日志或真实会话截图。

## 反馈与贡献

普通问题请使用 [Issues](https://github.com/Earr22/agent-island/issues/new/choose)，想法和使用案例请发到 [Discussions](https://github.com/Earr22/agent-island/discussions)。安全漏洞请通过 [GitHub Security Advisories](https://github.com/Earr22/agent-island/security/advisories/new) 私下报告。

许可证：[MIT](LICENSE)。
