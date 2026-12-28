# ![AstraBrew Launcher](docs/images/launcher-banner.png)

<p align="center">
  <strong>简体中文</strong> · <a href="README.en.md" lang="en">English</a>
</p>
<p align="center">
  <a href="https://github.com/AstraBrew-Labs/AstraBrew-Launcher-Win/releases"><strong>从 GitHub 下载</strong></a> ·
  <a href="https://gitcode.com/AstraBrew-Labs/AstraBrew-Launcher-Win/releases"><strong>从 GitCode 下载</strong></a> ·
  <a href="https://launcher.astrabrew.cn/zh/guide">在线文档</a> ·
  <a href="CHANGELOG.md">更新日志</a> ·
  <a href="https://github.com/AstraBrew-Labs/AstraBrew-Launcher-Win/issues">反馈问题</a>
</p>

## 项目介绍

**AstraBrew Launcher（星酿启动器）** 是一款 Windows 桌面应用，用于安装、启动和管理 [SillyTavern](https://github.com/SillyTavern/SillyTavern)（ST）与 [TauriTavern](https://github.com/Darkatse/TauriTavern)（TT）。你可以只装一个酒馆，也可以同时安装两个，在切换时沿用同一份角色卡和聊天记录，分别保留界面偏好和 API 密钥。

- **版本管理**：安装内置酒馆、添加已有 ST 实例、切换版本，按所选酒馆检查运行环境。
- **资源与工作台**：浏览聊天记录，导入、预览和编辑角色卡、世界书与预设。
- **扩展管理**：在 ST 和 TT 之间复制、转移或共享第三方前端扩展，分别决定在哪一端启用。
- **运行与排障**：在仪表盘启动、重启或停止酒馆，从控制台和日志查看进度与错误。

本文对应 `v2` 分支。已发布安装包的功能以相应版本的发布说明为准。

[快速开始](#quick-start) · [使用指南](#usage) · [常见问题](#troubleshooting) · [开发与构建](#development-and-builds) · [参与贡献](#contributing) · [许可证](#license) · [致谢](#acknowledgments)

<a name="quick-start"></a>

## 快速开始

### 1. 下载启动器

从 [GitHub Releases](https://github.com/AstraBrew-Labs/AstraBrew-Launcher-Win/releases) 或 [GitCode Releases](https://gitcode.com/AstraBrew-Labs/AstraBrew-Launcher-Win/releases) 选择与 Windows 架构匹配的文件。以下三种方式任选一种：

| 文件 | 用法 |
| --- | --- |
| `*-setup.exe` | 推荐。运行安装向导，按提示完成安装 |
| `*.zip` | 免安装。完整解压后运行 `AstraBrew Launcher.exe`，不要只提取 EXE |
| `*.msi` | 需要直接使用 Windows Installer 时选择 |

发布页的 `Source code` 是源码，不是可运行的安装包。需要自行编译时请看[开发与构建](#development-and-builds)。

### 2. 选择酒馆

| 你想做什么？ | 建议选择 | 所需环境 |
| --- | --- | --- |
| 在本机用独立窗口，尽量少装组件 | **TT 正式版**；想尝鲜可选 Canary | 便携版只需 WebView2，不依赖 ST、Node.js、Git 或 PM2 |
| 在浏览器、内嵌桌面窗口或服务器中使用 | **ST 内置版本**或已有的本地实例 | Node.js、npm；内置版本安装和更新需要 Git，桌面模式还需要 WebView2 |
| 从源码运行或调试 TT | **TT 开发版** | WebView2、Git、Node.js 22.13+、pnpm 11、Rust stable / Cargo 和 MSVC C++ 工具链 |

**TT 目前仅支持原生桌面模式。** 如果只想使用 TT，在首次引导里直接选择 TT 正式版即可，无需先安装 ST。

### 3. 完成引导并启动

1. 按引导选择是否导入旧数据，检查网络和运行环境。已有 ST 目录可直接添加为本地实例。
2. 安装所选酒馆。想让两个内核使用同一份资源，选「全局共享」；想保留独立资料库，选「随实例」。
3. 回到「仪表盘」，确认当前实例，点击「启动」。首次完成安装引导后会自动展示启动器使用导览。

要重新查看导览，打开「设置 → 高手版 → 开发调试 → 启动器使用导览 → 重新查看」。这不会重新安装酒馆。

<a name="usage"></a>

## 使用指南

### 切换酒馆与版本

先停止当前酒馆。打开「版本管理 → 内置版本」，在同一张卡片中选择 ST 或 TT。用「切换版本」安装所需版本，再点「设为当前」。已有的 ST 目录在「版本管理 → 本地实例」中管理。

- **TT 开发版**从 `dev` 分支拉取源码，安装时执行 `pnpm install`，启动时执行 `pnpm run tauri:dev`。首次编译可能较久，可在「控制台」查看进度。
- **更新启动器本身**请前往「关于 → 检查更新」。这里不会切换酒馆版本。

### 共享或隔离资源

停止酒馆后，在设置中切换「数据存放」方式。切换只改变使用的目录，不会自动合并两份资料库。

| 模式 | 文件存放与影响 |
| --- | --- |
| 全局共享 | `data\shared` 存放角色卡、聊天、世界书、预设、背景和用户扩展等。两个内核各自保留界面设置、连接信息、API 密钥和扩展开关 |
| 随实例 | ST 使用对应实例的数据目录，TT 使用 `data\tauritavern\isolated`。两边的资源和设置互不影响 |

> **共享的是同一份文件。** 修改或删除共享资源会影响所有使用它的实例。启动器首次准备共享目录时会备份已有资源，重要数据仍建议定期另存备份。

在「资源管理」中选中角色卡、世界书或预设，点击「打开工作台」即可编辑。若切换后看不到原来的内容，请先核对当前实例和数据模式。

### 导入旧数据或迁移目录

| 目的 | 操作 |
| --- | --- |
| 导入独立安装的 TT | 从系统托盘退出 TT。在首次引导的「数据迁移」中确认导入 `%APPDATA%\com.tauritavern.client\data`。启动器将数据复制到 TT 的「随实例」目录，原始数据不变。若目标已有数据，会先备份再整体替换，不做合并 |
| 将启动器数据移到另一块磁盘 | 停止酒馆，在「设置 → 高手版」搜索「默认数据存放目录」，选择新文件夹。启动器会退出，由独立窗口显示迁移进度，完成后自动重新打开 |

默认数据根目录为 `%APPDATA%\AstraBrew Launcher`，与程序安装目录分开。导入的资料可能包含 API 密钥，请妥善保管备份。

### 在 ST 和 TT 之间使用扩展

分别启动一次 ST 和 TT 并退出。在「扩展管理」中，点击第三方前端扩展旁的 **ST ↔ TT**。ST 全局扩展也可以直接点击 **转到 TT**。

| 操作 | 结果 |
| --- | --- |
| 复制 | 保留原件，两边各有一份，可分别更新或删除 |
| 转移 | 文件移至另一端，来源端不再保留原件。酒馆设置不会随之转移 |
| 共享 | 两端均以「全局共享」启动过一次后，可将扩展移入共享用户目录。所有使用这份文件的实例都会收到更新，也会受到删除操作的影响 |

在「在哪些酒馆启用」里分别勾选 ST 和 TT。勾选尚未安装的一端会自动复制；两端已有同名扩展时只修改启用状态，不覆盖文件。**只想停用时，取消勾选即可。** 扩展能否正常运行取决于它对目标内核的兼容性。

<a name="troubleshooting"></a>

## 常见问题

**下载慢或失败怎么办？** 先在设置中检查 GitHub 连通性和下载通道。TT 支持优先使用 GitCode 镜像；镜像缺包或源码分支落后时可回退到 GitHub。

**为什么 TT 没有跟随代理？** 在「设置 → 高手版 → 网络」选择自定义代理或 Windows 系统代理，然后通过启动器重启 TT。TT 需要固定地址，使用 PAC 或自动检测时请改填自定义地址。地址及其中的认证信息保存在当前 TT 的本地配置中。关闭代理并重启后，启动器会清除此前同步的地址。

**关掉 TT 窗口后为什么仍在运行？** 检查系统托盘和仪表盘。先尝试正常停止，无响应时再确认强制关闭，以免丢失未保存的内容。

<a name="development-and-builds"></a>

## 开发与构建

以下命令用于构建 **AstraBrew Launcher**，与上文的 TT 开发版无关。请在 Windows 上准备 Git、.NET 8 SDK、Windows SDK 和 WinUI 3 开发环境。以下示例使用 PowerShell 和 x64。

### 获取源码并构建

```powershell
git clone --branch v2 https://github.com/AstraBrew-Labs/AstraBrew-Launcher-Win.git
cd AstraBrew-Launcher-Win
dotnet build "AstraBrew Launcher.csproj" -c Debug -p:Platform=x64
```

也可从 [GitCode 仓库](https://gitcode.com/AstraBrew-Labs/AstraBrew-Launcher-Win) 克隆 `v2` 分支。构建成功后，运行 `bin\x64\Debug\net8.0-windows10.0.19041.0\win-x64\AstraBrew Launcher.exe`。

| 构建配置 | 用途 |
| --- | --- |
| `Debug` | 本地开发和调试 |
| `Alpha` | 预览新功能 |
| `Beta` | 发布前测试 |
| `Release` | 正式构建。直接构建的产物依赖系统运行时，分发请使用打包脚本 |

### 测试与资源检查

```powershell
dotnet run --project tests/Launcher.Tests.csproj
powershell -NoProfile -ExecutionPolicy Bypass -File tools\check-strings.ps1
```

### 生成分发包

先退出启动器和更新器。以下命令会清空 `dist\Beta\build\`，再生成免安装 ZIP、MSI、安装向导、校验和与构建信息。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\package.ps1 -Configuration Beta -Platform x64
```

<a name="contributing"></a>

## 参与贡献

欢迎提交问题、完善翻译与文档，或贡献代码。开始前请阅读[项目约定](AGENTS.md)。

- **报告问题**：先搜索[已有 Issues](https://github.com/AstraBrew-Labs/AstraBrew-Launcher-Win/issues)。新反馈请写明 Windows 版本、启动器版本与渠道、酒馆类型与版本、数据模式、复现步骤、预期和实际结果。分享截图或日志前请移除 API 密钥、代理凭据和私人聊天内容。
- **提交改动**：Fork 仓库，从 `v2` 创建分支，每次围绕一个问题提交。涉及界面文案时请同步更新[中文](Strings/zh-CN/Resources.resw)和[英文](Strings/en-US/Resources.resw)资源。用户可感知的变更请写入[更新日志](CHANGELOG.md)的「未发布」部分，不自行修改版本号。
- **发起合并请求**：完成上述构建与测试后，向 `v2` 提交 PR，说明改动原因和验证步骤。界面改动请附截图，数据迁移测试请使用临时目录。

<a name="license"></a>

## 许可证

AstraBrew Launcher 使用 [Apache License 2.0](LICENSE.txt)。SillyTavern、TauriTavern、第三方扩展、字体及其他依赖遵循各自的许可协议。

<a name="acknowledgments"></a>

## 致谢

感谢 [SillyTavern](https://github.com/SillyTavern/SillyTavern) 与 [TauriTavern](https://github.com/Darkatse/TauriTavern) 的开发者和社区。启动器使用 .NET、WinUI 3 与 Windows App SDK 构建，借助 WebView2 提供内嵌桌面窗口，并使用 QRCoder 生成设备访问二维码。

也感谢每一位提交复现步骤、测试不同系统环境、改进翻译和贡献代码的用户。
