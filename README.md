<p align="center">
  <img src="Assets/launcher-icon-color.png" width="96" alt="AstraBrew Launcher">
</p>

# AstraBrew Launcher

在 Windows 上安装和管理 [SillyTavern](https://github.com/SillyTavern/SillyTavern)（ST）和 [TauriTavern](https://github.com/Darkatse/TauriTavern)（TT）。可以只装其中一个，也可以同时安装两个，切换酒馆时继续使用同一份角色卡、聊天和预设。

[从 GitHub 下载](https://github.com/AstraBrew-Labs/AstraBrew-Launcher-Win/releases) · [从 GitCode 下载](https://gitcode.com/AstraBrew-Labs/AstraBrew-Launcher-Win/releases) · [使用指南](https://launcher.astrabrew.cn/zh/guide) · [更新日志](CHANGELOG.md) · [反馈问题](https://github.com/AstraBrew-Labs/AstraBrew-Launcher-Win/issues)

> 本文介绍 `v2` 分支的功能。已发布安装包与源码可能有差异，请以对应版本的发布说明为准。

## 第一次使用

1. **下载启动器。** 在发布页选择与 Windows 架构匹配的包。一般用户选 `-setup.exe`；免安装选 `.zip`，完整解压后运行 `AstraBrew Launcher.exe`。不要下载 `Source code` 源码压缩包。
2. **选择酒馆。** 跟随首次引导迁移已有数据、检查网络和运行环境、安装酒馆。已有 ST 目录可以直接添加为本地实例，不必重新下载。
3. **选择数据存放方式。** 想在两个酒馆之间共用资源，选「全局共享」；想保留单独的资料库，选「随实例」。
4. **打开仪表盘，点击启动。** 首次完成引导后会自动展示启动器使用导览。以后可以在「设置 → 高手版 → 开发调试 → 启动器使用导览」中重新查看。

### 选哪个酒馆？

| 使用场景 | 选择 | 运行环境 |
| --- | --- | --- |
| 只想在本机用独立窗口，尽量少装组件 | TT 正式版；想试用新功能可选 Canary | Windows 便携版需要 WebView2，不需要 ST、Node.js、Git 或 PM2 |
| 想用浏览器、内嵌桌面窗口或服务器模式 | ST 内置版本或本地实例 | Node.js、npm；内置版本安装和更新需要 Git，桌面模式需要 WebView2 |
| 需要从源码运行或调试 TT | TT 开发版 | WebView2、Git、Node.js 22.13+、pnpm 11、Rust stable / Cargo 和 MSVC C++ 工具链 |

**TT 目前仅支持原生桌面模式。** 开发版从 `dev` 分支拉取源码，安装时执行 `pnpm install`，启动时执行 `pnpm run tauri:dev`。首次编译可能较久，可在「控制台」查看进度。

安装第二个酒馆时，进入「版本管理 → 内置版本」，在同一张卡片里选择 ST 或 TT，再点击「切换版本」。安装后选择「设为当前」，回到仪表盘启动。切换前请先停止正在运行的酒馆。**更新启动器本身**则在「关于」页检查更新。

## 管理数据和资源

「资源管理」按当前酒馆及其数据模式读取角色卡、聊天、世界书和预设。选择角色卡、世界书或预设后，点击「打开工作台」即可编辑。

| 数据模式 | 文件存放与影响 |
| --- | --- |
| 全局共享 | 资源集中在 `data\shared`。两个内核共用角色卡、聊天、世界书、预设、背景和用户扩展等文件，各自保留界面设置、连接信息、API 密钥和扩展开关 |
| 随实例 | ST 使用对应实例的数据目录，TT 使用 `data\tauritavern\isolated`。切换模式只切换所用目录，不自动合并两份数据 |

> **共享的是同一份文件，不是两份副本。** 在一端修改或删除共享资源会影响另一端。首次准备共享目录时，启动器会备份已有资源。重要数据仍建议定期另存备份。

- **导入独立版 TT：** 先从系统托盘退出 TT。首次引导的「数据迁移」会检测 `%APPDATA%\com.tauritavern.client\data`。确认后复制到 TT 的「随实例」目录，原始数据不变；目标已有数据时先备份再整体替换，不做合并。导入后请使用「随实例」查看。
- **移动整个启动器的数据：** 默认根目录是 `%APPDATA%\AstraBrew Launcher`，与程序安装目录分开。停止酒馆，在「设置 → 高手版」搜索「默认数据存放目录」，选择新文件夹。启动器会退出，由独立窗口显示迁移进度，完成后自动重新打开。

## 在 ST 和 TT 之间使用扩展

两边都安装后，先分别启动一次并退出。打开「扩展管理」，在第三方前端扩展旁点击 **ST ↔ TT**。ST 全局扩展也可以直接点 **转到 TT**。

| 操作 | 适用情况 |
| --- | --- |
| 复制 | 保留原件，在另一端试用。两份文件可以分别更新、删除 |
| 转移 | 只想在另一端使用，移走原件，不复制酒馆设置 |
| 共享 | 两边都用「全局共享」并各启动过一次后，可将扩展移入共享用户目录。只维护一份文件，更新和删除会影响双方 |

在「在哪些酒馆启用」里分别勾选 ST 和 TT。**只想停用就取消勾选，不要删除共享文件。** 勾选尚未安装的一端会自动复制；两边已有同名扩展时只修改启用状态，不覆盖文件。扩展能否正常运行仍取决于它对目标内核的兼容性。

## 网络与排障

- **下载慢或失败：** 在设置中检查 GitHub 连通性和下载通道。TT 支持优先使用 GitCode 镜像，镜像缺包或源码落后时可回退到 GitHub。
- **TT 没有跟随代理：** 在「设置 → 高手版 → 网络」选择自定义代理或 Windows 系统代理，然后从启动器**重启 TT**。TT 只接受固定地址，使用 PAC 或自动检测时请改填自定义地址。代理地址及其中的认证信息会保存到 TT 当前的本地配置；关闭代理后重启，会清除启动器上次同步的地址。
- **TT 窗口关了却仍在运行：** 检查系统托盘和仪表盘。先尝试正常停止；无响应时再确认强制关闭，以免丢失未保存的内容。
- **反馈问题：** 请附上「关于」页的版本和构建渠道、酒馆类型与版本、数据模式、复现步骤及相关控制台日志。提交前移除 API 密钥、代理凭据和私人聊天内容。

## 从源码构建启动器

本项目使用 C#、.NET 8 和 WinUI 3。在 Windows 上准备 .NET 8 SDK、Windows SDK 和 WinUI 开发环境，在仓库根目录运行：

```powershell
# 构建启动器开发版（与 TT 的源码开发版无关）
dotnet build "AstraBrew Launcher.csproj" -c Debug -p:Platform=x64

# 运行自动化测试和中英文资源检查
dotnet run --project tests/Launcher.Tests.csproj
powershell -NoProfile -ExecutionPolicy Bypass -File tools\check-strings.ps1
```

开发版位于 `bin\x64\Debug\net8.0-windows10.0.19041.0\win-x64\`。构建配置还包括 `Alpha`（预览版）、`Beta`（测试版）和 `Release`（正式版）。如需生成分发包，先退出启动器和更新器，再运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\package.ps1 -Configuration Beta -Platform x64
```

打包脚本会清空对应渠道的输出目录，并在 `dist\Beta\build\` 下生成 ZIP、MSI、安装程序和校验信息。

## 许可

AstraBrew Launcher 使用 [Apache License 2.0](LICENSE.txt)。SillyTavern、TauriTavern 和第三方扩展遵循各自项目的许可协议。
