## 窗口规范
软件窗口界面，不能最大化
要适配高清屏，高分辨率屏，保持界面清晰度
要保证每个缩放都能正常显示
要适配多屏切换
要适配如果软件界面在副屏，但副屏断开，要自动切换到主屏显示

> 实现集中在 `Services/WindowPlacement.cs`（由 `MainWindow.SetupWindow` 创建）。
> 新增窗口相关行为请改这里，不要在页面或 MainWindow 里另写一套 DPI / 尺寸计算。

## 构建渠道（Alpha / Beta / Debug / Release）

四条渠道各占一个构建配置，渠道标记**编进程序集**，关于页与设置页据此显示：

| 配置 | 定位 | 关于页标记 | 产物 |
|---|---|---|---|
| `Alpha` | 预览版 | 预览版（琥珀） | `bin/x64/Alpha/…/win-x64` |
| `Beta` | 测试版 | 测试版（紫） | `bin/x64/Beta/…/win-x64` |
| `Debug` | 开发版 | 开发版（红） | `bin/x64/Debug/…/win-x64` |
| `Release` | 正式版 | **不显示标记**（胶囊写「稳定通道」） | `bin/x64/Release/…/win-x64` |

```bash
dotnet build "AstraBrew Launcher.csproj" -c Alpha -p:Platform=x64
dotnet build "AstraBrew Launcher.csproj" -c Beta  -p:Platform=x64
dotnet build "AstraBrew Launcher.csproj" -c Debug -p:Platform=x64
dotnet build "AstraBrew Launcher.csproj" -c Release -p:Platform=x64
```

- 标记来源是 `Services/BuildChannelInfo.cs`：读 csproj 里
  `<AssemblyMetadata Include="BuildChannel" Value="Alpha|Beta|Debug" />` 生成的程序集元数据，
  **没写就是正式版**。不要改用 `#if` / `DefineConstants` —— SDK 的 targets 会后置追加常量，
  项目体里拼进去的值容易被 `DEBUG;TRACE` 顶掉。
- 关于页：`HeroBadges` 里的胶囊（正式版中性灰「稳定通道」，其余写「预览版 / 测试版 / 开发版」
  并换成该渠道的强调色）。**「版本与构建」里不再有「更新通道」那一行**（渠道由 csproj 的
  `BuildChannel` 元数据决定、运行时改不了，写出来只会让人想去找开关），要看渠道名就只看那枚胶囊。
  **「复制版本信息」按钮也删了**（同一份信息在页面上都能看到，复制出来没人用）。
  **版本号与「检查更新」只在关于页出现**：设置页原来那份（更新分组 + 版本行 + 假下载弹窗）已整组删除，
  别再往回加——用户明确要求只留关于页这一处。
- **标题栏左上角也有渠道标记**（`MainWindow.ApplyChannelBadge`）：紧跟「AstraBrew Launcher」之后，
  底色是强调色 0x38 alpha、文字用强调色，10.5 号 SemiBold。**正式版整个 Border 收成
  `Visibility.Collapsed`**（不是空文字）——折叠的子元素不占位，标题栏不会多出空隙。
  这一处是给「截图反馈」用的：用户贴一张图就能看出是哪个渠道的构建，不必再翻关于页。
- `Debug / Alpha / Beta` 都把 Windows App SDK 做**自包含**（`WindowsAppSDKSelfContained`），
  本机没有完整运行时也能直接双击跑；`Release` 保持框架依赖，对外发布走 MSIX / 安装包。
  因此在这台机器上 **Release 的 exe 不能直接双击**（会抛 `REGDB_E_CLASSNOTREG`）——
  要验证正式版界面，用
  `dotnet build -c Release -p:WindowsAppSDKSelfContained=true -p:BaseOutputPath=bin/verify/ -t:Rebuild`
  另建一份自包含产物，验完删掉；不要为了跑一下就把 Release 改成自包含。
- `.sln` 里同步加了 `Alpha|Beta × x86/x64/ARM64`，VS 的配置下拉能直接选。
- **版本号规范：`0.3.x-Channel.N`**（正式版只有 `0.3.x`，没有任何后缀）

  | 配置 | 版本号 | 来源 |
  |---|---|---|
  | Alpha | `0.3.0-Alpha.0` | `VersionPrefix` + `VersionSuffix=Alpha.$(ChannelIteration)` |
  | Beta | `0.3.0-Beta.0` | 同上，后缀 `Beta.N` |
  | Debug | `0.3.0-Debug.0` | 同上，后缀 `Debug.N` |
  | Release | `0.3.0` | 不给 `VersionSuffix` |

  - `0.3.x` 是版本号，`-Channel` 是渠道，`.N` 是**同版本下的迭代次数**——
    **什么时候才允许 +1 见下面的「版本号规则」，默认不动**；
  - 只改 csproj 的 `VersionPrefix` 与 `ChannelIteration` 两个值，四个渠道自动跟着变；
  - `VersionSuffix` 只进 `ProductVersion` / `InformationalVersion`（后者末尾还有 SDK 自动加的
    `+<git sha>`）。`AssemblyVersion` / `FileVersion` 仍是纯数字 `0.3.0.0`，**别指望它们带字母**；
  - 界面统一读 `BuildChannelInfo.DisplayVersion`（`InformationalVersion` 截掉 `+sha`），
    关于页与标题栏全走它；XAML 里的 `v0.3.0` 只是设计时占位；
  - `Package.appxmanifest` 的 Identity `Version` 同步写成 `0.3.0.0`（MSIX 只接受四段数字）。
- 标题栏胶囊的尺寸与实例徽章（`InstanceChip`）**完全一致**：`Padding="8,2,8,3"` + 11.5 号 SemiBold，
  两枚摆一起高度与基线才齐平（最初用小一号的 10.5 + 1,2 内边距，比旁边矮 4 px，看着一高一低）。
  关于页主卡那三枚（版本 / 渠道 / 架构）同理，纵向内边距统一取 `1,2`
  ——版本胶囊原来是 `2,3`，比旁边两枚高 2 px。

## 版本号规则（`VersionPrefix` + `ChannelIteration`）

版本号只有一个源头：csproj 的 `<VersionPrefix>` 与 `<ChannelIteration>`，四个渠道共用，
后缀由配置自动拼（`Alpha.N` / `Beta.N` / `Debug.N`，正式版没有后缀）。

### 默认不动

**没经过用户确认，不要动版本号。** 一个版本号从定下来到发出去之间可以装任意多个改动，
每修一个功能就 +1，版本号就失去了意义——用户看到 Beta.2 / Beta.3 / Beta.4 连着三个包，
分不清哪个才是「这一版」。内部测试包随便打多少次，版本号始终是同一个。

### 允许 +1 的条件（两条同时满足）

1. **GitHub 与 GitCode 的 Releases 里都已经有这个版本号**（两端的 tag 都存在）；
2. **用户明确说要发新版本**（一句「升版本」「发版」都算，自己觉得该升不算）。

少一条就不动。只有一端有 tag 说明同步还没做完，这时 +1 会让另一端的更新源落后一个版本。

查两端现状（看返回里有没有目标 tag）：

```bash
curl -s "https://api.github.com/repos/AstraBrew-Labs/AstraBrew-Launcher-Win/releases?per_page=20" \
  | python -c "import sys,json;print([r['tag_name'] for r in json.load(sys.stdin)])"

curl -s "https://api.gitcode.com/api/v5/repos/AstraBrew-Labs/AstraBrew-Launcher-Win/releases?per_page=20" \
  | python -c "import sys,json;print([r['tag_name'] for r in json.load(sys.stdin)])"
```

### 加多少

- 平时只把 `ChannelIteration` 加 1（`Beta.1` → `Beta.2`）。
- `VersionPrefix`（`0.3.0`）只在用户明确要求升小版本 / 修订号时才动；改它等于换一个系列，
  `ChannelIteration` 同时归零。
- **不要跳号**：Beta.3 没发过就直接用 Beta.3，会让人以为中间丢了一个版本。

### 自增多了要改回去

如果当前版本号已经超过「最后一个两端都有的 tag + 1」，说明之前多增了，**直接改回去**：
未发布的号没有语义，可以随便复用。判断依据永远是两端的 Releases，不是本地打包记录。

## 更新日志（`CHANGELOG.md`）

`CHANGELOG.md` 是改动记录的唯一去处，也是 Releases 简介的来源：启动器「检查更新」后
显示的那段文字，读的就是 Release 的简介（`LauncherRelease.Notes`）。

### 写什么

- 分 `新增 / 修复 / 优化` 三类，一条一句，句尾不加句号。
- **只写用户能感知的改动**：「修了更新渠道的默认值」要写；「重构了 SettingsStore」不写。
- 写人话，不写提交信息那种流水账——这段文字最终会原样显示在用户的关于页上。
- 提到版本或渠道时写全（`0.3.0-Beta.2`），不要写「上一版」。

### 什么时候写

- **改完就写，进「未发布」**。不要等打包时回忆，更不要用 git log 反推。
- 同一次改动涉及几处，就补几条；合并同类项，一件事别写三行。

### 什么时候落版本号

- **只在发布时**（用户确认发版）把 `## [未发布]` 改成 `## [0.3.0-Beta.N] - YYYY-MM-DD`，
  日期取发布当天。
- 内部测试包**不落版本号、不新开小节**：改动一直累积在「未发布」下，同版本号可以打任意多次包。
- 发布后立刻在顶部补一个空的 `## [未发布]`，下次改动有地方写。

### 与打包的配合

- 包名带版本号（`AstraBrewLauncher-0.3.0-Beta.2-win-x64.zip`）；版本号没变时重新打包会
  **覆盖同名文件**，这是预期行为，不是 bug。
- 发布到 Releases 时把该小节正文粘进简介；标题用 tag 名，正文里不要再写一遍版本号。

## 打包（安装包 / 免安装包）

一条命令出三件套，产物按渠道分目录放（**每次打包先把目标目录清空**）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\package.ps1 -Configuration Debug
powershell -NoProfile -ExecutionPolicy Bypass -File tools\package.ps1 -Configuration Release
# 可选 -Platform arm64 / x86
```

输出到 `dist\<配置名>\build\`（`dist\Debug\build`、`dist\Beta\build`……），每个渠道一个目录，
根目录不再散落产物目录（整个 `dist/` 已进 `.gitignore`）：

| 文件 | 用途 |
|---|---|
| `AstraBrewLauncher-<版本>-win-<架构>.zip` | 免安装包，**更新版本用它**：解压出来就是 exe，整目录覆盖即可 |
| `AstraBrewLauncher-<版本>-win-<架构>.msi` | MSI 安装包（per-user，装到 `%LocalAppData%\Programs\AstraBrew Launcher`，免管理员） |
| `AstraBrewLauncher-<版本>-win-<架构>-setup.exe` | MSI 外面那层 Burn 引导程序，双击装、带进度与许可页 |
| `SHA256SUMS.txt` / `build-info.json` | 校验与元数据，更新源直接读 `build-info.json` |

**打包成功 = 退出码 0**：脚本末尾有显式 `exit 0`。别删它——脚本里最后一次原生命令是 `robocopy`，
它「成功复制了文件」也返回 1，不归零的话调用方（CI、手动）会把一次成功的打包判成失败。
前面所有出错路径都是 `throw`（`$ErrorActionPreference='Stop'`），走不到末尾，所以不会掩盖真错误。

- 打包用的 WiX 是**仓库里的本地工具**（`dotnet tool`，见 `.config/dotnet-tools.json`），
  版本锁在 **5.0.2**。**不要升到 7.x**：v7 起要先接受 OSMF 收费条款（WIX7015），
  而 5.x 仍然免费（MS-RL）。`setup.exe` 需要的 Burn 扩展由脚本自己补：
  `wix extension add -g WixToolset.BootstrapperApplications.wixext/5.0.2`（版本号必须跟工具一致，
  装成 7.x 会报 WIX6101）。
- **分发包一律自包含**：脚本强制 `--self-contained true -p:WindowsAppSDKSelfContained=true`，
  用户不用先装 .NET 运行时和 Windows App Runtime。项目里 Release 保持框架依赖是为了走 MSIX/商店，
  两者不冲突——只有打包这条链路强制自包含。
- **`PublishTrimmed=false` 是硬要求**：非 Debug 配置在 csproj 里开了裁剪，但 WinUI 的资源加载走反射，
  裁完启动时找不到资源直接崩。脚本显式关掉，别把它删掉。
- 路径与命名：`AstraBrewLauncher-<ProductVersion>-win-<rid>`，版本号取自发布出来那份 dll 的
  `ProductVersion`（去掉 `+<sha>`）。MSI 的 `ProductVersion` 只能是纯数字 `a.b.c`，渠道后缀与迭代号进不了 MSI；
  Bundle 要四段，脚本补 `.0`。
- 真正的安装逻辑全在 `installer/Package.wxs`：文件表用 `<Files Include="$(var.PublishDir)\**" />`
  **自动生成**，子目录（`Assets\`、语言资源）原样保留，新增资产不用改 wxs。
  `installer/Bundle.wxs` 只负责把 MSI 串起来，许可读线上那份（`LicenseUrl`），包里不带 rtf。
- **`AstraBrew Launcher.exe` 在跑的时候打不了包**：输出目录被占用，PRI 生成会以 PRI210 失败
  （报错信息看不出是这个原因）。脚本开头会先查进程并直接提示。
- 已知无害告警：`wix msi validate` 会刷一片 ICE91（per-user 目录不随 ALLUSERS 变化），可以忽略。
- 脚本用 **UTF-8 with BOM** 存（Windows PowerShell 5.1 不带 BOM 会按 GBK 读，中文全乱），
  改完记得确认 BOM 还在。

## 私有协议 `launcher-astrabrew://`

浏览器里点一个链接就能把启动器唤起来（文档站、下载页的「打开启动器」按钮就靠它）。
注册表结构是 Windows 认的那一套，写在 **HKCU**（不需要管理员）：

```
HKCU\Software\Classes\launcher-astrabrew
    (默认)                       = URL:AstraBrew Launcher Protocol
    URL Protocol                 = ""            ← 空字符串，缺了它 ShellExecute 不认
    DefaultIcon\(默认)            = "<exe>",0
    shell\open\command\(默认)     = "<exe>" "%1"
```

两条注册路径，**同一份结构**，不要各写一套：

| 渠道 | 谁注册 | 谁删除 |
|---|---|---|
| 安装包（MSI / setup.exe） | MSI 的 `UriSchemeRegistration` 组件（`installer/Package.wxs`） | 卸载时 MSI 自动删（keypath 是根键默认值，整棵树随之清掉） |
| 免安装包（zip） | 进程启动时 `UriScheme.EnsureRegistered()` 自查补写 | 不删（便携版没有卸载概念） |

- **便携版不抢占有效注册**：如果已有 command 指向的 exe 还在盘上（多半是装好的 MSI 版），原样留着；
  只有「没注册」或「指向已删除的旧路径（文件夹被挪走 / 被删）」时才按当前 exe 重写。
  注册表写不进去（组策略）只该让唤起失效，不许挡住启动——所以整段 `try/catch` 静默。
- **单实例走「互斥量 + 命名管道」**（`Services/SingleInstance.cs`），不用 WinAppSDK 的 `AppInstance`：
  后者对没有包身份的 unpackaged 构建并不可靠。带链接启动时若已有实例在跑，第二个进程把链接递过去后
  **直接退出**，绝不多开窗口；**不带参数的第二次启动仍然照常开新窗口**（保持原有行为，别顺手改成单实例）。
- 路由就是导航项 Tag：`dashboard / tavern / versions / extensions / resources / workbench / console /
  settings / about`；`open`、`home`、`index` 都当仪表盘。**未知路由只前置窗口、不切页**——
  任何网页都能把我们叫起来，但它没资格把用户从正在做的事上带走。
- 也不要在协议里做有副作用的动作（启动/停止酒馆、安装组件）：一条链接就能触发，风险不对等。
- 前台化必须 `Activate()` **再加** `SetForegroundWindow`（`MainWindow.BringToFront`）：
  从浏览器唤起时我们是「被别的进程拉起来的」，只 Activate 往往只在任务栏闪一下。
- 实测过的四种情形：链接冷启动落页、运行中转发切页、未知路由不动、指向失效路径的自愈。

## 更新检测与自动更新

启动器自己检查新版本、下载并换掉自己。涉及三个文件：
`LauncherVersion`（版本解析与比较）、`LauncherRelease` + `LauncherUpdateSource`（发布源与归一化）、
`LauncherUpdateService`（缓存、下载、校验、替换、重启）。

### 源顺序（**固定三段，不看加速开关**）

```
GitCode → 加速 + GitHub → 直连 GitHub
```

- 地址常量在 `LauncherUpdateSource.UrlOf`，顺序在 `Order`，**不要**在别处再写一套。
- 第二档用 `GithubAccel.ApplyAlways`（无视 `LauncherSettings.GithubAcceleration`）：
  开关管的是「日常下载走不走中转」，不是「更新时不许兜底」。中转带 Token 池，能绕开匿名 60 次/小时。
- **200 + 空数组不算成功**：GitCode 的镜像仓库常常还没同步 release，必须继续往下试，
  否则用户会被告知「已是最新」。
- 只有全部失败才报错，界面按 `UpdateFailure`（Network / Timeout / RateLimit / Server / Payload / Empty）
  取对应文案——**别把中文塞进状态里**。

### 两条必须守住的规则

1. **渠道默认跟随当前版本**：关于页四档——跟随当前版本 / 稳定版 / 测试版 / 预览版
   （`UpdateChannelSetting.Auto / Stable / Beta / Alpha`，顺序即界面下标）。
   落盘在 `settings.toml` 的 `[update] channel`（`auto | stable | beta | alpha`）+ `channel_explicit`
   （用户是否手动定过）。
   - `Auto` 由 `LauncherSettings.DefaultUpdateChannel` 按构建渠道推导：
     Alpha → 预览、Beta → 测试、**其余（Release / Debug）→ 稳定**。
     规则是「下拉里没有对应档位的构建就回落稳定」——开发版没有这一档，也没有发布过 debug 包，
     跟着任何测试/预览线都只会收到不该装的东西。查更新一律走 `EffectiveUpdateChannel`。
   - **`channel_explicit` 是后加的标记**：老配置里只有 `channel`，而且旧版本每次落盘都写
     （连默认值也写），分不清是用户选的还是默认值。缺失时一律按「没定过」→ Auto，
     否则从 Beta.0 升上来的测试版用户会一直卡在稳定线上，看起来「修了跟没修一样」。
   - 用户手动选过之后（含选回「跟随当前版本」）标记为 true，此后不再跟随构建渠道变化。
   - **没有「开发版」档**：debug 包不对外发布，选了也没东西可更。
   - 切渠道会立刻强查一次，缓存里带渠道标识，切完旧结论自动作废。
2. **只收所选渠道的发布**：Debug 版装上 beta 包会把渠道标记改掉，那种「更新」比不更新更糟。
   筛选在 `LauncherRelease.PickLatest(releases, channel)`。

### tag 命名（两种都要认）

```
[type]-[版本号]      Beta-v0.0.0   beta-v0.3.0   Alpha-v1.2.3   stable-v0.3.0
v[版本号]-[type]     v0.0.0-Beta.0 v0.3.0-Beta.0 v1.0.0-preview.2
```

`LauncherRelease.DetectChannel` 的做法是**按非字母字符切词再比关键字**（不看开头/结尾）：
版本号里不可能出现 alpha/beta，扫全串安全，也顺手覆盖 `stable-v1.2.3`。
`v0` / `v1` 这种 token 先去掉前导 v 再比，`preview` 归一成预览（Alpha）。
一个渠道词都没有 = 稳定版。

### 比较前必须剥渠道词

远端 tag 是 `beta-v0.3.0`（版本段没有 `-Beta.0`），本地是 `0.3.0-Beta.0`。
不剥的话 `0.3.0 > 0.3.0-Beta.0`，装完还是同一个包，于是每次检查都提示更新——死循环。
实现是 `LauncherVersion.WithoutChannel(channel)`，**迭代号（第四个数字 / 后缀末位数字）照常参与比较**，
所以 `0.3.0-Beta.1` 仍然比 `beta-v0.3.0` 新。

3. 远端版本必须**严格高于**本地才算有更新：仓库里还挂着 0.0.x 老发布，绝不能提示降级。

### 资产挑选

- GitCode 的 `assets` 里混着四个 **`type: "source"` 的源码归档**（`beta-v0.3.0.zip` 这种），
  `LauncherRelease.Parse` 直接跳过它们，否则会把源码包当安装包下下来。
- zip 三档退化：新命名 `AstraBrewLauncher-*.zip` → 含 `launcher` → 任意 zip；同档优先含当前架构（`win-x64`）。
- 安装版挑 `*-setup.exe`（其次 `.msi`），走 MSI 升级；免安装版挑 zip。

### 缓存与频率

- 检测结果落盘 `%LocalAppData%\AstraBrew Launcher\update-check.json`，有效期 **6 小时**。
  启动时的静默检查吃缓存；**用户点「检查更新」永远强制走网络**。
- 缓存写的是 GitHub 形状的最小 JSON，读回来直接复用 `LauncherRelease.Parse`，不维护第二套反序列化。

### 替换与重启（最容易出事的一段）

- 便携版：zip 解压到**程序目录旁边的 `<目录>.new`** → 外部脚本等本进程退出 → 旧目录改名 `.old` →
  新目录顶上 → 启动 → 删 `.old`。**不要用 robocopy 往程序目录里增量覆盖**：
  发布包与本地构建输出的文件集合不同（build 目录多 xbf / appxrecipe / pdb），
  新旧混装会在启动时 0xC000027B 崩掉，而且一条日志都没有——踩过。
- 目录交换失败要**回滚**（把 `.old` 改回去）并拉起旧版本：更新失败最多是「版本没变」，
  不能变成「程序没了」。
- 安装版：脚本等退出后静默跑 `setup.exe /quiet /norestart`，由 MSI 处理文件、快捷方式与卸载记录。
- 脚本全程写 `%TEMP%\astrabrew-launcher\update.log`（每步一行）。出问题先看这个，不要靠猜。
- `Start-Process` 必须带 `-WorkingDirectory <程序目录>`：缺省继承调用者的 cwd，依赖解析会找空。
- 启动时 `LauncherUpdateService.CleanupStaging()` 清掉上一次留下的 `update\` 与 `.old` / `.new` 残渣。

### 更新进度窗口（`installer/Updater`）

启动器一退出，主界面就没了；换文件/跑安装这段（便携版十几秒、MSI 几分钟）要有自己的窗口。
那是一个**独立的小 exe**（`AstraBrewLauncher.Updater.exe`，单文件自包含，只依赖 User32 + GDI32），
随包分发，由 `tools/package.ps1` 在第 3 步之后 publish 进发布目录（失败必须 throw，不许产出没有它的包）。

流程：`BeginInstall` 把 updater 复制到 `update\<版本>\` 再启动 → 它等旧 PID 退出并探测 exe 句柄释放
→ 便携版做目录交换 / 安装版跑 `setup.exe /S` → 启动新版并带 `--update-token <guid>`
→ 新版主窗口 `Activated` 后 Set 同名事件 → 更新器收到就关窗。
没有 updater 时（旧包、被删、`--probe` 不过）完整回退原来的 PowerShell 脚本，行为不变。

**五条必须守住的规则**

1. **updater 绝不能从程序目录里跑**：它自己的 exe/dll 会占着目录，`Directory.Move` 必然 Access denied。
   先复制到 `update\<版本>\`（`TryPrepareUpdater`）。测试时也一样——直接跑 `app\AstraBrewLauncher.Updater.exe`
   去换 `app`，100% 失败。
2. **字体必须从临时副本加载**：`AddFontResourceExW` 会把 ttf 映射进进程并持有到退出，
   从程序目录加载等于把目录钉死（实测改名 60 次 × 500ms 全 Access denied）。先复制到
   `%TEMP%\astrabrew-updater\ui-font.ttf` 再注册（`Gdi.cs` 的 `FindEmbeddedFont`）。
   **同理，任何"更新期间还活着的进程"都不要从目标目录加载资源。**
3. **改名重试给 30 秒**（60 × 500ms）：启动器退出后杀软/索引器还会扫一遍目录，扫描期间改不了名。
   只给 10 秒会把正常更新误判成「目录被占用」。
4. **互斥量 + 一次性 token**：`Local\AstraBrewLauncher.Updating` 表示"正在更新"；
   `Local\AstraBrewLauncher.UpdateReady.<token>` 表示"新版起来了"。用户双击旧快捷方式时没有 token，
   `UpdateGate` 弹「正在更新，请稍候」后退出——**不要再开第二个窗口**。
   保险：互斥量在但更新窗口不在超过 1.5 秒，就放行（宁可双开，不能把人锁在门外）。
5. **失败窗口不许自动关**：`Failed` 之后兜底逻辑必须跳过 `WM_CLOSE`，否则错误原因一闪而过。
   失败态给「打开启动器 / 查看日志 / 关闭」，日志路径固定 `%TEMP%\astrabrew-launcher\update.log`。

进度是**阶段式**的（等待退出 5 → 准备 10 → 交换到 72 / 安装到 85 → 启动 90 → 等窗口 96 → 100）：
执行段用指数逼近缓慢爬升并**硬封顶**，`100` 只在收到就绪事件后由状态机显式设置——走满再卡住
是最像"死机"的形态。阶段切换要先快速追到该段起点，否则会出现"文案说在等新版本、数字还 5%"。

窗口视觉：432×176、圆角 8（Win11 走 `DWMWA_WINDOW_CORNER_PREFERENCE`，Win10 退回 `SetWindowRgn`）、
顶部 2px 强调色细带、前 6 秒置顶之后取消、`WM_CLOSE` 在更新中直接忽略。
配色跟 `[ui] theme` 走，`system` 时读 `AppsUseLightTheme`；缩放取 `[ui] scale`。
**不要**用 WinForms / System.Drawing——多引一个框架，单文件体积翻倍，而这里只画一条进度条。

### 界面

- 关于页是唯一入口：按钮与右侧状态行是**状态驱动**的（Never / Checking / UpToDate / Available /
  Downloading / Installing / Failed / NoChannelRelease），
  **这两处文本不能挂 `Loc.Text`**——Loc 在首帧会把文本重置回资源值，把「正在下载 42%」直接盖掉
  （踩过：状态行永远显示「尚未检查更新」）。初值在构造函数里 `ApplyUpdateState()` 给。
- 「更新渠道」是 hero 卡右上角、三枚胶囊下面那组「标签 + ComboBox」（`UpdateChannelSelect`，
  四项：`About.Channel.Option.Auto` + `Option.0/1/2`，**顺序必须与 `UpdateChannelSetting` 一致**，
  也就是「跟随当前版本」必须排最前）。`UpdateChannelHint()` 把当前实际跟的线写进 ToolTip——
  只显示「跟随当前版本」四个字，用户看不出到底会不会收到测试包。
  那组控件带 `Margin="0,15,0,0"`，用来和**左列简介**（「装环境、管版本…」那行）拉到同一水平线——
  左列是「40 高的标识 + 10 间距 + 一行简介」，改标识高度或间距时这个 15 要跟着改。
  回填 `SelectedIndex` 时必须用 `_syncingChannel` 挡住 `SelectionChanged`，否则「回填」会被当成
  用户切换，白跑一次强制检查。
- **检测到新版本就地把更新日志显示出来**：hero 卡里更新按钮下方那块 `ReleaseNotesPanel`，
  内容是 Release 的简介（`LauncherRelease.Notes`）。只在 `Available / Downloading / Installing`
  三种状态出现，其余状态收起——没新版却挂着上一轮的日志，看着像还有更新没装。
  日志是 Markdown，整理规则在 `Services/ReleaseNotes.cs`（标题去 `#`、列表换 `•`、
  去加粗、`[文字](地址)` 展开成「文字（地址）」），**版本页的酒馆发布说明共用这一份**。
- **开发版（Debug）不参与自动检查**：`LauncherUpdateService.AutoCheckEnabled` 为 false 时，
  启动后不查、进关于页不自动回填，状态行直接写「开发版不自动检查更新」。
  手动点按钮、手动切渠道仍然会查——那两条是用户主动行为，留着方便验证发布。
- 「当前版本」右边那枚胶囊同样按状态显示（绿「已是最新」/ 蓝「有新版本」/ 未知就隐藏），
  不要写死成「已是最新」。
- 启动后 15 秒做一次静默检查（`App.CheckUpdatesInBackgroundAsync`），有新版只发一条通知，
  点「查看」跳到关于页。**绝不在启动阶段偷偷替换文件**。

## 多语言（中 / 英）与文案规范

### 存储：`Strings/<语言>/Resources.resw`

- `Strings/zh-CN/Resources.resw` 是**源语言，必须 100% 完整**；`en-US` 允许残缺，缺条目自动回退中文。
- key 写法 `模块.元素.属性`，例如 `Settings.Row.Language.Title`、`Shell.Nav.About.Content`。
  前缀固定为 `Common / Shell / Dashboard / Tavern / Versions / Extensions / Resources / Workbench /
  Console / Logs / Settings / About / Setup / Dialog / Notify / Enum / Error / Format`。
- **叶子必须带后缀，且同一前缀不能既当资源又当范围**（血泪教训，报了三种 PRI 错）：
  - ❌ `Settings.Level.Simple` + `Settings.Level.Simple.Title` → `PRI278`（同一实体既是资源又是范围）；
  - ✅ `Settings.Level.Simple.Label` + `Settings.Level.Simple.Title`；
  - ❌ `Settings.Row.Git.Description` + `Settings.Row.Git.Description.System`；
  - ✅ `...Description.Bundled` + `...Description.System`（一律带变体后缀）；
  - ❌ 同名 key 写两次（例如静态版与带 `{0}` 的版本并存）→ `PRI277` 值冲突。
    改文案时**改原条目**，不要追加同名条目；加完跑一次去重检查。
- csproj 里**不要**写 `<PRIResource Include="Strings\**\*.resw" />`：BuildTools.MSIX 已默认收录，
  再写一条会撞 `NETSDK1022 重复项`。只保留 `<DefaultLanguage>zh-CN</DefaultLanguage>`。
- `Package.appxmanifest` 的语言显式写成 `zh-CN` + `en-US`（原来是 `x-generate`，
  手动 register 的 AppX 里会只剩一条 EN-US）。

### XAML 侧：用 `loc:Loc.*`，**不要用 `x:Uid`**

```xml
<NavigationViewItem controls:Loc.Content="Shell.Nav.About.Content" Tag="about" />
<TextBlock controls:Loc.Text="Shell.Title.Subtitle.Text" />
<TextBox controls:Loc.Placeholder="Tavern.Port.PlaceholderText" />
<Button controls:Loc.ToolTip="Common.Refresh.ToolTip" />
<controls:SettingRow controls:Loc.Property="Title:Settings.Row.Language.Title" ... />
```

`x:Uid` 在本项目**不可用**（踩过）：WinUI 的 x:Uid 解析依赖「PRI 索引名 ↔ 应用身份」对齐。
本项目的 PRI 索引名是包标识 `4f424de3-…`（来自 AppxManifest），
而直接跑 exe（Debug / Alpha / Beta / Release 都是 unpackaged）时进程没有包身份，运行时按进程名找索引，
对不上就**静默失效**——元素文字为空，日志里一条错误都没有。
`Views/Controls/Loc.cs` 走 `L`，两种运行方式下都正常，缺 key 时还会把 key 全名显示出来。

**自定控件首选「资源键属性」而不是 `Loc.Property` 反射**：

```xml
<controls:SettingRow TitleKey="Settings.Row.Theme.Title"
                     DescriptionKey="Settings.Row.Theme.Description" />
<controls:SegmentedPicker OptionsKey="Settings.Theme.Option" />   <!-- 需配 .Count 与 .0/.1/.2 -->
```

- `SettingRow.TitleKey/DescriptionKey`：控件自己订阅 `LanguageSwitch.LanguageChanged` 重取，
  页面不用维护对照表。**说明随状态变的那几行（字体 / 代理状态 / Git 版本 / 通道 / 加速）只设 TitleKey**，
  说明由页面按状态填（`L.Get/L.F`）。
- `SegmentedPicker.OptionsKey`：选项文字是自己 new 的 TextBlock，同样由控件自己重建。
- 换语言时控件重建/重取会触发 `SelectionChanged`：页面若在重建期间写设置，必须用 `_sync` 挡一下。
- `Loc.Name`：无障碍名（`AutomationProperties.Name`），图标按钮没有可见文字时全靠它。
- **凡是「文案属性」的自定控件，都给它加一对 `*Key` 属性**，而不是让页面拿代码赋值：
  `SettingRow.TitleKey/DescriptionKey`、`SegmentedPicker.OptionsKey`、
  `OnboardingRailItem.TitleKey/SubtitleKey`、`CheckRow.TitleKey/DetailKey`。
  实现统一是「setter 里 `L.Get` + `Loaded` 订阅 `LanguageSwitch.LanguageChanged` 重取」，
  这样页面只写 XAML，换语言时控件自己刷。
  注意这些控件的 `Title`/`Subtitle` 是**普通属性**（不是 DP），XAML 里不能挂 `Loc.Property`
  （同一元素只允许出现一次该附加属性，`Title` 与 `Subtitle` 会打架）。

### C# 侧：`Services/L.cs`

- 设置搜索直接索引两份 `.resw` 的设置行（作为 EmbeddedResource 嵌入，不重复注册 PRI）。无包环境中 MRT 的单独语言上下文可能仍然返回显示语言。`L` 只缓存当前语言命中的资源模板，换语言即清空。
- `L.Get(key)`：取不到时**返回 key 原文**（界面上一眼能看见拼错），DEBUG 下写 `%TEMP%\astrabrew-launcher\i18n.log`。
- `L.F(key, args)`：带参数的句式。resw 里写完整的一句话（`{0}`），**禁止**代码里「前半句 + 变量 + 后半句」，
  英文语序不一样，拼出来一定是错的。
- `L.GetOrEmpty(key)`：可选条目，空串交给控件自己隐藏（`SettingRow.Description` 就是这么做的）。
- 键里的点会被 MRT 编成层级（PRI dump 里是 `Resources/Shell/Nav/About`），
  `L` 内部点写法与斜杠写法都试一遍，调用方只写点。`L` 线程安全（`AppNotify` 会从后台调）。

### 语言设置与生效

- 设置项 `ui.language`：`system / zh-CN / en-US`（值别改，存量配置在用）。
- `Services/LanguageResolver.cs`：`System` 走 `GetUserDefaultUILanguage()`（Windows 显示语言），
  退化顺序 = `.NET CurrentUICulture` → `ApplicationLanguages`。**只有两种结果**：中文系统给 `zh-CN`，其余给 `en-US`。
  不要用 `Windows.Globalization.GlobalizationPreferences`（unpackaged 会抛）。
- 启动顺序（`App.xaml.cs`）：`SettingsStore.Load()` → `L.Initialize()` → `InitializeComponent()`。
  晚一步，首帧就是旧语言。
- **切换是实时的，不重建窗口**（`Services/LanguageSwitch.cs`）：

  ```
  L.SetLanguage(tag)            // 改 ResourceContext.QualifierValues["Language"]
    → Loc.RefreshAll()          // 把登记过的 loc:Loc.* 元素按新语言重刷
    → App.MainWindow.RefreshLocalizedText()   // 标题栏里由代码写入的文案
    → LanguageChanged 事件      // 各页面刷自己用代码赋值的文案
  ```

  实测一次切换 **6~17 ms**，窗口、页面实例、滚动位置、正在跑的酒馆全都不动。
  早先是「新建窗口 + 关旧窗口」，观感像重开一次软件，已废弃。

- `L` 的语言挂在 **`ResourceContext`** 上（`_context.QualifierValues["Language"] = tag`），
  改完下一次 `GetValue(key, context)` 就是新语言。**别用「重建 ResourceManager」或依赖
  `PrimaryLanguageOverride` 单独生效**——前者要重启，后者只管系统对话框。
- 页面若在代码里给控件赋文案（`SettingRow.Title`、胶囊提示等），必须订阅
  `LanguageSwitch.LanguageChanged` 刷新，并在 `Unloaded` 里退订；
  XAML 里写 `controls:Loc.*` 的不用管，`Loc.RefreshAll()` 会统一处理。
- **「由状态拼出来的文案」不要设 `Loc`**：那些元素在 XAML 里留空，页面在
  `LanguageChanged` 里重跑一遍「按当前状态渲染」的方法即可。仪表盘的做法是
  `ApplyMetrics(_lastMetrics)` + `SyncFromCatalog/SyncFromShared/ApplyModeVisibility/SyncServiceScope/SetServiceRunning`，
  关于页是 `ApplyChannel/ApplyBrandLockup/ApplyUpdateState`。
  缓存一份最近的状态（如 `_lastMetrics`）比换语言时重新扫盘划算。
  若某个状态机只有「当前值」没有留痕（例如「正在检查更新」），补一个字段记住它，
  否则换语言会把界面重置成初始态。
- **图片类品牌资产不随语言变**：`Assets/brand-lockup-*.png` 里印着中文「星酿启动器」，
  英文界面必须换成纯文字（`AboutPage.ApplyBrandLockup`），不要指望翻译图片。
- `Loc` 用**弱引用**登记元素（`Tracked`），卸载的页面不会拖住内存，重刷时顺手清理死引用。
- 兜底路径（`LanguageSwitch.Rebuild`）只在资源上下文切不动时才走：重建窗口，
  旧窗口的 `OnClosed` 靠 `IsRebuilding` 跳过 `DesktopWindow.Close()` 与 `TavernRuntime.Shutdown()`。
  为此 `MainWindow` 保留 `IsOnboardingVisible`、`PersistGeometryForReload()`、`DetachContent()`、
  `NavigateTo(tag, force)`，以及 `TavernInstances.Changed` 的**具名**处理器（lambda 退订不掉）。

### 文案规范

| 角色 | 中文 ≤ | 英文 ≤ | 结构 |
|---|---|---|---|
| 主文案（Title / 导航 / 按钮） | 14 字 | 34 字符 | 名词或动词短语，不带句号 |
| 说明（Description / 灰字） | 22 字 | 60 字符 | 「是什么」+ 可选「会怎样 / 怎么做」 |
| 通知标题 / 正文 | 10 / 22 字 | 24 / 60 字符 | 结论 + 下一步点哪儿 |
| 错误 | 22 字 | 60 字符 | 哪里坏了 + 怎么办，不贴异常原文 |

- 技术细节三个去向：`ToolTip`（字段值域 / 协议名）、日志文件（异常 / 命令行 / 退出码，**不译**）、
  高手版 `FieldHint`（config.yaml 键名，等宽小字，小白版隐藏）。
- 小白 / 高手双层：`..Description` 与 `..Description.Advanced` 成对，后者是同句的加长版。
- 术语表：内置实例 / 本地实例 / 依赖 / 运行环境 / 下载源 / 镜像 / GitHub 加速 / 代理 /
  普通·桌面·服务器模式 / 白名单 / 酒馆配置 / 扩展 / 资源 / 首次引导 / 稳定通道·预览版·测试版·开发版 / 更新。
  不译：AstraBrew Launcher、SillyTavern、Node.js、npm、Git、Caddy、PM2、WebView2、GitHub/Gitee/GitCode、
  npmmirror、config.yaml 键名、路径、版本号。
- **不要拿文案当逻辑**：状态一律走枚举/布尔，不许比较中文字符串。已清理的四处（B1）：
  - `RuntimeTaskUpdate.State`（`RuntimeTaskState`）：安装进度的「准备中/完成/失败」，原来比较 `Message == "完成"`；
  - `GithubProbeResult.RouteKind`（`GithubRouteKind`）：403 卡片判断「是不是加速线路被限流」，
    原来比较 `Route == "加速"`；`Route` 只留作显示；
  - `MirrorTrial.Cancelled`：测速的「已取消」，原来比较 `Error == "已取消"`；
  - `ChatMessageItem.IsUser`：聊天记录的用户/角色竖条，原来比较 `Role == "用户"`。
  其它同类：`TavernReleases` 的「限流条目」用列表差集而不是 `Contains("被限流")`；
  `SystemProxyState.Kind`（`SystemProxyKind`）决定说明文字，不再往状态里塞中文句子。
  `OnboardingMigration.IsFileInUse` 是唯一例外：它匹配的是 **Windows 自己的异常消息**，与界面语言无关。

### 自检

`tools/check-strings.ps1`：检查中英 key 一致、`{0}` 占位符一致、代码与 XAML 里引用但资源里没有的 key、超长告警。
（脚本必须是 UTF-8 **带 BOM**，否则 Windows PowerShell 5.1 按 ANSI 读，中文全乱。）

## 按钮圆角

所有按钮圆角统一 8（与卡片同档），不要出现 4 以下的按钮圆角。

- 全局默认值在 `Styles/Controls.xaml` 顶部的隐式 `Button` 样式里，覆盖所有没显式挂 Style 的
  按钮（含代码里 `new Button` 出来的）；动态切回普通按钮用 `StandardActionButtonStyle`，
  不要给 `Style` 赋 `null`，它会跳过隐式样式，导致圆角变成 0；
- 显式挂 Style 的按钮不受隐式样式影响，各自样式里必须自己写 `CornerRadius=8`
  ——新增按钮样式时照抄这条；
- 强调按钮用 `AccentActionButtonStyle`（= 框架 `AccentButtonStyle` + 圆角 8），
  不要直接挂框架的 `AccentButtonStyle`，它的圆角来自 `ControlCornerRadius` 的 4；
- 弹窗里由 `DefaultButton` 自动套上的强调按钮拿不到自定义 Style，需要在该 `ContentDialog`
  上写 `dialog.Resources["ControlCornerRadius"] = new CornerRadius(8)`。
- 例外：`ChipCloseButtonStyle`（14×14 的标签小叉）保持 7，等于圆形。

> 不要把 `ControlCornerRadius` 全局改成 8 —— 那会连带改掉输入框、下拉框、滑块等一大片控件。

## PM2 托管（关闭启动器后继续运行）

分工：`Services/Pm2Installer.cs` **只负责装**；`Services/Pm2Service.cs` 负责起 / 停 / 删 / 列。
两者别混——装包与改 daemon 进程表是完全不同的失败模式。

- **用 node 跑 `<InstallRoot>\node_modules\pm2\bin\pm2`，不走 `pm2.cmd`**：后者要先起 cmd.exe，
  退出码与输出编码都会拐一道弯，拿不到真实失败原因。
- **环境变量只能靠 ecosystem 的 `env` 字段传**：PM2 拉起的进程继承的是 **daemon** 的环境，
  不是我们调 pm2 的那个子进程环境。代理、`GIT_CONFIG_GLOBAL`、`NODE_OPTIONS`、PATH 全写在
  `logs\runtime\pm2\<app>.ecosystem.json` 里，每次启动前重写。
- **`args` 里不能再放 `server.js`**：ecosystem 的 `script` 已经是它，重复会变成
  `node server.js server.js`，酒馆直接起不来。
- **PATH 只放 node / git / System32**（`BuildPm2Path`）：照抄 `BuildPath` 会把整个宿主 PATH
  写进 json，文件撑到几十万字符，还把这些无关目录带进常驻进程。
- **`--interpreter` 必须是 node 绝对路径**：daemon 常驻，它的 PATH 停留在自己第一次被拉起时，
  用户后来切换内置 / 系统 node，daemon 不会跟着变。
- **启动判定以端口为准，`jlist` 只是辅助**：`pm2 start` 的退出码只代表「注册成功」；
  而 `jlist` 在部分 Windows 环境会返回空表（PM2 依赖 wmic 之类的系统工具，被组策略或安全软件
  拦掉就会这样）。所以：超时后先查表、再给端口 6 秒，**端口在听就算托管成功**；
  等待就绪时 `app is null` 不判死，只有明确 `errored/stopped` 才提前失败。
- **停进程只用 `pm2 delete`，绝不对 PM2 的子进程用 taskkill**：PM2 会发现进程没了并 autorestart，
  形成「杀掉又占端口」的死循环。同理，端口预检的 `ReleaseOwnAsync` 必须传
  `skip: pid => pm2Pids.Contains(pid)`。
- **不做 `pm2 save` / `pm2 startup`**：前者会让 `pm2 resurrect` 复活我们已删的 app，
  后者往注册表加东西、卸载不干净。每次启动都是先 `delete` 再 `start`，表里永远是最新的。
- **命名不带版本号**（`astrabrew-tavern-builtin` / `astrabrew-tavern-local-<hash8>`）：
  换版本不该换名字，否则每次换版都在表里留一个删不掉的旧 app；本地实例用路径哈希，
  避免中文路径进命令行。起新 app 前 `DeleteSiblingsAsync(null)` 清场。
- **日志回灌必须按前缀扫目录**：PM2 在重启过 / 多实例的情况下会把输出写成
  `<app>-out-0.log`、`<app>-err-1.log`，只盯 `<app>-out.log` 会永远读到空文件——
  这正是「托管后控制台没有酒馆输出」的直接原因。`Pm2LogTail` 每次轮询枚举
  `<app>-out*.log` / `<app>-err*.log`，新文件从 0 读，已有文件按 offset 续读。
- **接管时控制台用存档，不从 PM2 重放**（`StartTail(appName, adopted: true)`）：控制台的内容由
  `ConsoleArchive`（`logs\runtime\console.log`）提供，关掉启动器时是什么样，重开就是什么样。
  从 PM2 的 out 文件重放会缺我们自己的行（`$ pm2 start …`、启动耗时…）、时间戳全变成「现在」，
  内容结构每次都不一样——用户明确否掉过这条路。
- 只有在**连存档都没有**时才退回「回放最后 64 KB + `Run.Log.TailHistory` 提示」
  （首次升级上来的用户）。判断依据是 `_consoleHistoryLoaded`，不要读 `_logs.Count`
  （那是 UI 线程的集合，后台线程读它是数据竞争）。
- 本次新启动则从 0 读（文件刚被 `PrepareLogFiles` 清空，读到的就是本次输出）。
- **回放行的时长是「现在」**：PM2 的日志文件不带时间戳，回灌进来只能按当前时间写盘。
  想让行里带上真实时间就得给 PM2 加 `--time`，那会把时间戳塞进正文、和我们的行格式打两遍架，
  所以宁可接受「同一批行时间戳相同」这个事实。

### 酒馆日志从 PM2 补全（`ImportPm2History`）

启动器没开时，酒馆的输出只写在 PM2 的 out / err 里。接管（`AdoptPm2`）时把这份文件的尾部
（`Pm2LogTail.AdoptReplayBytes` = 64 KB）一次性读出来补进**日志页**，否则「酒馆」页签只有启动器自己那几行。

- 补进来的行 `mirrorToConsole: false`：控制台由存档负责，再灌一遍重开就是成倍重复。
- **去重按次数扣减**（`RecentTavernTexts` 返回 `Dictionary<string,int>`）：分隔线、重复横幅这类
  同一句会出现多次，用 `HashSet` 会把第二次以后的新行也当成重复吞掉——实测每次启动都会多补一条分隔线。
- 补完打一行 `Run.Log.Pm2History`（补了几行）。**补 0 行不打**，否则每次开启动器都刷一条噪音。

### 操作记录（`Services/ActivityLog.cs` + `ActivityLabels.cs`）

「用户做了什么」与「程序说了什么」分开：运行日志记后者，操作记录记前者，两者用时间 + 日志文件关联。

- 存储 `logs\runtime\activity\activity-yyyyMMdd.jsonl`，一行一条 JSON（正文可能有换行/分隔符，
  拼字符串迟早解析错）。保留 90 天，由 `RuntimeLog.StartSession` 调 `Maintain` 清理。
- 记录点：`LauncherSettings.Set<T>`（`[CallerMemberName]` → `ActivityLabels` 映射到设置行标题）、
  `InstallLog.Create`（每次安装，`logFile` 指向那份安装日志）、酒馆启停 / 接管 / 关窗保活、
  实例扫描结束、恢复默认设置（**整条记一次**，别让 30 个字段各记一条）。
- `ActivityLog.Enabled` 在 `App.OnLaunched` 里打开：之前的写入都是「载入配置」，不是用户操作。
  `Reset()` 与 `LoadFromConfig` 期间用 `_suspendActivity` 屏蔽。
- 详情只写能说人话的：布尔「开 → 关」、数字直接写；枚举与字符串一律不写（`Npmmirror`、代理地址不适合进日志）。

### 日志页：左导航 + 右内容

「启动器日志」页签里有三类内容，用左侧竖排导航切换：运行日志 / 下载日志 / 操作记录。
酒馆与 PM2 各只有一类，左导航收起、列表占满整宽。

- **每种来源各自记住时间范围**（`RangeBySource`）：运行日志看今天，下载日志可能几个月才有一次，
  共用一个范围切过去十有八九是空白——这类「看起来坏了」比多写十行代码更贵。
- 点一条操作记录：有 `LogFile` 就直接只显示那份安装日志（`LogQuery.ExactFile`，并给出
  「只看 xxx.log · 点此取消」的胶囊）；否则切回运行日志并把列表滚到当时那一行。
- `ExactFile` **只在「启动器 + 下载日志」生效**（`BuildQuery` 里判）。少了这个判断会出现
  「酒馆日志页签里显示 caddy 安装日志」的串台，换页签时也要清掉。
- 操作记录没有级别，`LevelChipsRow` 整行收起；`ItemsSource` 已绑集合的控件不能再动 `Items`。

### 控制台存档（`Services/ConsoleArchive.cs`，控制台的历史来源）

- 文件：`logs\runtime\console.log`，**固定名字、不按天切**——`RuntimeLog.Maintain` 只清理
  「前缀-日期」形式的名字，取这个名字它就不会被当成运行日志删掉（也正是「跨天还能看到上次那屏」的前提）。
- 写入：`RuntimeLog` 的落盘线程里，`LogArea.Tavern` 的行写完全间日志后同时追加一份到存档，
  格式与运行日志一致（`yyyy-MM-dd HH:mm:ss.fff TAG  文字`）。读回来按 TAG 还原级别。
- 读取：`TavernRuntime.RestoreConsoleHistoryAsync()` 在 `App.OnLaunched` 里与窗口构造并行读取，**认领 PM2 之前**等待回填；清空或重启会使旧读取失效，
  把最近 2000 行填回 `_logs` 并触发 `Cleared`，控制台由此重画。
- 大小：超过 2 MB 时在会话开始裁到 1 MB（按行首对齐），自己管，不指望清理策略。
- 为什么不用 `tavern-*.log`：那份受「只保留当天 + 容量上限」约束，昨天下班前的内容今天就没了，
  而控制台要的是「上次那屏」。两份数据内容相同、生命周期不同，各存一份是刻意的。

### PM2 页签（`LogArea.Pm2`）

- `logs\runtime\pm2-*.log`，由 `RuntimeLog.Pm2(...)` 写入，只有 `Pm2Service` 会调。
- 内容：每条 pm2 命令 + 退出码 + 耗时，失败带原因。`jlist` **不记**——启动等待期间每 1.5 秒一次，
  记下来只会把真信息淹掉。
- 只进日志页的「PM2」页签，**不进控制台**：控制台是给用户看的操作记录，pm2 的调用细节属于后台排错。
- **`PrepareLogFiles` 要通配清空**：只清 `<app>-out.log` 的话，带实例后缀的旧文件
  会在下次启动被尾随器扫到并回放。
- **`_queue` 必须在 PM2 判定前就位**：`Post` 在 `_queue` 为 null 时直接同步执行，
  而尾随器的回灌来自计时器的线程池线程 → `Logged` 跨线程 → 控制台动视觉树抛异常
  → 被 `Pump` 吞掉 → 「处理过了但没显示」。
- **pid 要在就绪后回写**：`pm2 start` 返回时 app 常是 `launching`（pid=0，被归一成 null），
  只在那时取一次 pid 的话 `TavernProcessState.Pid` 会整个会话停在 null，
  仪表盘的内存 / CPU / PID 三处全是「—」。`WaitReadyPm2Async` 每轮 jlist 都要把 pid 补写回来
  （只在变化时 `Raise`）。
- **子进程隐藏窗口靠 NODE_OPTIONS 补丁**（`Services/NodeShim.cs`）：黑框来自酒馆自己的
  `command-exists` → `execSync('where git')`，它没设 `windowsHide`，而 PM2 拉起的父进程
  没有控制台，Windows 只能给这个 `cmd.exe` 新建一个。补丁 patch 了 `child_process` 的
  六个启动入口，**路径必须用正斜杠**（NODE_OPTIONS 由 node 再解析一遍，反斜杠会被吃掉，
  实测变成 `C:UsersY_ALA...` 直接 Cannot find module）。脚本整段 try/catch，
  写不出来就不注入——宁可闪一下，不能让酒馆起不来。
- **PM2 托管用独立胶囊标**（仪表盘状态行、控制台 meta 行各一颗），不要拼进状态文字：
  「运行中 · PM2」挤在状态后面等于没有标记。`FinishStopped` / `Fail` 必须清
  `ManagedByPm2`，否则停止后会残留「已停止 · PM2」这种假标记，还会让关窗误判成有保活。
- **关窗的单一真值**：`AllowBackground && State.ManagedByPm2`。
  · 关着 → 停（用户要求进程跟随启动器）；
  · 开着但本次回退成直连 → 也停：没有 PM2 保活，留下只可能是占端口的孤儿；
  · 开着且托管 → 只记一行日志，不动进程。
- **停进程后必须等端口真的放开**（`PortProbe.WaitFree`，预算 3 秒）：只杀进程不校验端口，
  下次启动会撞上 TIME_WAIT 或杀失败的残留。若等不到，`ReleaseOwn` 兜底强清一次占用者
  （只认启动器目录下的 node）——用户要求的是「关掉启动器就放开端口」。
- **`allow_background` 存的是「用户意图」**：界面显示 `意图 && Pm2Service.IsAvailable`，
  运行时生效 `意图 && IsAvailable`。禁用期间点按一律丢弃（`BackgroundSwitch_Toggled` 里的
  `!IsEnabled` 守卫），否则 PM2 一卸一装，用户的选择就被抹掉了。
- 这一行**常显在「基础」分组**，不跟着启动方式收起：关窗行为与启动方式无关，
  以前锁在「服务器模式」子行里，桌面模式用户根本看不到——那正是「开着继续运行却被杀掉」的来源。
- 旧版「关闭窗口时停止酒馆」已删除；`SettingsStore` 里有一条迁移：新键缺失且旧键为 false 时
  迁移成「要后台常驻」，别让老用户当年的选择白设。

## 日志（运行日志 / 安装日志）

两套日志职责不同，**不要合并**：

| | 安装日志 | 运行日志 |
|---|---|---|
| 实现 | `Services/InstallLog.cs` | `Services/RuntimeLog.cs` |
| 位置 | `%AppData%\AstraBrew Launcher\logs\<task>-<时间戳>.log` | `logs\runtime\launcher-YYYYMMDD.log` / `tavern-YYYYMMDD.log` |
| 粒度 | 一个安装任务一份，`FileMode.Create` | 按天滚动，单日超限分卷（`-2`、`-3`） |
| 行格式 | `[HH:mm:ss.fff] INFO/WARN/FAIL 消息` | `yyyy-MM-dd HH:mm:ss.fff SYS/INFO/OK/WARN/ERROR/OUT 消息` |
| 清理 | **永不清理** | 受「只保留最新日志」与容量上限约束 |

- **运行日志落 <c>logs\runtime</c> 子目录**，清理只扫这一层，从结构上保证永远碰不到安装记录。
- 写入走**有界队列（4096）+ 后台单线程泵**，UI 只入队；`FileShare.ReadWrite | Delete`
  让页面读取与清理删除都不被写句柄挡住；任何 IO 异常都会停掉该 Sink，不影响功能。
- **采集点刻意只有五处**：启动头部（版本/系统/设置快照）、退出、酒馆每一行输出、
  更新检查的失败与「有新版」、崩溃摘要。**不要**逐条记录设置变更——
  `Changed` 有 400ms 防抖，拖一下滑杆就能刷满一屏。
- 酒馆日志写的是 `TavernLogEntry.Display` 的**成品文字**（写盘瞬间的语言）。
  代价是历史行不随界面语言变化，换来的是「记事本打开就能读」；页面上的标签/页签仍跟着语言走。
- 清理时机：启动时、跨天/分卷轮转后、日志设置真的变化时、每 10 分钟兜底。
  规则：`KeepLatestLogsOnly` 为真时删掉早于今天的**全部**日期；再按容量从最旧删到不超上限。
  **跳过正在写的文件与 2 秒内写过的文件**，绝不截断活跃文件。
- 删除后不能再读 `FileInfo.Length`（属性是缓存的，会抛异常并被外层 catch 吞掉，
  表现就是「只删一个就停手」）——**先取大小再删**。
- 日志页 `Views/LogsPage.xaml(.cs)`：两个页签（启动器 / 酒馆）、时间预设 + 自定义日期、
  级别与来源筛选、`ListView` 虚拟化 + 5000 行上限（脚注提示截断）。
  实时追加靠 `RuntimeLog.Written`（已在 UI 线程）+ 120ms 合并刷新；
  **不要**接 `TavernRuntime.Cleared`——那是内存缓冲清空，磁盘历史不该跟着消失。
- 日志页**不设实例就绪闸门**：没有可用实例时，恰恰最需要翻日志找原因。
- **设置页只放策略，不放路径**：日志目录的展示与「打开」入口在「关于」页已经有了，
  设置里再放一遍是重复——两处都写，改一个忘一个就成了不一致。
- **日志分组只在高手版出现**（与「控制台」同处理）：日志策略是排错用的调参项，
  小白版不给。改动等级时记得同步 `LevelCount`（小白版 5 组 / 高手版 6 组）。

## 全局消息提示

**所有「说一声」的提示都走全局消息**（装好了、复制了、删掉了、失败了、刷新完了……），
页面里**不再挂 `InfoBar`**，也不再弹 ContentDialog 播报结果：装一次内置实例要一两分钟，
这期间用户很可能已经翻到别的页面，写在页面里的提示会跟着页面一起消失。

- 唯一出口 `Services/AppNotify.cs`：`AppNotify.Success / Info / Warning / Error(title, body,
  actionText?, action?)`。页面侧每个页面留一个 `private static void Notify(title, message,
  severity)` 转发到 `AppNotify.Post`，**不要**自己弹 ContentDialog 播报，也不要直接引用消息控件。
- 展示在 `Views/Controls/NotifyHost`，由 `MainWindow` 挂在内容区右下角、`ContentRoot` 之外
  —— 那层带界面缩放，消息卡跟着缩放会和窗口边缘错开（同弹窗，按 100% 呈现）。
  同屏最多三条，超出时先撤掉最早的一条，保证新消息立刻可见。
- **页面里的切换进度面板要自己收**：`FinishInstall` 成功后立刻收起日志 `SwitchLogExpander`，
  2.5 秒后由 `DismissSwitchPanelAsync` 把整块 `SwitchProgressPanel` 撤掉（延时是为了让人看见 100%）。
  以前这里什么都不做，面板会一直挂在版本卡下面，必须切页重建才消失——用户报的就是这个。
  失败路径**不撤**：面板与日志是查看失败原因的地方，留着；新安装开始时会重新撑开。
  收起走 `DispatcherQueue.TryEnqueue`，并用 `_switching` 挡住「上一轮刚结束、下一轮已经开了」的竞态。
- 文案按「一眼读完」写：标题是结论（「内置实例已安装」），正文一句细节 + 下一步点哪儿。
  耗时、路径、退出码留在页面日志里；消息卡正文最多 4 行，超了省略。
- 停留时长按严重程度分：成功 / 提示 5 秒、警告 8 秒、**失败常驻**（必须点关闭）——
  安装失败来不及读就滑走等于没播报。卡片底部那条细线是倒计时，没有线的就是常驻消息。
- 需要用户落地的动作放进消息卡的操作按钮（如失败时的「查看日志」），点按钮先收卡片再执行动作。
- **后台任务的进行中状态用常驻消息**（`AppNotify.Live(key, title, body, actionText?, action?)`）：
  传一把 key，后续同 key 的投递会**原地更新**同一张卡（不重播动画、不叠卡），
  任务结束由发起方 `AppNotify.Close(key)` 收走。
  - 为什么不是弹窗：扫描、安装这类长任务要跑几十秒到十几分钟，弹窗会挡住整个界面逼用户先处理它；
    而页面内的小字一卸载就没了。常驻消息挂在窗口上，翻到任何页面都看得见。
  - 为什么不可关闭：它代表「有任务正在跑」，允许关掉就会出现「关了提示以为任务停了」。
    要停只能走任务自己的「取消」，停完由任务自己撤卡。常驻卡也不会被新消息挤掉。
  - 正文控制在两行以内（一条路径范围 + 一行计数），数字每 250ms 级更新一次即可，
    别把每秒十几万条目录计数直接怼给 UI 线程。

### 什么才配用 Alert（ContentDialog）

只有「不打断就会做错事」的才弹窗，其余一律全局消息：

| 用途 | 例子 | 位置 |
|---|---|---|
| 确认不可逆操作 | 停止服务、删除扩展 / 资源、移除实例、恢复默认设置 | 各页面 `ContentDialog` |
| 让用户做选择 | 缺 Git / Node.js → 「前往设置」；安装依赖前的长任务确认 | `VersionPage` |
| 长任务进度面板 | Git / Node.js 安装、GitHub 连通性测试 | `SettingsPage` 的 `CreateShell` |
| 表单 / 长文阅读 | 扩展安装（输入 Git 地址）、版本更新日志、访问地址详情 | 各页面弹窗 |

> 「进度面板」是**按需**打开的观察窗口，不是任务状态的唯一出口：任务照旧要挂一张常驻消息卡，
> 用户点进弹窗只为了看细账。扫描是例外——用户点了「扫描」就当场把详情弹窗打开（至少让他看到
> 环开始转），但关掉它扫描照跑，消息卡一直在。

- 页面里只留两种 **内联** `InfoBar`，它们是「状态说明」而不是播报：版本页的开发版风险提示
  （`StagingNote`）、酒馆配置页的非普通模式提示（`BrowserModeHint`）——跟着选项常驻，
  用消息卡播报会把「一直成立」说成「刚刚发生」。
- 按钮圆角、主题色等细节见「按钮圆角」一节；弹窗里由 `DefaultButton` 自动套的强调按钮
  仍需在 dialog 上覆写 `ControlCornerRadius`。

## 实例状态

酒馆实例清单与「当前使用哪一份」只有一份数据：`Services/TavernInstances.cs`。
仪表盘的版本下拉、版本管理页的两个页签、标题栏实例徽章、关于页的版本信息全部读写它；
任何页面切换实例都只调 `TavernInstances.Use(...)`，界面刷新统一由 `Changed` 事件驱动。

> 不要在页面里另存一份实例列表或当前选择——历史实现中版本管理页与仪表盘各存一份，
> 结果一边切换另一边毫无反应。新增涉及实例的界面请直接读 `TavernInstances`。
> 本地实例是真实目录，清单落盘在 `data/local_instances.json`（只存路径），
> 版本与依赖状态每次现读磁盘，见下方「本地实例（扫描 / 导入）」。

## 启动时序、加载遮罩与前置条件

低配机器上「窗口出来了但点什么都没反应」比慢本身更难受。启动被拆成两段：

1. **先出窗口**：`MainWindow` 构造只建外壳，第一页由 `App.OnLaunched` 在 `Activate()` 之后
   调 `StartShell()` 才创建——仪表盘是全应用最重的一页，把它放到窗口显示之后，
   用户先看到窗口 + 遮罩，而不是干等一秒。
2. **遮罩盖住直到首屏就绪**：`BootOverlay`（XAML 里最后一个子元素，背景不透明）
   覆盖导航与内容，挡住这期间所有点击。收起时机是「第一页 `Loaded` + 至少 420ms」，
   `Loaded` 最多等 6 秒；超时也放行——宁可露出空页面，也不能把界面永久锁死。
3. **按需创建引导**：已完成引导时不创建引导控件；首次引导结束才创建默认仪表盘。侧栏高亮用 `SyncSelection`，直接赋 `SelectedItem` 会提前导航。`StartupCoordinator` 同时等待遮罩解除后 350ms 和引导结束，完成运行环境检查后释放仪表盘采集，之后错开 650ms 预热资源。不要在页面另设启动延迟。
4. **测量**：`boot.log` 只覆盖导航后的遮罩阶段；完整进程耗时看运行日志 `perf boot.interactive processMs`，另有 `nav.*`、`probe.*`、`metrics.*`、`library.*`、`console.*`、`start.*`。性能日志不得带用户内容或密钥。冷、热启动需分别采集，不可用遮罩时间代替进程耗时。
5. **自动回归**：`dotnet run --project tests/Launcher.Tests.csproj` 运行独立 .NET 8 检查，使用临时目录与模拟资源解析器，不读取实际酒馆。`tools/measure-performance.ps1` 离线汇总指定日志；取样方法和已知局限见 `tests/Performance.md`。

### 前置条件：`Services/AppReadiness.cs`

三个布尔值回答「这个功能现在能不能用」：`InstanceReady`（实例已装且依赖齐）、
`RuntimeReady`（Node + npm）、`ConfigReady`（有 config.yaml）。变化时发 `Changed`。

- **控制台**与**扩展管理**要求 `InstanceReady`：没有实例时点进去只有一堆点了报错的按钮。
  禁用靠 `MainWindow.UpdatePrerequisites()`，ToolTip 说明原因。
- `NavigateTo()` 里还有一道闸：`console` / `extensions` 在前置不满足时改跳仪表盘，
  深链、页面内跳转、换语言重建都走这一层，不会绕过。
- 判定初值一律为 `true`：首帧还没探测完就画成灰的，会让人以为坏了。

### 内存

- 启动收尾做一次 `GC.Collect`（不阻塞）+ `EmptyWorkingSet`：
  实测工作集从 **233 MB → 70 MB**（Release 包，启动 3 秒后）。
  这是「还工作集」不是「还提交内存」，首次交互时少量页会重新映射（毫秒级）。
- 不要为了压内存把 GC 模式改成 Server；桌面端那样只会更占内存。

## 设置持久化

偏好只有一份状态：`Services/LauncherSettings.cs`（内存），落盘只有一个出口：
`Services/SettingsStore.cs` → `%AppData%\AstraBrew Launcher\settings.toml`。

- 页面改设置只调 `LauncherSettings.SetXxx(...)`，**不要自己读写文件**；
  写盘由 `SettingsStore` 监听 `Changed` 完成（400ms 防抖，先写 `.tmp` 再改名，掉电不留半截文件）。
- TOML 由 `Services/Toml.cs` 自己读写，不引入第三方库：Release 开了 `PublishTrimmed`，
  反射式反序列化会被裁掉；而且自己写才能保留分组注释。读写只覆盖「`[section]` + `key = value`」
  这一层，够用就好，加复杂结构前先想清楚是否值得。
- 值一律存人能读懂的字符串（`theme = "dark"`、`font = "Microsoft YaHei UI"`），**不要存枚举数字或下标**——
  枚举顺序一变、候选表一变，老配置就全错位。枚举 ↔ 文本的映射表在 `SettingsStore` 顶部。
  字体是唯一例外：它存的是字体族名本身（`"system"` 表示跟随系统，`"embedded"` 表示随包内置字体），
  本机没装的字体会在设置页标成「（未安装）」并回退，见 `FontCatalog`。
- 退出前 `MainWindow.OnClosed` 必须先 `_placement.PersistBounds()` 再 `SettingsStore.SaveNow()`：
  窗口几何是静默写入的（不发 `Changed`），漏了这一步「记住窗口位置」永远存不下来。
- 设置页右上角的「已保存」徽章读 `SettingsStore.Saved` 事件，不要再用定时器假装保存成功。

### 开机自启动：必须写系统启动项

`auto_launch` 这个布尔值只是**记录用户的意图**，真正让程序开机跑起来的是
`HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 下的 `AstraBrew Launcher` 值
（`Services/StartupRegistration.cs`）。Windows 的「设置 → 应用 → 启动」和任务管理器读的就是它——
只存配置的话，用户在系统里永远看不到这一条，会认为开关没生效（也确实没生效）。

- 开关一拨就 `Apply(bool)`：开则写 `"<exe>"`（带引号，路径空格才不会被切），关则删值。
  写失败不抛异常，改发一条警告提示可能被安全软件 / 组策略拦住。
- `App.OnLaunched` 里 `EnsureMatchesSetting()` 校准一次：便携版换了目录，旧路径会失效，
  这里按当前 exe 重写；设置关着却残留一条**指向本 exe** 的，顺手删掉（别人的同名值不碰）。
- 这个键**不进 MSI 组件表**：它是用户偏好，不该由安装包管；exe 不在了系统会自动跳过。

## 仪表盘「启动」按钮的前置条件

实例没装（`TavernInstance.IsInstalled == false`）或依赖没装齐（`DepsReady == false`）、
或运行环境缺 Node / npm 时，「启动」点了必然失败。这时：
`PrimaryActionButton.IsEnabled = false`，文案换成「需先装酒馆实例」/「需先装运行环境」，
ToolTip 里写清楚去哪装。`PrimaryAction_Click` 里再兜一层同样的判断（键盘回车也能触发）。

- 仪表盘、控制台都使用 `AppReadiness.Actions` 和 `RunAsync()`，启动前复核当前实例、环境和操作状态；实例或环境缺失也不得阻止停止现有酒馆。
- `TavernActionState` 根据安装、依赖、运行环境与进程状态计算操作文案。`LaunchHelp` 负责定位版本管理或设置的运行环境分组。
- `RuntimeProbe` 依环境来源、数据根复用进行中的任务，完成结果保留 30 秒；安装或迁移环境后显式失效。`TavernMetricsService` 按安装和数据目录隔离，保留 20 秒缓存，强制刷新不重复启动同一正在执行的任务。

## 端口占用：先检测、再尝试解除、最后才引导

端口冲突有两个入口，共用 `Services/PortProbe.cs`：

### 配置页：输入时就告诉你

改端口后 320 ms 防抖，再**真的绑一次**（`PortProbe.IsFree`）——查 netstat 会漏掉
「已经绑上、还没 LISTEN」的窗口期，绑定测试是唯一可靠的判据。

- **防抖期间不禁用输入框，真正开始测才禁用**（`SetPortEditing(false)`）。
  把 320 ms 也算进禁用窗口的话，用户每敲一次数字手都会被锁住；反过来完全不禁用又会出现
  「提示是旧端口的结论、用户以为在说新端口」。
- 配置页以 `TavernRuntime.State.PortState` 为准：启动和停止期间不绑端口，运行时只豁免实际监听的端口，
  两版输入框全程锁定；停止或启动失败后马上重新检测。不要改动启动前的端口冲突保护。
  保存其他字段不回写锁定的端口；导入或恢复配置会改变顶层 `port` 时提示先停服，不拦截其他字段的修改。
- `Loaded` / `Unloaded` 对称订阅、退订 `TavernRuntime.Changed`；状态变化或离页取消旧检测，
  只有当前检测可在 `finally` 按运行状态恢复编辑，避免迟到的结果解除运行锁。
- 空闲 → 「端口 11451 可用」；被占用 → 「端口 11451 已被 python.exe 占用，请换一个」
  （占用时才查 netstat 拿进程名，空闲路径不付这个代价）。
- 范围错误（< 1024 / > 65535）另有「范围错误」一行，两个提示不要合成一行互相盖掉。

### 启动前：先自己解决，再让人改

`TavernRuntime.StartCoreAsync` 第 5 段：端口不可绑时先 `PortProbe.ReleaseOwnAsync`。

- **只结束「可执行文件在启动器数据目录里的 node 进程」**（`AppPaths.RoamingRoot` /
  `LocalRoot`）。判据刻意不看当前选的是内置还是系统环境——用户切到系统环境后，
  上次用内置 node 起的酒馆可能还挂在端口上，那种残留同样得能清掉。
- 外部程序（数据库、别的 Node 项目）**一律不杀**：端口冲突不该以「帮你关掉别人的程序」收场。
- 解除成功：日志记一条，继续启动，不打扰用户。
- 解除失败：`PortAttention.Request(port)` 登记 + `NavigateTo("tavern", force: true)` +
  `AppNotify.Error`。配置页 `Loaded` 里 `TryConsume` 拿到端口号，做三件事：
  红框（`BorderThickness=2` + 危险色）、提示「已被占用，请换一个」、`StartBringIntoView` 滚到可见。
- **必须走 force 导航**：页面可能正开着（用户刚改完端口就点启动），不重建就不会重新读配置，
  高亮也没有地方挂。用户开始改端口时 `ClearPortHighlight()` 把边框还给主题默认值
  （`ClearValue`，不是写死一个颜色）。

### 启动模式只有一个真值

- `LauncherSettings.StartMode`（普通 / 桌面 / 服务器）是**唯一**的模式来源。
  曾经还有一个独立的 `server_mode` 开关，于是出现「启动方式选了服务器模式、服务器选项却没展开」这种
  自相矛盾的状态；现在 `ServerMode` 是 `StartMode == Server` 的推导属性，设置页那个开关已删除，
  服务器子行（服务范围、后台常驻、互联网下的反向代理）跟着启动方式展开，
  **小白版也给**：选了服务器模式却拿不到「服务范围」，等于把人锁在局域网里没法改；
  判定里不要写 `!simple`（`.cs` 里 `ApplyConditions` 的 `ServerRows` / `InternetRows`）。
- 旧配置里 `mode = browser` + `server_mode = true` 的，读取时升到服务器模式（只升不降：
  桌面模式有自己的含义）。写回时 `server_mode` 仍写一份，但只是「给人看的推导值」。
- **服务范围（局域网 / 互联网）写入 `config.yaml` 的 `listen` / `listenAddress.ipv4`**，
  统一走 `TavernSettings.SetScope(...)`：仪表盘的 chip 与设置里的「服务范围」以前各写各的
  （设置页只写 settings.toml，对酒馆毫无影响），现在两边同一入口、读的也是同一份
  （`TavernSettings.Scope`，启动时从 config.yaml 读）。
- **写状态要在写文件之前**：`TavernSettings.SetScope` 先更新 `_scope`，再 `PatchScalar`。
  反过来（先写文件）时，`PatchScalar` 触发的 `LauncherSettings.Changed` 会让设置页按**旧的**
  `TavernSettings.Scope` 回填分段选择器，把用户刚点的选项改回去；RadioButton 的 `Checked`
  还可能晚一拍派发，于是又被当成一次用户点击——表现就是「服务范围来回点，偶尔才能切换成功」。
- **`SegmentedPicker` 先点亮目标、再关掉其余**：反过来会先让另一个分段短暂进入选中态。
  每个分段都写了 `AutomationProperties.Name`（Content 是面板时 RadioButton 自己算不出名字）。
  自动化测试按名字点分段，别按坐标点空白处。
- **网卡地址带缓存**（`NetworkInfo.LocalAddresses`）：`NetworkInterface` 枚举在 Windows 上
  一次 100 ms 出头。仪表盘切换服务范围时原来一次点击要枚举 **4 次**（`LocalAddresses` 一次、
  `HttpUrl(port)` 内部再一次，而 `SyncServiceScope` 被 handler 与 `Changed` 各调一次），
  于是点击后要卡半秒才切过去；设置页不查网卡，所以那边一直是顺的。
  现在结果缓存 30 s、过期先返回旧值再后台重新枚举，`HttpUrl(port, v4)` 复用已有的 v4。
  任何「每次刷新都要查硬件/网络」的信息都按这个模式做，别在 UI 线程上直接枚举。
- 「反向代理」行属于 `InternetRows`：**只有服务器模式 + 互联网**才显示，
  判断读 `TavernSettings.Scope`（唯一状态），别再读 settings.toml 里的镜像值。
- **两个页面要双向同步**：仪表盘改模式/范围 → `TavernSettings.Changed` → 设置页
  `RefreshDerived` → `SyncExternalChoices()` 把分段选择器与开关拉回当前值（滑杆/输入框不碰，
  免得打断正在拖动或输入的操作）；反向由仪表盘的 `SyncFromShared` 负责。

## 设置版本（小白版 / 高手版）

- `SettingsPage` 仅短时复用控件树：离开一分钟后释放 Frame 缓存，离页立即清掉展开过的字体候选。重入在 `OnNavigatedTo` 里按当前配置回填，不依赖构造函数。静态事件在 `Loaded` / `Unloaded` 成对订退，异步回填需校验访问代次。
- 单项设置变更可通过 `LauncherSettings.Change.Setter` 与 `nameof` 识别，只通知相关 UI；批量回填或未知通知保留完整刷新。不要跳过 `SettingsStore` 的落盘通知。

设置页有两种呈现，和酒馆配置页同一套交互：`Services/LauncherSettings.cs` 的 `Level`
（落盘 `[ui] level = "simple" | "advanced"`，默认 `simple`）。

- 两版共用同一份状态，**切换只改可见性，不改任何值**：小白版里藏起来的项仍按原设定生效。
  页面侧逻辑集中在 `Views/SettingsPage.xaml.cs` 的 `ApplyLevel()`，新增可隐藏的行/组时
  给元素起个名字并在这里登记，不要另写一份「小白版页面」。
- 小白版去掉：界面里的缩放与字体、基础里的 CPU 核心/服务器模式/数据存放/默认数据存放目录、
  整个控制台、网络里的代理；运行环境收成一行结论（Git / Node.js / WebView2
  齐全 = 正常，缺任意一项 = 环境缺失 + 「一键补全」按钮，内置侧一次装齐整套环境）。
  那颗按钮**不是逐个弹窗**：走 `RuntimeSetup.Plan(Builtin, Full, profile)` + `InstallTaskDialog`，
  缺几样就在一个窗里排几行。系统侧仍然只给逐个安装引导（不代装）。
- 条件行（服务器模式的子行、自定义代理）由 `ApplyConditions()` 再夹一层 `!simple`：
  旧配置里开着它们，也不能在小白版下把子行顶出来。分隔线跟着所属行一起收起，
  否则卡片里会留下孤立的一条线。
- 依赖行跟着前置条件收放（`ApplyEnvironment()`）：npm 包源只在 Node.js 已就位时出现，
  Node 未装或还在探测时连同分隔线一起收起，别让人给不存在的运行时挑包源。

## 外观三项（主题 / 字体 / 缩放）

统一由 `Services/AppearanceController.cs` 在窗口就位后应用，任何页面都不要自己改。

- **主题**：设内容根的 `RequestedTheme`（`Application.RequestedTheme` 只能启动前设一次）。
  改完要回调 `MainWindow.ApplyTitleBarColors()`，否则系统绘制的窗口按钮停留在旧主题的悬停色。
- **字体**：改 `ThemeDictionaries` 里的 `ContentControlThemeFontFamily` 只管「之后新建」的元素；
  已建好的元素必须遍历可视化树补一遍，两者缺一个就有一半界面不跟着变。
  写 `Application.Resources` 顶层无效（主题字典优先级更高），字体也**不能**在 `App` 构造函数里改
  ——那会让启动直接 fail-fast（无托管异常、无日志）。图标字体与 `Consolas` 保持不动。
  下拉项（`ComboBoxItem`）跳过不刷：字体选择器用每项自己的字做预览，覆盖了就看不出观感。
  `SettingsPage.Fonts.cs` 只在首次展开时追加候选，切换语言原位更新标签；切勿在下拉弹层关闭动画中清空 Items 再重选（实测跟随系统时触发 0xC000027B）。
  候选表由 `Services/FontCatalog.cs` 用 GDI `EnumFontFamiliesEx` 枚举——**不要**改成翻字体目录猜文件名，
  文件名（msyh.ttc）和 XAML 要的族名（Microsoft YaHei UI）不是一回事；也**不要**写死几个方案。
- **内置字体**：`Assets/Fonts/` 里的 4 个 ttf 随包分发，是出厂默认（配置值 `embedded`），
  用 `new FontFamily("ms-appx:///Assets/Fonts/<file>.ttf#<族名>")` 引用，
  **不要求本机安装**（实测 Debug 非打包构建也能加载，靠的是 csproj 里 `Content` 复制到输出目录）。
  三个坑：
  1. URI 里 `#` 后面必须是 ttf **name 表里的族名**，不是文件名。这款字体登记了两个名字，
     zh-CN 是「有爱魔兽圆体 CN」、zh-TW/HK 是「有愛魔獸圓體 CN」，两个都要认。
  2. 文件名保持 ASCII（用 PostScript 名）。中文文件名要 URI 转义，出错时没有任何报错信息。
  3. 族名对不上时 XAML **静默回退**到系统字体，不抛异常、不留日志。判断有没有生效：
     看 `FontFamily.Source` 是保留了 URI 原串（没解析）还是变成了族名，或者直接和
     `font = "system"` 的截图对比字形。
  多字重：XAML 一个 URI 只认一个文件，SemiBold/Bold 由框架合成。打包 Light/Medium/Bold
  是为将来加字重控制留的，当前不参与渲染。
- **缩放**：内容层 `ScaleTransform` + 宽高按 `1/scale` 反向补偿；标题栏不参与缩放，
  否则会和系统窗口按钮错位。弹窗挂在 XamlRoot 上，不随缩放变化（按 100% 呈现）。

## 内置环境安装

第三方组件的下载、解压、落位统一走 `Services/ComponentInstaller.cs`，
每个组件在 `Services/*Installer.cs` 里只声明差异项（`InstallSpec`：版本、源、安装目录、
校验函数、被占用时的说辞），**不要**再复制一份安装流程。
当前已接入 `MingitInstaller`（`bin\mingit`）与 `NodejsInstaller`（`bin\nodejs`）。
界面只做两件事：把进度画出来、把结果翻成一句话。

- **镜像优先、直连兜底**：Git 走 华为云 → npmmirror → GitHub 直连；
  Node.js 走 华为云 → npmmirror → 阿里云 → 官方直连。单个源失败静默换下一个，
  只有全部失败才对用户说话——国内直连 GitHub / nodejs.org 十次有八次超时，别让它排第一。
- **官方 Node.js 包多一层顶层目录**（`node-v22.20.0-win-x64\`），解压时按
  `ComponentInstaller.DetectRootPrefix` 剥掉；MinGit 是平铺的，前缀为空走同一条路。
  剥完 `node.exe` 必须落在 `bin\nodejs\node.exe`，`RuntimeProbe` 就查这个位置。
- **日志统一走** `Services/InstallLog.cs` → `%AppData%\AstraBrew Launcher\logs\<task>-<时间戳>.log`。
  换源细节、HTTP 状态、异常堆栈全进文件；界面只留一句能操作的话
  （「连不上下载源，请检查网络后重试。」），**不要**把日志正文糊进弹窗或 InfoBar。
- **解压先落暂存目录** `bin\.<name>-staging`，校验关键文件（如 `cmd\git.exe`）存在后再
  `Directory.Move` 到正式目录。**落位 `Commit` 必须容错**：已有正式目录时先改名到
  `<name>.old-<时间戳>` 备份（不直接删），暂存目录移动遇占用/杀软扫描按 200ms 递增退避重试 5 次；
  仍失败则把旧目录换回去，并抛 `ExtractException(Cmp.SwapFail.Title / Hint)` 告知原因与占用可能，
  不要让它掉进外层泛捕获只显示「安装没能完成」。中途失败只清暂存目录，绝不在正式目录留下半个环境——
  半成品比没装更糟：探测能过，一跑就报错。
- **超时分两段**：不用 `HttpClient.Timeout`（大包会把正常慢速判死），用「连接 20s + 连续 25s
  无数据」；每次读到数据就重置。进度回调必须限流（约 120ms / 每 1%），
  81920 字节一个 chunk 不节流会压满 UI 线程。
- **代理跟随设置页**（`LauncherSettings.Proxy`：无 / 系统 / 自定义），统一由
  `Services/ProxyHttpClient.cs` 创建 `HttpClient`；自定义地址解析失败时退回系统代理。
- 失败原因用 `InstallError` 枚举表达，界面按枚举挑文案，**不要**去解析异常字符串。
- **npm 版本读 `package.json`**，不跑 `npm --version`：内置环境读
  `bin\nodejs\node_modules\npm\package.json`，系统环境读 `<node 目录>\node_modules\npm\package.json`
  与 `%ProgramFiles%\nodejs\node_modules\npm\package.json`。`.cmd` 得起 `cmd.exe`，
  为一个版本号拉子进程不值。设置页里「npm」行显示版本，「npm 包源」是另一行（选源），
  两行都跟着 Node.js 是否存在一起收放。

## 源码下载通道

酒馆源码只能有一个来源入口：`Services/TavernSource.cs`。仓库地址、加速前缀、
回退顺序都在这里拼，设置页显示、后续的拉取与更新一律从它取，**不要**在别处再写一遍 URL。

- 三个通道按固定顺序出现在分段切换器里（枚举顺序＝界面顺序，别乱调）：
  `Gitee`（`AstraBrew-Labs/SillyTavern`）、`GitCode`（`GitHub_Trending/si/SillyTavern`）、
  `Github`（`SillyTavern/SillyTavern`）。默认 `GitCode`。
- **加速开关是全局能力，不是某条通道的附属品**：判断与拼地址只在 `Services/GithubAccel.cs`
  一处（`Apply` / `Targets` / `ExpandSources`）。凡是 GitHub 链接——版本列表接口、Git 安装包、
  扩展克隆、将来的 Raw 资源——都先过它，**只看开关，不看下载源选了什么**。
  因此加速行**常显**，选镜像时也不收起。
- **一个开关管两条路，别拆成两个开关**：
  - 应用内 HTTP / 下载 —— `GithubAccel` 在地址前拼 `gh-proxy.org`；
  - 命令行 git —— `Services/TavernGitConfig.cs` 把 `insteadOf` 写进**酒馆专属**的 gitconfig，
    再通过 `GIT_CONFIG_GLOBAL` 让相关进程读它。命令行拿到的是干净的 `https://github.com/…`，
    拼不了前缀，只能让 git 自己改写；酒馆自动更新、酒馆里装扩展都靠这条。
    两者**必须同开同关**，否则会出现「界面显示已加速、酒馆更新却还是直连」的错位。
    **不要再给 git 规则单独做一个开关。**
- **用法照官方文档**（gh-proxy.com/docs/github-accelerator）：把完整 GitHub 资源 URL
  **原样**拼在中转域名后面，路径与查询串都不改，例如
  `https://gh-proxy.org/https://github.com/o/r/releases/download/v1/x.zip`。
- **只加速 GitHub 自己的域名，别的站拼前缀必报错**：`AccelerableHosts` 是一张**白名单**，
  按文档「支持的资源格式」逐条对应，**不要**改回后缀匹配——后缀匹配早晚把长得像 GitHub 的
  域名放进来，而这个错误的表现是「用户装不上」。名单分四组：
  - 主站与接口：`github.com`（仓库页、Releases、archive、raw 路径、blob、Actions 产物、
    clone、patch/diff、atom）、`api.github.com`、`codeload.github.com`；
  - 文本资源：`raw.githubusercontent.com`、`raw.github.com`（历史域名）、
    `gist.githubusercontent.com`、`gist.github.com`；
  - 短链：`gh.io`（http / https 都算）；
  - 静态资产：`avatars.githubusercontent.com`、`opengraph.githubassets.com`、
    `github.githubassets.com`、`desktop.githubusercontent.com`，以及下载 302 的落点
    `objects.githubusercontent.com`、`release-assets.githubusercontent.com`。
  不在名单里的地址一律原样返回、零改动——Gitee / GitCode 镜像、npmmirror、华为云、
  nodejs.org、npm 源、本地地址都是这一类。
- **两个中转域名分工不同，别混**：`gh-proxy.org` 是资源代理（文件、API、git 协议），
  `gh-proxy.com` 是主站 Web 转换器，只在「用浏览器打开仓库主页 / Releases 页面、由它列出
  资产」时才用。本项目只做程序化下载与克隆，统一走 `GithubAccel.Prefix`；
  `WebPrefix` 只用于识别「这条链接已经加速过」，不要拿它拼下载地址。
- **不自己重写路径**：`/blob/` 转 raw、`raw.github.com` 与 `gist.github.com` 的规范化、
  下载 302 的跟随都由中转端做（文档第 3、7 节）。我们只拼前缀，改路径会和它打架。
- **唯一例外是内置实例克隆仓库**：`TavernSource.InstallTargets()` 里只有下载源选
  `Github` 才给「加速 → 直连」两个候选；选镜像且镜像里有该版本就只走镜像，镜像里没有则退回
  GitHub **直连、不加速**（用户没选过直连，不替他决定要不要中转）。想用加速就把下载源切过去。
  注意：加速开关打开时全局 `insteadOf` 已经生效，**即使这里给的是直连地址，git 也会把它改写成
  加速地址**——这是开关打开后的预期行为，不要当成 bug 去「修」。
- 一律「加速在前、直连在后」：中转挂了静默退直连，不能因为开了开关反而装不上。镜像失败不自动
  跳别的仓库，否则用户会拿到一个不是自己选的版本。
- 别在别处再写一次 `gh-proxy.org`：前缀是 `GithubAccel.Prefix`，已带前缀的地址不会再套一层；
  任何「自己拼前缀」的写法都绕过白名单，等于把报错机会留给用户。
- 配置文件里的 `download_channel` 只有 `gitee / gitcode / github` 三个合法值，
  **不留旧值兼容**：读不到就按默认 `GitCode` 处理，不写迁移分支。

### 酒馆专属 git 配置（insteadOf）

加速开关打开时，除了应用内拼前缀，还要让**命令行里的 git** 也走加速，否则酒馆自动更新、
酒馆里装扩展这类「不在我们手里发请求」的场景会漏掉。

**规则写进启动器自己管的一份 gitconfig，不碰用户的 `~/.gitconfig`**：

```
文件：%AppData%\AstraBrew Launcher\data\git\gitconfig

[url "https://gh-proxy.org/https://github.com/"]
	insteadOf = https://github.com/
```

为什么不用全局：`~/.gitconfig` 是用户的东西。写进去之后，用户在终端 clone **任何**仓库
都会被改写成中转地址，而且关掉应用也还在——加速服务没有资格改别人电脑上的全局行为。
代价是这份配置里没有用户的用户名 / 凭据；拉公共仓库不需要，确实需要时就往这个文件里
写一份 `include`（它就是个普通 gitconfig）。

生效靠三个注入点，都在 `TavernGitConfig.Apply(ProcessStartInfo)` 这一处调用：

| 注入点 | 覆盖的场景 |
|---|---|
| `GitCommand.CreateBase` | 测速、连通性探测（`isolateGlobalConfig` 会在之后覆盖成空配置） |
| `TavernExtensions.BuildStartInfo` | 扩展克隆 / `ls-remote` 查更新 |
| `TavernInstaller.CloneAsync` | 内置实例安装与换版 |
| `TavernRuntime` 启动 node | 酒馆内部 spawn 的 git（继承环境变量） |

- 全部逻辑在 `Services/TavernGitConfig.cs`：`Apply` / `ApplyAsync` / `RevertAsync` /
  `IsAppliedAsync` / `SyncAsync(enabled)`。**不要直接读改 gitconfig 文本**，让 git 自己写
  （`--file <path>`，不是 `--global`）。
- 文件不存在时 `Apply` **什么都不设**：没有专属配置就按 git 默认走用户全局，
  不会因为「指了一个空文件」把用户名 / 凭据一起弄丢。
- 键名里带完整 URL（`url.<前缀>https://github.com/.insteadOf`），所以它天然只命中 github.com，
  相当于一张白名单；Gitee / GitCode / 自建服务、`git@github.com:` 这类 scp 写法都不会被改写。
- 写入用 `--replace-all`：反复开关不会攒出一串重复项。移除用 `--unset-all`——
  用 `--unset` 在存在多值时会失败并**把规则留在配置里**。
- `git config --unset` 在键不存在时返回 5，等价于「已经是目标状态」，按成功处理；其余非 0 才算失败。
- **升级迁移**：旧版本写的是 `~/.gitconfig`（`--global`）。`App.OnLaunched` 会跑一次
  `CleanLegacyGlobalAsync` 把那条规则撤掉，成功后在 `data/git/.global-cleaned` 留标记，只做一次。
  没装 Git 时不写标记，下次启动再试——**这条迁移不能省**，否则升级后用户的终端仍被改写。
- 失败不回滚开关：加速服务对应用内请求仍然有效，只是 git 那条路没铺好，用 Warning 说明；
  关闭时删不掉规则更严重——git 会继续走加速，用 Error。
- 没有 Git 时不报错也不阻断：规则写不上，说明里写清「实例与扩展的拉取仍是直连」。

## 内置实例安装

`Services/TavernInstaller.cs` 是唯一的安装入口：`git clone --depth 1 --single-branch
--branch <tag|staging>` 到暂存目录 → 校验 `package.json` → 改名落位到
`%AppData%\AstraBrew Launcher\sillytavern` → `npm install`。**依赖装完才算安装成功**：
代码在、依赖缺时 `TavernInstances.BuiltinDepsReady == false`，按钮变成「安装依赖」。

一颗按钮三种身份，由 `Views/VersionPage.xaml.cs` 的 `UpdateSwitchButton()` 决定：
`安装 vX`（没代码）/ `切换到 vX`（有代码但不是这个版本）/ `安装依赖`（代码就是这个版本、
只缺 `node_modules`）。「安装依赖」只跑 npm，不重下源码。

- **先查环境再动手**：Git（拉源码）与 Node.js（跑酒馆 + 提供 npm）任一缺失就弹窗，
  主按钮落到「设置 → 运行环境」（`SettingsPage.OpenRuntimeSection()` + `StartBringIntoView`）。
  装完启动不了比装不上更气人，所以不硬装。只补依赖时（`needGit: false`）不查 Git。
- **镜像比对决定从哪拉**：`Services/TavernMirrors.cs` 用一次 `git ls-remote --refs <镜像地址>`
  取回镜像的全部分支与标签（内存缓存 30 分钟，失败缓存 60 秒），再和当前选的版本比；
  有同一个标签 → 界面显示「镜像可用」并走镜像，没有 → 显示「直连安装」并退回 GitHub。
  选的是 `Github` 通道时不显示「镜像可用」，只有「直连安装」。
  不走「按版本逐个探测」——二三十个版本就是二三十次往返。
- **安装前必清暂存目录**：`.sillytavern-staging` 若上次被强杀/崩溃留下，`git clone` 到非空目录
  会直接失败（`destination path already exists`），而这条失败会被当成「安装失败」一直重复——
  用户看到的就是「装过一次崩了，之后再也装不上」。`RunAsync` 在 `Directory.CreateDirectory`
  之后先 `DeleteTree(StagingRoot)`；有 `IsRunning` 闸门，不会误删正在用的那份。
- **实例变化必须回 UI 线程广播**：`TavernInstances.Changed` 的订阅者（仪表盘 / 版本页 / 扩展页 /
  资源页）收到后**直接改控件**，所以广播统一走 `TavernInstances.RaiseChanged()`，
  它用 `App.MainWindow.DispatcherQueue` 封送。**不要再直接 `Changed?.Invoke()`**——
  `InstallBuiltinAsync` 的收尾一旦落在后台线程，订阅方第一句 `TextBlock.Text = …` 就抛
  `COMException`（RPC_E_WRONG_THREAD），从 `async void` 的按钮处理器冒出去，进程当场消失。
  实测：后台线程调 `ReloadBuiltin()` → `probe.thread fail=COMException`；封送后 `probe.thread ok`。
  同理，`OnboardingInstances.InstallBuiltinAsync` / `InstallBuiltinDependenciesAsync` 收尾**
  不要 `ConfigureAwait(false)`**：那两步改全局状态并广播，本就该在调用方线程。
- **换版不先删旧版**：旧目录先改名到 `.sillytavern-old`，新代码就位后才删它；
  落位失败会把旧目录原样挪回。**删目录必须走 `DeleteTree`**：Git 把 `.git/objects/pack`
  设成只读，直接 `Directory.Delete(recursive:true)` 会中途抛 `UnauthorizedAccessException`，
  留下删了一半的目录（这条是实测踩出来的）。
- **装完以磁盘为准**：`TavernInstances.ReloadBuiltin()` 重读 `package.json` 的 `version`，
  失败路径也要调一次——回滚过的目录只能由磁盘说了算。
- **日志**：`logs\sillytavern-<时间戳>.log`，含最终选用的源、`git` 原始输出与耗时；
  远端 `Counting/Compressing objects` 的百分比行不进日志（一秒几十行，只会冲掉有用信息）。
  界面进度按 `Receiving objects → Resolving deltas → Updating files` 三段映射，回调限流 1%。
- **依赖装在哪、怎么装**：代码落位之后在安装目录里跑
  `node <node 目录>\node_modules\npm\bin\npm-cli.js install --omit=dev --no-audit --no-fund
  --loglevel=http --registry=<设置里的源>`。`node_modules` 有几万文件，放暂存目录再整体改名只会更慢；
  而且依赖失败时留下的正是「有代码、缺依赖」，用户点一次「安装依赖」就能修好。
- **不改全局 npm 配置**：源用 `--registry` 传参，只作用于这一次进程，绝不写 `~/.npmrc`。
  也不要改成 `npm config set`——那会悄悄改掉用户自己的环境。
- **npm 要跑 node 而不是 npm.cmd**：`.cmd` 是批处理，重定向时得先起 cmd.exe，
  退出码与编码都会拐一道弯；直接用 node 跑 `npm-cli.js` 拿到干净的行流。
- **依赖阶段的进度**：npm 没有可信百分比，界面用不确定态；文案按「解析依赖（packument 计数）→
  安装依赖（tar 包计数）」推进，另有每秒一次的心跳把耗时写进文案——npm 解包时完全不出声，
  没有心跳界面会像卡死。
- **失败语义**：`TavernInstallResult.DepsReady` 区分「代码在、依赖缺」与「彻底没装」。
  前者 InfoBar 用 Warning（依赖没有装好），后者才是 Error（安装失败）。

## 版本列表（内置实例）

`Services/TavernReleases.cs` 是版本列表的唯一入口，仓库页只调 `GetAsync`，不要自己拼 API 地址。

- 接口固定为 `TavernReleases.ApiUrl`（`/releases?per_page=30`），地址经
  `GithubAccel.Targets()` 展开：加速开着先 `gh-proxy.org` 再直连，关着只直连。
  与下载源选的是镜像还是直连**无关**——版本列表始终在 `api.github.com`。
- **加速是独立出口，不是同一条线路的备胎**：中转端有自己的 Token 池，和直连那
  60 次/小时互不相干。所以某条出口返回 403/429 时**必须继续试下一条**，
  不能像以前那样一句「换直连也一样」直接放弃——那正好把这个功能废掉了。
  只有所有出口都被拒才报限流，并在文案里带上 `Retry-After` / `X-RateLimit-Reset`
  换算出的恢复时间；加速关着时提示去设置里打开。
- **中转端 403 值得再试一次**：gh-proxy 前面挂着 CDN（响应带 60 秒缓存），
  偶发 403 是它自己的频率限制，等 1.2 秒重试常常就命中缓存了。直连不重试——
  GitHub 的 403 是「这一小时 60 次用完了」，再试只是多花一次额度。
- **缓存是「不要频繁请求」，不是「永远不请求」**：`CacheTtl` 15 分钟内直接用，
  过期在页面打开时自动校验一次；失败后 `FailureCooldown` 5 分钟内不再自动重试
  （手动刷新不受限制）。但冷却**只在手里有缓存、且出口配置没变时**才生效：
  没有缓存还压着不请求，用户看到的就是一个既没数据又不会去要的死页面；
  刚打开加速却继续吃上一次直连失败的冷却，表现就是「开了加速还是那个 403」。
  出口配置 = 加速开关 + 代理方式，记在 `_lastFailureExit`，一变冷却即作废。
- **条件请求不花额度**：缓存里存 GitHub 的 `ETag`，下次带 `If-None-Match`；
  304 按 GitHub 规定不计入限额，所以「经常校验」和「省额度」可以同时成立，
  304 时把 `FetchedAt` 刷新为当前时间，界面显示「已更新于」而不是「缓存于」。
  `ETag` 记来源出处（`_etagSource`），只发回当初那条出口：中转端与直连给的 ETag
  是两套，混着用只会换回无意义的 200 全量响应。
- 缓存路径：`%Temp%\astrabrew-launcher\caches\sillytavern-releases.json`，内存再缓存一层。
  缓存是中间产物（删了只是多请求一次），所以放临时目录而不是 AppData；路径统一取
  `AppPaths.CacheRoot`，不要在页面里自己拼。
- 刷新失败时继续显示旧缓存，并把原因折成一句话给全局消息；**不要**清空列表或弹堆栈。
  手里还有列表时标题写「刷新失败」，一条都没有才写「版本列表不可用」。
- 发布说明是 Markdown，展示前只做最小整理（去 `#`、`*` 换 `•`、压空行），不引渲染库。
- 内置实例的版本优先读 `sillytavern\package.json` 的 `version`；读不到才用
  `TavernInstances.DefaultVersion` 占位。元信息（日期 / 标签）只写发布列表里真有的事实，
  **不要**编体积和文件数。
- 没装（`TavernInstances.BuiltinInstalled == false`）时界面写「未安装」：不显示版本号、
  不显示元信息胶囊、不出现「使用中」，下拉框也不给任何版本打「当前」。
- 有代码、缺依赖（`BuiltinInstalled && !BuiltinDepsReady`）时卡片挂「待装依赖」胶囊，
  隐藏「使用内置实例」（切过去也起不来），仪表盘版本说明写「缺少依赖」。
  这类实例不能成为当前实例（`TavernInstances.Use` 与仪表盘下拉都会拦）。

## 本地实例（扫描 / 导入）

本地实例是**真实目录**：进列表只有一条判据——目录里的 `package.json` 的 `name` 等于
`sillytavern`。目录叫什么、有没有 `config.yaml` 都不作数。判据只在
`InstanceScanner.TryReadManifest` 一处，扫描、手动导入、启动时恢复清单一律走它，
免得三处各写一套、慢慢走偏。

- **引擎与会话分开**：`Services/InstanceScanner.cs` 是纯扫描逻辑（无 UI、可独立跑），
  `Services/InstanceScan.cs` 是「本次扫描」的状态机。页面与弹窗都只读
  `InstanceScan.State`，不自己算进度。
- **扫描在后台任务里跑，弹窗只是观察窗口**：点「扫描」= `InstanceScan.Start()` + 开弹窗；
  关掉弹窗不中断，扫描期间再点按钮只把弹窗重新打开（`IsRunning` 时不重复起）。只有
  「取消扫描」才停。取消/失败都保留已找到的实例——扫到的东西没理由因为取消就丢掉。
- **线程按盘分配**：总预算由「设置 → 占用 CPU 核心」决定（`ResolveBudget`），三档的区别是
  **给系统留多少**——自动 = 留一点给系统（8 核以上留 2，小机器留 1）其余全用来扫；
  一半 = 对半分；全部 = 逻辑核心全开（IO 密集型任务抢不卡系统）。
  再用 `AllocateThreads` 均分到每块盘、余数从前往后各加一条，**合计严格等于预算**
  （向上取整的均分会让 4 盘 × 4 = 16 超出自动的 14）。每盘至少一条，单盘上限 16。
  弹窗右上角把「N 条线程 · 自动 · 12 核留 2 给系统」直接写出来，让人看得出设置生效了。
  只扫 `DriveType.Fixed` 且已就绪的盘，再用 `PhysicalDrive.Describe` 问一遍总线类型，
  USB / 1394 / 读卡器一律不扫——外接硬盘常被系统报成「固定磁盘」，插着不动跟内置盘没差别，
  但拔掉就没了。硬盘是 IO 密集型，别为了「看起来快」把线程数调大，一块盘上多出来的线程只是排队。
- **机械盘要单独说明**：`PhysicalDrive` 用 `IOCTL_STORAGE_QUERY_PROPERTY` 的
  `StorageDeviceSeekPenaltyProperty` 问「有没有寻道代价」——机械为真、固态为假，问不到再看型号里
  有没有 SSD / NVMe，仍问不到就是 `Unknown`（不猜）。扫描范围里出现机械盘时，弹窗挂一句
  「机械硬盘的读取速度较慢，请耐心等待」：固态上十几秒的事，机械盘可能要好几分钟，
  不解释一句就会被当成卡死。句柄用 0 权限打开，普通用户就能问，不必提权。
- **排除规则要保守**：跳过错了就是用户看不见自己的实例。名单只有两类——
  按名字（系统目录、`$Recycle.Bin`、`node_modules`/`.git`、各种 Cache/Temp）与
  按根（`%LocalAppData%\Temp|Packages|Microsoft`、`WinSxS`、`TempRoot`、内置实例目录、
  暂存目录）。重解析点（junction / symlink）一律不跟进去，否则会绕回上层或连到别的盘。
  一台开发机上九成以上的目录数都在 `node_modules` 与各种缓存里，跳过它们才有可能几十秒扫完。
- **命中就进列表**：`onHit` 在工作线程回调，`InstanceScan` 转投到 UI 线程再调
  `TavernInstances.AddLocal`，因此扫描期间列表是实时长的，不用等全盘扫完。
  `InstanceScan.Changed` 一律在 UI 线程触发，订阅者可以直接改控件。
- **扫完的盘把线程让出来（工作窃取）**：`Work(home)` 里本盘 `Pending` 归零就不再从本盘取活，
  改由 `FindVictim()` 挑积压最多的盘借目录处理，全部盘都完了才退出。固态盘通常先完事，
  它的核心于是转去啃机械盘，整轮结束时间由最慢的盘决定，不该让快的盘提前下班。
  进度、命中、当前目录一律记在**目录所属的那块盘**上（借来的目录也用 victim 的 state 处理），
  否则「这块盘扫到哪」又会变成别人的路径。每盘 `Workers`（含支援）与开局分到的 `Threads`
  是两个数，弹窗在还在扫的盘上直接写「已查 N 个 · M 线程」，让空闲核心的去向看得见。
- **进度要有分母才算进度**：目录总数扫完才知道，所以 `ScanStats` 把每块盘上次扫完的数记在
  `data/scan_stats.json`，下次开扫就有分母。本次发现数超过它时只往上抬（`Expected` 只增不减）。
  没有记录（首次）时 `Estimating` 为真：环转圈、右边写「正在估算时间…」，不拿「已发现」当分母
  画弧——那个分母一直在长，弧会先冲高再冻住，比转圈更让人以为坏了。扫完一律画满环；
  但「取消 / 失败」只画已扫到的比例，给个满环再配「已停止」是自相矛盾的。
- **环的百分比只涨不跌**（`ScanDriveRow.Floor`）：分母还在长的时候比例会往回掉，环倒退看起来像卡死。
- **剩余时间取最慢的那块盘**：几块盘并行扫，整场结束时间由最慢的一块决定，把剩余时间加起来只会吓人。
- **一眼看得懂的两处显示、一份数据**：列表顶部不再放摘要条（扫到哪了、找到几个这些话由右下角的
  常驻消息一直说着），只留一个进详情的图标按钮；弹窗只放消息里没有的细节——每块盘各自的
  进度环、剩余时间、此刻的目录。弹窗不持有任何进度，`Render()` 整块重画，行对象复用只改数值
  （换新对象会让 `ProgressRing` 每次重建，动画一直从头开始）。
- **导入选的是 `package.json` 而不是目录**：判据就在这个文件里，选文件等于把判据摆出来，
  也省得替他猜 package.json 在哪一层。校验走 `TavernInstances.AddLocal`，用
  `LocalAddStatus` 区分「已在列表 / 是内置实例 / 不是酒馆 / 路径读不到」，界面按枚举挑文案。
- **内置实例目录直接拒绝**（`IsBuiltinPath`）：它已经由「内置实例」页签托管，再加一份会出现
  两个入口指向同一份代码。扫描时也把它整体排除，扫出来再拒绝一遍纯属浪费。
- **去重按归一化路径**：`PathMatch.Normalize`（绝对路径 + 去尾分隔符）+ `OrdinalIgnoreCase`，
  不按目录名、不按版本号——同一份代码被扫两次是最容易犯的错。
- **清单只存路径**（`data/local_instances.json`，先写 `.tmp` 再换名）：版本、依赖一律现读磁盘，
  用户 `git pull` 过之后界面才是对的。启动时逐条复核（目录在 + 仍是酒馆），失效的静默丢弃；
  用户自己移动目录是很正常的事，不该弹错误。
- **本地实例补依赖**走 `TavernInstaller.InstallDependenciesAsync(root, …)`：装在该实例自己的
  目录里，不碰内置实例那一份。装完一律 `TavernInstances.ReloadLocal` 以磁盘为准，
  不拿返回结果里的标记当真。
- **各行的 `Node` 是同一套运行环境**：启动器只有一个 Node（设置里选内置还是系统），
  不是每个目录各自带一个。探测一次后由 `SetRuntimeLabel` 铺到所有行，探不到就写「Node 未检测」，
  不要按目录名猜版本。

## 浏览器选项只在普通模式出现

酒馆配置页的「自动打开浏览器」「默认浏览器」两行（小白版与高手版各一份）只在**普通模式**下显示：
桌面模式由启动器自己开窗口、服务器模式根本不弹页面，这两项对它们没有作用。

- 判断走 `TavernSettings.IsNormalMode`（= `LauncherSettings.StartMode == Normal`），
  在 `SyncBrowserRows()` 里统一处理，`Loaded` 与 `TavernSettings.Changed` 都会调它。
- **连解释条一起去掉**：以前还留着一条「当前不是普通模式，浏览器相关选项已隐藏」的 InfoBar，
  摆在那反而像还留着选项。现在整行消失，什么都不说。
- 副标题与项数要跟着变，否则「端口、监听地址、协议栈与默认浏览器」「5 项」会和界面自相矛盾：
  高手版分组副标题切到「端口、监听地址与协议栈」，小白版项数 5 → 3。
- 仪表盘的快速切换有**四档**：谷歌 / Edge / 火狐 / 默认浏览器（= `BrowserKind.System`）。
  四个胶囊放在 `controls:WrapPanel` 里，窗口窄时自动折行，不会把最后一颗挤出面板。
- **下拉框的索引要覆盖四项**：`TavernConfigPage.Browser_SelectionChanged` 里 3 → `System`、
  `SyncBrowserSelection` 里 `System` → 3。漏了这条会把「默认浏览器」悄悄存成 Chrome，
  而两边共用 `TavernSettings.Browser`，被坑的是另一个页面。
- `GlobalTavernConfig.HasGlobalConfig == false`（还没有 config.yaml）时，仪表盘这四个胶囊**整组禁用**
  并提示先去酒馆配置页生成 / 导入——那会儿写 `browserLaunch.browser` 无处可写，
  让用户点完以为生效了，是更坏的结果。

## IP 白名单（两份，服务器模式推导；普通模式记住用户那份）

`TavernSettings` 是唯一入口，内部其实有**两份名单**，谁都不覆盖谁：

| 名单 | 存在哪 | 谁在用 |
|---|---|---|
| 用户名单 `_userHosts` | `settings.toml` 的 `tavern.user_whitelist`（逗号分隔） | 普通 / 桌面模式，可加删，回环不可删 |
| 推导名单 `BuildServerWhitelist()` | 只写 `config.yaml` | 服务器模式，全部锁定 |

| 启动模式 | 名单 | 能否编辑 |
|---|---|---|
| 服务器 · 局域网 | `127.0.0.1`、`::1`、本机 IP、本机网段（如 `192.168.8.0/24`） | 锁死 |
| 服务器 · 互联网 | `127.0.0.1`、`::1`、`0.0.0.0/0`、`::/0`（全开放） | 锁死 |
| 桌面 | 只有 `127.0.0.1`、`::1`（页面由启动器 WebView2 从本机打开） | 锁死 |
| 普通 | 用户名单（首次从 config.yaml 迁移，没有则本机 IP + 网段做底） | 可加删 |

`WhitelistLocked` 是「服务器 **或** 桌面」，`BuildDerivedWhitelist()` 里桌面模式直接返回回环两条——
它没有「服务范围」可讲，界面文案也不该再说「按服务范围生成」。

- **切到服务器模式不许写用户名单**，切回来才能原样恢复。以前只有 config.yaml 一份，
  服务器模式一写就把用户条目冲掉，切回来要么丢了、要么残留 `0.0.0.0/0`——这是最容易复发的坑。
- 模式一变（`LauncherSettings.Changed` + `_whitelistMode` 比较）就 `ApplyWhitelist()`：
  只切换视图，两份数据都不动。只有用户自己增删才走 `SyncUserHosts()`（同时写 settings.toml 与 config.yaml）。
- **去重与规范化**（`NormalizeHost` / `NormalizeHosts` / `Covers`）：
  CIDR 主机位归零（`192.168.8.21/24` → `192.168.8.0/24`）、`/32`、`/128` 折成单个地址、
  完全相同的合并、**被更宽网段覆盖的条目删掉**（有 `192.168.8.0/24` 时 `192.168.8.21` 是废话）。
  添加时两个方向都判：新条目被已有网段覆盖 → 拒绝并说明；新条目覆盖了已有条目 → 清掉那些。
  启动与每次重建都会做一遍，规范化结果写回 settings.toml。
- 只收 IP / CIDR：**`localhost` 会被 SillyTavern 判成 Invalid IP 丢掉**，等价物是 `::1`；
  `0.0.0.0` 单条不匹配任何地址，全开放要写 `0.0.0.0/0`，IPv6 还要 `::/0`。
- 界面：`SyncWhitelistUi()` 按 `WhitelistLocked` 显隐输入框与说明；条目自带 `IsLocked`，
  锁定项不出删除按钮。
- **标签（Tags）而不是列表**：IP / 网段都很短，一行横着能放五六个，竖列表纯属浪费横向空间。
  两个 `ItemsControl`（小白版 / 高手版）都用 `ItemsPanelTemplate` + `panels:WrapPanel`
  （`Views/Controls/EditorPanels.cs` 里的最小实现，WinUI 3 没有 FlexLayout），
  条目模板是页面资源里的 `WhitelistTagTemplate`：锁定项 = 中性底 + 小锁（`LockedTagChipStyle`），
  自定义项 = 强调色淡底 + 小叉（`EditTagChipStyle` + `ChipCloseButtonStyle`）。
- **`WrapPanel` 的 Arrange 必须沿用 Measure 的宽度**：外层 ScrollViewer 可能把 `finalSize.Width`
  传成「内容想要的宽度」（比视口宽），拿它换行等于不换行——标签会一路排到卡片外被裁掉。
  面板里记下 `_limit`，Arrange 取 `Math.Min(finalSize.Width, _limit)`。
  同时 ScrollViewer 要写 `HorizontalScrollMode="Disabled"`（只设 `HorizontalScrollBarVisibility`
  仍会按无限宽测量）。改标签布局时先测「刚好比一行多一条」的数量，最容易暴露这个坑。
- **外层仍限高**（`ScrollViewer MaxHeight="150"`，约 5 行标签）：极端情况（几十条）也不拉长页面。
  别把 `MaxHeight` 改成 `MinHeight`：外层页面本来就是 ScrollViewer，高度约束是无限的。
  添加成功后 `ChangeView` 滚到底（新条目接在末尾），用 `DispatcherQueue.TryEnqueue` 等布局完成再滚。
- **回车即添加**：两个输入框都挂 `KeyDown="WhitelistInput_KeyDown"`，`VirtualKey.Enter` 时
  按屏幕上的「添加」同一条路径走，并 `e.Handled = true`；成功后清空文本、焦点留在框里，
  好连着填下一个。提示文字写「输入 IP 或网段，回车即可添加」，别只写示例。
- 起服务前 `TavernRuntime` 读 `WhitelistHosts` 快照写盘并打一行
  `白名单（普通模式）：127.0.0.1、::1、…`——排查「连不上」先看它。
- 集合绑在 ItemsControl 上，**改集合必须在 UI 线程**：`ReplaceWhitelist` 会自己转投。
- `ItemsSource` 已经绑了集合的 `ItemsControl`，**不能再动 `Items`**：`Items.Clear()` 会抛
  `COMException` 并让整页导航失败（第一次做只读镜像就踩了）。要改就改被绑的那个集合。

### 私有地址放行范围（`privateAddressWhitelist`，与白名单成对写）

`config.yaml` 里还有第二张名单：`privateAddressWhitelist.allowedRanges` + `enabled`。它管的是**出站**
（酒馆能连哪些私有地址，比如本机 / 局域网上的模型服务），与 `whitelist` 的「谁能连进来」是两件事，
但**必须成对写**：只写 `whitelist` 时，`listen: true` 下酒馆每次启动都会刷
「To enable, provide trusted addresses in privateAddressWhitelist.allowedRanges…」；用户按提示自己改，
两条名单迟早对不上。

- 唯一写入点仍是 `GlobalTavernConfig.ApplyWhitelist(hosts, privateRanges)`：两张表加两个开关
  （`whitelistMode` / `privateAddressWhitelist.enabled`）一起对，内容没变不写盘。
- 范围 = 白名单 + 本机网段（`TavernSettings.BuildPrivateRanges`）。**不完全照抄**白名单：
  桌面模式的访问白名单只放行回环，照抄会把局域网上的模型一并挡掉——补上本机网段才不会把人锁在门外。
- 界面上**只有一个可编辑列表**（小白版 / 高手版共用同一份数据），高手版那块「私有地址放行范围」
  是只读镜像，条目全部按锁定项渲染。做成两个都能改的列表，必然有一天对不上。
- 老版本 `config.yaml` 没有这一段时，`SetScalar` / `SetList` 找不到键就原样返回——不凭空造段；
  界面用 `HasPrivateAddressWhitelist` 提示「这一项不会写入」，而不是假装已经同步好了。
- 迁移读的是**两张表的并集**（`ReadWhitelist()` + `ReadPrivateRanges()`），
  并把 `127.0.0.0/8` / `::1/128` 折回 `127.0.0.1` / `::1`：用户只改过其中一张时，另一张不会把他的选择冲掉。
- 起服务时打两行：「白名单（…）：…」与「私有地址放行范围：…」，排查「连不上」先看它们。
- 顺带修的一处日志口径：**`stderr` 不等于错误**。Node 连 `console.warn` 都走 stderr，一律标红的话，
  代理与私有过滤同时开启时那两条「请求代理已启用」的提示会红着出现，真错误反而被淹。
  现在 `ClassifyLine` 只在有 `error` / `ERR!` 关键字时标 ERROR，其余 stderr 降为 WARN。

## 扫描详情弹窗（`ScanDetailDialog`）：Grid 分行，别用 StackPanel

内容是「状态头 + 逐盘进度 + 机械盘提示 + 找到的实例 + 脚注」五段，其中两段会长（盘多、实例多）。

- **根容器必须是 Grid + 固定高度**（720 × 560），不能是 StackPanel：StackPanel 只会一路长高，
  超出 ContentDialog 可视区的部分被边框直接裁掉——这就是「找到的实例显示不全、滚动条都露不出来」的成因。
- 行分配：盘列表 `Auto` + `ScrollViewer MaxHeight="186"`（正好三张卡，58 + 6 间距，不露半张）；
  实例列表 `*`（吃掉剩余高度，自己滚）。**不要给实例列表写死 MaxHeight**，那是把「能看几条」
  绑在一个与窗口无关的魔数上。
- 高度要保守：ContentDialog 的可用高度 = 窗口高 − 标题 − 页脚 − 内边距。写 640 时脚注（最后一行 Auto）
  会被挤出可视区并塌成 0×0，肉眼就是「脚注不见了」。560 在 975 高的默认窗口里刚好全放下。
- 新命中用 `DispatcherQueue.TryEnqueue` 再 `ChangeView(null, ScrollableHeight, null)` 滚到底：
  不等一次布局的话 `ScrollableHeight` 还是旧值（等于没滚）。
- 弹窗只是观察窗口：关掉不停扫描，「取消扫描」是另一个明确动作。

## 仪表盘状态灯（三态：进行中 / 运行 / 未运行）

`SetServiceRunning()` 一处决定：`StatusRing`（ProgressRing）、`StatusHalo` + `StatusDotRunning`、
`StatusDotStopped` 三者互斥。

- **进行中（`state.IsBusy`：Starting / Stopping）** → 只显示转圈，两个圆点与光晕都收起。
  少了这一态，点下「启动」的瞬间灯就变红，看着像已经失败——这是这一态存在的唯一理由。
- 运行态才启动呼吸动画（`StartStatusPulse`），停止 / 进行中都 `StopStatusPulse`。
- 判据是 `settled = running && !busy`，别写成 `running`：重启过程中 `Running` 可能短暂为真。
- 状态文字沿用 `Dashboard.Service.*` 的五个键（启动中 / 运行中 / 停止中 / 失败 / 已停止），不需要另加。

状态卡片里**不再显示版本胶囊**：顶部标题栏有「内置 · v1.19.0」，下面还有「当前版本」卡，
同一件事说三遍只会把状态文字挤窄。版本信息只保留在那两处。

## 默认数据存放目录（注册表统一管理整个根目录）

设置页「默认数据存放目录」是**唯一**的数据根入口，行里显示的是 `AppPaths.RoamingRoot`
（整个根目录，不是只显示 `data` 子目录），旁边有「更改」与打开目录。
旧的「全局数据目录」行已移除——全局目录只是 `<根目录>\data\sillytavern`，跟着根目录走。

- **路径存注册表**：`HKCU\Software\AstraBrew Launcher` 的 `DataDir` 值（`REG_SZ`，存展开后的绝对根目录）。
  没有值 / 值非法时回落到出厂默认 `%AppData%\AstraBrew Launcher`；读写集中在 `Services/AppPaths.cs`
  的 `RoamingRoot` / `WriteRoot`。`DataPaths.Root` 只是 `<RoamingRoot>\data`，不再自己读注册表。
- 所有派生路径都跟 `AppPaths.RoamingRoot` 走：`settings.toml`、`bin`（Node/Git/PM2/Caddy 内置环境）、
  `sillytavern`（内置酒馆实例）、`data`（角色卡/预设/世界书/配置/实例清单/扫描统计/gitconfig/winhide）、
  `logs`、`pm2`、`.sillytavern-staging` 等。`LocalRoot`（`%LocalAppData%` 的 WebView2/缓存）与
  `TempRoot`（临时下载与 caches）**不跟着搬**。引导迁移里旧版目录/兄弟启动器定位用 `AppPaths.DefaultRoot`。
- **切换＝整个根目录剪切**：`DataDirMigration.MoveContents` 把旧根目录的顶层条目逐个移到新根目录
  （跨盘走复制后删源），同名冲突报错并回滚已移动项，旧空目录删除。目标非空且旧目录有数据时拒绝；
  新旧互为父子目录、酒馆运行中（含 PM2 托管）时拒绝。
- **迁移时启动器不退出**：设置页先 `SettingsStore.SaveNow()` 把当前设置刷到旧位置，再
  `SettingsStore.Suspend()` / `RuntimeLog.Suspend()`（关掉日志写句柄、暂停设置落盘，旧根目录里
  不能再有被本进程占着的文件）。目标可写时在后台线程直接 `MoveContents`；目标需要管理员时
  以 UAC 拉起无界面助手（`--data-root-move "旧根" "新根" "进度文件" "结果文件"`，`RunHelper`
  只搬文件、写进度与结果文件，不写注册表），主进程**不退出**，在进度弹窗里轮询进度文件。
  搬完由主进程 `AppPaths.WriteRoot(newRoot)`（写失败则把数据搬回旧位置）；随后
  `SettingsStore.Resume()` / `RuntimeLog.Resume()`（按新根目录重新打开），刷新
  `TavernSettings.ReloadFromActiveConfig()` 与页面上显示的路径。
- **路径读取必须是动态的**：因为根目录会在运行中转走，所有派生路径都写成
  `=> Path.Combine(AppPaths.RoamingRoot, …)`，不能在静态初始化里缓存（`SettingsStore.FilePath`、
  `InstallLog.FolderPath`、`RuntimeLog.FolderPath`、`ActivityLog.FolderPath`、`ConsoleArchive.FilePath`、
  各 Installer 的 `InstallRoot` / `StagingRoot` / `HomePath` / `CommandPath`、`Pm2Service.LogFolder`、
  `TavernInstances.BuiltinInstallRoot`、`RuntimeProbe.BuiltinRoots` 都已是属性）。
- **进度**：`DataDirMigration.MoveContents(old, new, progress)` 的回调是 `MoveProgress(Percent, Item)`，
  按各顶层条目字节数加权（`DirectoryMover.MoveDirectory` 逐文件回调 `onCopied` 细化跨盘复制），
  全空目录时退化为按条目数。进度弹窗禁用 Esc / 关闭（`Closing` 取消）并把空底栏收起。
- **管理员标记与酒馆提权**：`Elevation.IsElevated` 为真时标题栏 `AdminBadge` 显示「管理员」。
  直接启动酒馆时子进程 `UseShellExecute=false` 自动继承提权令牌；PM2 模式先
  `Pm2Service.EnsureElevatedDaemonAsync` 检查 `PM2_HOME\pm2.pid` 对应 daemon 是否提权，
  没提权就 `pm2 kill` 让下一次 `pm2 start` 从提权进程拉起管理员 daemon。
- 小白版隐藏这一行：`ApplyLevel()` 里 `DividerBeforeDataDir` / `DefaultDataDirRow` 跟 `DataLocation` 一起收起。
- **别用「打包」配置调试数据目录相关逻辑**：`Properties\launchSettings.json` 的
  `AstraBrew Launcher (Package)`（`MsixPackage`）会给进程加包身份，`%AppData%` / `%LocalAppData%`
  的读写被静默重定向到 `%LocalAppData%\Packages\<包族名>\LocalCache\`（EFS 加密），
  `%AppData%` 与资源管理器里都看不到那份数据（界面显示的仍是逻辑路径）；而且该环境下
  **目录改名（`Directory.Move`）一律 Access denied**（文件改名/创建/复制/删除都正常）。
  默认配置已把 `(Unpackaged)` 放第一位。代码里的兜底：`DirectoryMover` 改名失败自动退回复制+删源
  （内置环境、内置酒馆的落位都走它）；`ShellFile.ToShellPath` 在打包运行时把 AppData 逻辑路径
  翻译成包容器里的真实路径再交给资源管理器（否则「打开目录」会落到「文档」）。

## 全局酒馆配置（首次获取）

**生效与操作的只有全局那一份**：`data/sillytavern/config.yaml`。读取、修改、覆盖、删除都针对它，
由 `Services/GlobalTavernConfig.cs` 的 `ActivePath` 统一给出，其它地方不要自己拼路径，
更不要因为全局缺失就退到默认路径去用。

默认位置 `data/default/sillytavern/config.yaml` 只是**恢复默认用的底稿**，不是生效配置：
全局缺失时先 `RestoreFromDefault()` 把它复制成全局（静默、不打扰用户），
底稿也没有时才联网取一份——取回先落默认位置、做几项开箱优化，再复制成全局配置。
此后用户改的都是全局那份，默认位置始终保持一份干净的底稿。

全局不存在且底稿也恢复不出来时，酒馆配置页盖一层遮罩（`ConfigMask`），只能点「获取默认配置」：
`FetchAsync` 按 `BuildTargets()` 的顺序下载，**镜像 → 加速 → 直连**：
- 镜像 = GitCode 上的同一份文件（`GlobalTavernConfig.MirrorUrl`：
  `https://raw.gitcode.com/GitHub_Trending/si/SillyTavern/raw/release/default/config.yaml`），
  国内直连、不占 GitHub 额度，所以排第一；它**不套加速前缀**（镜像不是 GitHub 域名）；
- 镜像取不到时按 `GithubAccel.Targets` 走：开着加速就先加速、失败回退直连，关着就只有直连。

取回后先 `ApplyLaunchDefaults` 做开箱优化，写默认位置，再复制成全局配置。
优化只有四项，且**逐行改、不整份重写**（注释与其它选项原样保留）：
`port: 11451`、`listen: true`（允许局域网）、`protocol.ipv6: true`、白名单只留
`127.0.0.1` 与 `localhost`。只认顶格的 `port:` / `listen:` / `whitelist:`——
`browserLaunch.port`、`whitelistMode`、`whitelistDockerHosts` 这些都不能误伤。
拿到手要校验内容像 YAML（含 `whitelistMode` 与 `port:`），别把代理塞回来的错误页写进配置。
成功后遮罩撤掉，表单同步成同一组值（端口、局域网开、白名单调 `TavernSettings.ResetToLocalOnly`）。

「重置为默认」按钮走同一条回退链，但**不弹遮罩**：`ResetAsync` 有底稿就强制覆盖全局
（与 `RestoreFromDefault` 的「只在全局缺失时恢复」不同，重置本来就是要抹掉改动），
底稿不在就直接 `FetchAsync` 联网取。结果用 `GlobalConfigFetchResult.Downloaded`
区分「本地恢复」还是「联网下载」，消息里据此写清来源；期间只禁用按钮、改状态文案。

**导入配置**：选完 `config.yaml` 先问「覆盖还是合并」（`ContentDialog` 的
Primary=覆盖 / Secondary=合并 / Close=取消），两者都只写全局那一份：

- 覆盖 = `OverwriteGlobal`，整份替换，现有改动全丢；
- 合并 = `GlobalTavernConfig.MergeIntoGlobal` + `Services/YamlMerge.cs`：**以当前配置为基座，
  只补导入里「当前没有的项」**，当前已有的值一个不动。实现是整块搬运而不是解析成对象再序列化——
  官方配置大半是注释说明，重新序列化会把它们全丢掉。插入位置取「段内最后一个内容行之后」，
  不是段尾（段尾常是给下一个段做说明的注释）；缩进按父段现有子键对齐；
  类型对不上（当前标量 vs 导入是块）就保留当前，宁可少合也不产出坏 YAML。
- 导入前用 `LooksLikeConfig` 挡掉不像酒馆配置的 YAML（缺 `port` / `whitelistMode`）。

**配置页读写的是真实文件**（`Services/YamlConfig.cs`）：进页面 `LoadFromConfig()` 从全局配置读，
改动**自动保存**——没有保存按钮。用户在控件上动一下 → `MarkDirty()` 重启 700ms 防抖计时器 →
停手后才 `SaveToConfig()` 落盘（边打字边写文件没有意义）；离开页面走 `OnNavigatedFrom` 立刻补一次，
不能等 `Unloaded`（那之前窗口可能已经关了）。首次获取 / 恢复默认 / 导入之后都重新读一遍，
不能只改界面不上盘——否则重进页面又变回原样。写盘走 `YamlConfig.SetScalar/SetList` 的定点改写
（只改命中的那一行/那一段，注释与其它选项原样保留），路径是点分形式
（`listenAddress.ipv4`、`browserLaunch.enabled`）。加载期间用 `_loading` 标记屏蔽保存触发，
否则「把文件读进控件」会被当成用户改动又写回一遍。
已接的字段：`port`、`listen`、`listenAddress.ipv4|ipv6`、`heartbeatInterval`、
`browserLaunch.enabled|browser`、`whitelist`（整段替换，`localhost` / `127.0.0.1` 恒锁定）。

**高手版字段靠命名约定自动接入**（`Field_` / `FieldArray_` / `FieldEnum_` 前缀）：

| 名字 | 含义 |
|---|---|
| `Field_ssl__certPath` | 标量 → `ssl.certPath`，层级用 `__` 分隔 |
| `FieldArray_cors__origin` | 多行文本 ↔ 数组（`cors.origin`），空列表写回 `key: []` |
| `FieldEnum_thumbnails__format` | 下拉框 ↔ 关键字，`Tag="jpg,png,webp"` 提供索引到值的映射 |

类型由控件决定：`CheckBox` / `ToggleSwitch` → 布尔，`NumberBox` → 数字（`NaN` 时跳过，不把 `null` 写成 0），
`TextBox` / `PasswordBox` → 字符串。`EnumerateFields()` 从视觉树收集控件（折叠的分组也在树里），
`HookFieldEvents()` 统一挂变更事件——这些控件原本没有任何事件，不挂就不会触发自动保存。
新增高手版选项时**只要按约定起名**，读写与自动保存都会自动生效；没起名的控件不会被写回，
所以接一个字段前先确认它在官方 config.yaml 里的路径（别拿界面文案猜）。

**两套说明的写法不同，别混**：

- 高手版：说明照官方 `default/config.yaml` 的注释写（中文转述，不丢信息），末尾标出对应字段，
  例如「毫秒；同一用户两次聊天备份之间的最小间隔。对应 backups.chat.throttleInterval。」——
  用户拿记事本打开配置时能一一对上。裸 CheckBox 的说明放进 `ToolTipService.ToolTip`，口径相同。
  单位以官方为准：`heartbeatInterval` 是**秒**、`sessionTimeout` 是**秒**、`throttleInterval` 是**毫秒**。
- 小白版：只放日常几项，说明要口语化、不出现字段名与协议术语，
  例如「手机、平板访问酒馆时用的门牌号，一般不用改。」——两版的差别不只是数量，也是措辞。
尚未接入：缩略图尺寸（`thumbnails.dimensions` 是对象数组，需要索引写入支持）、内存缓存容量
（官方是 `'100mb'` 字符串，界面是数字框）。

## 控制台与酒馆进程

**运行状态只有一份**：`Services/TavernRuntime.cs`（进程、PID、端口、启动时间、日志）。
控制台页面只负责画，仪表盘的服务徽标、地址、运行时长、PID 也全部读它——
以前每个页面各自模拟一套，切换页面就自相矛盾。

- **启动顺序**：定环境来源 → 查 Node.js、Git 并逐行输出它们的版本 → 校验实例
  （`server.js`、`node_modules`）→ 读配置端口 → 查端口占用 → 组命令 → 起进程 → 轮询端口就绪。
- **环境来源不跨来源回退**：`RuntimeProbe.LocateNode/LocateGit(RuntimeSource)`——
  内置只看启动器 `bin/`（历史版本是 `lib/`），系统只看 PATH。选了内置却拿系统的 node，
  用户以为在用一个自包含的便携环境，实际并没有。无参版本（安装器用）才做「内置优先、再 PATH」。
- **Git 缺失只警告不拦截**：酒馆本体不依赖 Git，装扩展才用；缺了照样启动，但要把后果写清楚。
- **启动参数照旧版 `core/tavern_process.rs`**：`node server.js`；全局数据模式补
  `--configPath <配置> --dataRoot <目录>`；桌面模式补 `--browserLaunchEnabled false`
  （浏览器由启动器自己开）；有代理时补 `--requestProxyEnabled/Url/Bypass` 并注入
  `HTTP(S)_PROXY`。代理来自自定义设置，系统模式读 WinINET 的 `ProxyEnable/ProxyServer`。
- **PATH 必须前置 node 与 git 目录**：酒馆的子进程（npm、扩展安装脚本）靠它找工具。
- **状态通知一律转投 UI 线程**（`Raise()` 内部走 `Post`）。启动流程在线程池上跑，
  直接 `Invoke` 会跨线程改控件抛 COMException，而且抛在事件里没人接得住，
  表现成「状态一直停在启动中、PID 永远是 —」。
- **就绪靠连端口判断**，不靠日志里那句 listening：用户换端口、换日志格式都不该影响判定。
- **停止先礼后兵**：`taskkill /T` 不带 `/F`，taskkill 报失败（控制台程序没有窗口，几乎必然）
  或 3 秒内没退出就升级 `/F`。别空等 6 秒——那段时间界面上只会显示「停止中」。
- **退出启动器要收子进程**（`MainWindow.OnClosed` → `TavernRuntime.Shutdown()`，按
  `stop_tavern_on_window_close`）：运行时活在静态状态里，不收就是孤儿进程一直占着端口。
  用同步杀进程树，窗口一关事件循环就没了，异步收尾跑不完。
- **日志**：stdout/stderr 逐行收、去 ANSI 色码、上限 2000 行，存在服务层——
  切页面回来还能看到历史。空日志区会先放一行「控制台就绪」，否则像是输出没接上。
- **自动跟随别用「离底部多远」判断**：酒馆刷屏时内容一直在长，会把自己一路判成
  「已暂停跟随」。记下自己滚到的位置（`_followTarget`），明显低于它才是用户往上翻了。
- **白名单只认 IP / CIDR**：`localhost` 会被 SillyTavern 判为 `Invalid IP` 直接忽略，
  而浏览器打开 localhost 常走 IPv6 回环，缺 `::1` 就会「服务起来了、页面被挡住」。
  `GlobalTavernConfig.NormalizeWhitelist()` 在起服务前把主机名换成 `::1` 并补齐回环地址，
  改动会在日志里说一句；默认配置也直接写 `127.0.0.1` + `::1`。
- **设备访问弹窗的地址来自网卡**（`NetworkInterface`，取已连接网卡的全局单播地址），
  别再写死示例 IP；二维码占位已去掉——扫不出东西的码比没有更糟。
- **地址卡给的是完整 URL + 复制 / 打开**：框里直接是 `http://127.0.0.1:11451/` 这种
  能粘进地址栏的地址（以前只放 IP，用户还得自己补协议和端口），旁边两个按钮——
  复制（同时把按钮文案改成「已复制」）与打开（`UseShellExecute` 走系统默认浏览器，
  不是设置里选的那个）。本机模式的弹窗只放一张卡，宽度收到 520。
- **每次启动先清日志**（`StartAsync` → `ResetLogs`）：清空后留一行
  `新的启动 · HH:mm:ss`。两次启动的输出接在一起，出问题时根本分不清哪一行是这次的。
  清表要经 `Post` 走到 UI 线程再触发 `Cleared`（页面重画列表）——重启流程在后台线程推进，
  直接清表就是跨线程改控件，会抛异常，表现成「点了重启停在已停止，什么也没发生」。
- **重启要等「停止中」结束**（`WaitSettledAsync`）：停止的收尾是投到 UI 线程的，
  后台线程抢在它前面调 `StartAsync`，会被「正在启停」的守卫直接挡回去。
- **网络胶囊说的是「能被谁访问」，跟着启动模式走**：普通模式 → 「本机」+ 本机访问弹窗
  （只列回环地址）；服务器模式才按服务范围显示「局域网 / 互联网」；桌面模式整颗换成
  「打开酒馆」（页面在 WebView2 里，地址对它没有意义）。拿 `config.yaml` 的 `listen`
  直接当显示依据，会让普通模式的用户看到一个用不上的局域网入口。
- **设备访问弹窗只有一份实现**（`Views/TavernAccessDialog.cs`）：控制台与仪表盘服务器模式共用
  `ShowAsync(XamlRoot, theme)`，访问范围判定也在里面（`CurrentScope()`）。两边各画一套时，
  改了一边另一边就会走偏。
- **弹窗里必须有二维码**（局域网 / 互联网）：手机是这套功能的主要使用者，让用户手抄 IP 不现实。
  QR 用 `QRCoder` 的模块矩阵画成**一块尺寸精确的 `Canvas` + 同行合并的 `Rectangle`**，不生成位图。
  **不要用 `Path` / `GeometryGroup` 画码**：`Path` 自己量 GeometryGroup 时量出来的比实际几何小，
  码面会在白框里偏移并被裁掉一截（表现就是「二维码没居中」，踩过）；`Stretch.Fill` 只会把
  码面拉满、吃掉静区。模块边长取整数 DIP（`Math.Floor(132/dim)`），非整数会糊成灰边。
  白框 = 6 DIP 内边距 + 码面自身 4 模块静区；白底黑码写死，不吃主题色。
  本机模式（127.0.0.1）不画码——手机连不上回环地址，画了只会误导。
- **互联网模式要公网 IP**（`Services/PublicIp.cs`）：`https://api-ipv4.ip.sb/ip` 与
  `https://api-ipv6.ip.sb/ip` 分别请求、各自 5 秒超时、失败互不影响（家用宽带多数只有 v4，
  硬等 v6 只会卡住弹窗）；结果里的内网 / 回环 / 链路本地地址一律丢弃（运营商 NAT 有时回内网地址）。
  成功缓存 5 分钟、全失败只压 30 秒。弹窗**先显示再填充**（`ShowAsync` 拿到 operation 后
  `_ = FillPublicAsync(...)`），别让人对着空窗等接口。只有一个都取不到时，才退回显示内网地址并说明。
- **弹窗布局**：卡片统一 `CardWidth = 500` 且 `HorizontalAlignment=Center`，卡片内左侧二维码方框
  （码面 ≤132 DIP + 6 内边距）、右侧地址 + 复制/打开，几张卡叠起来左右边界才对得齐；
  提示文字同样 500 宽居中。
- **弹窗必须自带「关闭」按钮**：`BuildContentHost` 里画一颗右对齐的 `AccentActionButtonStyle`
  按钮（`dialog.Hide()`）。不要依赖 ContentDialog 自带的按钮区——只有一颗按钮时它会被拉成
  整行宽的横条，跟卡片宽度对不上；更不能像上一版那样把底栏整个丢掉，触摸屏上等于关不掉。
- **继承来的 `NODE_OPTIONS` 要修正**（`NodeEnvironment`）：`--import` / `--loader` 的
  模块说明符只认 `file:` / `data:` / `node:` 协议，传 Windows 路径（`C:\…`）时 Node 把盘符
  当协议名，进程立刻以退出码 1 退出（`ERR_UNSUPPORTED_ESM_URL_SCHEME`，旧版本让用户卡在这）。
  启动前把裸路径改写成 `file://` URL 并记一行日志；真报出这个错时补一句成因说明，
  别让人以为是酒馆代码坏了。

## 调用命令行（终端选择 / 窗口策略）

启动器**绝大多数命令直接起 exe**（git、node、pm2），只有少数场合需要起 shell 跑脚本。
凡是需要 shell 的地方，一律走 `Services/ShellRunner.cs`，不要在别处 `new ProcessStartInfo("…sh")`。

### 两条硬规则

1. **每个命令准备两份脚本**：`ShellRunner.Script(pwshScript, cmdScript)` 要求同时给
   PowerShell 版与 cmd 版。**不存在「一份脚本两种 shell 通用」**——`Get-ChildItem` / `dir`、
   `Remove-Item -Recurse` / `rmdir /s`、引号与转义规则全不一样，凑一份的结果是总有一边炸。
2. **cmd 是兜底，不是选项**：设置里选 PowerShell 但本机跑不了时，自动降级到 cmd 并记日志，
   绝不让用户对着「命令无法执行」发呆。

### shell 是怎么选出来的

三档分开选，设置页用**带图标与说明的富下拉**（真实软件图标 + 名称 + 版本/安装状态），
不写「PowerShell 自动挑」这种含糊选项。

图标**不用字体字形、也不预生成图片**：`TerminalOption.IconSource` 由
`ShellFile` / `StorageFile.GetThumbnailAsync` 按 exe 路径向系统要，拿到的是资源管理器、
快捷方式「更改图标」看到的同一份资源——换了新版本终端，图标自动跟着变。
取图是异步的（不挡打开设置），拿到后回 UI 线程赋值；取不到就退回字形兜底，不留空位。
**别再往仓库里塞提取好的 png/ico**：一旦预生成，终端升级后界面就还是旧图标。

| 设置 `Terminal` | 实际顺序 |
|---|---|
| `Pwsh`（装了 7 时的默认） | `pwsh.exe`（7+，含 Program Files 固定位置）→ 5.1 → `cmd.exe` |
| `WindowsPowerShell` | `System32\WindowsPowerShell\v1.0\powershell.exe`（5.1）→ pwsh → `cmd.exe` |
| `Cmd` | `%ComSpec%` 或 `System32\cmd.exe`，不再自作主张换成 PowerShell |

- **默认值按可用性定**（`LauncherSettings.DefaultTerminal`）：装了 7 就选 7，没有就用自带的 5.1，
  再没有才 cmd。用户显式选过就尊重选择，不再自动改。
- 下拉里**不可用的那档也列出来**并标注「本机未安装」：用户能看清为什么当前是另一档；
  选中后行说明会写「所选不可用，已改用 X」。
- **Win10 兼容不是可选项**：Win10 默认没有 pwsh 7，只有 5.1。脚本本身也不要只用 7 的语法
  （`??`、三元 `a ? b : c`、`-Parallel`、`Get-Content -AsByteStream` 这些在 5.1 上不存在）。
- 解析结果启动时打一行 `shell.host=…`：设置改了没生效，先看这行。
- `ShellRunner.PowerShellFile(.ps1)` 只用于「必须用 PowerShell 跑」的脚本（如覆盖安装）：
  pwsh → 5.1 → **没有就明确抛错**（cmd 跑不了 .ps1，硬跑只会给一句看不懂的报错）。

### 窗口策略（默认全隐藏）

`ShellRunner.ApplyWindow(startInfo)` 是唯一的窗口开关，受设置 `[dev] show_command_windows`
（设置 → 开发调试 → 调用命令行时显示窗口，**默认关**）控制：

- 关：`CreateNoWindow=true` + `WindowStyle=Hidden`，用户看不到任何黑框。
- 开：`CreateNoWindow=false` + `WindowStyle=Normal`，每条命令弹出窗口，用来排查
  「命令到底跑没跑、卡在哪一步」。

**新增任何子进程都要调它**（`Process.Start` 之前）。已接入：`GitCommand.CreateBase`、
`TavernMirrors`、`TavernGitConfig`、`RuntimeProbe`、`Pm2Service`、`Pm2Installer`、
`NetworkProbe`、`PortProbe`、`LauncherUpdateService`。

另：git 进程还要额外禁用交互式凭据（`GitCommand.CreateBase` 已统一做）——
`-c credential.helper=`、`GIT_TERMINAL_PROMPT=0`、`GIT_ASKPASS=""`、`GCM_INTERACTIVE=Never`。
不这么做时，加速中转偶发的 401 会让 git 去拉起凭据管理器，那类进程**会自己开控制台**，
父进程设了 `CreateNoWindow` 也拦不住，表现就是「命令行窗口一闪而过」。

### 设置项

| 键 | 默认 | 说明 |
|---|---|---|
| `[console] terminal` | 按可用性（`pwsh` / `winps` / `cmd`） | 三档：pwsh 7 / 系统自带 5.1 / cmd |
| `[dev] show_command_windows` | `false` | 排错开关，打开后所有外部命令可见 |

两项都在「设置 → 恢复默认」范围内（`LauncherSettings.ResetCore`），新增时别忘了加。

## 桌面模式（内嵌 WebView2）

启动方式选「桌面模式」时，酒馆启动成功后由启动器开一个装着 WebView2 的独立窗口，
不再交给系统浏览器。实现全在 `Services/DesktopWindow.cs`。

- **不要照搬旧版的自建 Win32 消息循环**：Rust 版之所以手写 `CreateWindowExW`，是因为 winit
  的事件循环一个进程只能建一次；WinUI 3 的 `Window` 本来就是自己的窗口，直接
  `new Window { Content = WebView2 }` 即可。
- **用户数据目录必须可写**：默认会落到 exe 旁边，装在 Program Files 下时那是只读目录，
  窗口会一直白着。用 `%LocalAppData%\AstraBrew Launcher\WebView2`。
  WebView2 的 C#/WinRT 投影只有 `CreateAsync()` 与 `CreateWithOptionsAsync(folder, userData, options)`，
  **没有** 2/3 参数版的 `CreateAsync`（写了会 CS1501）。
- **生命周期**：`MarkRunning` 里按模式开门（普通模式不开——酒馆自己会拉浏览器，开两次就是两个页面）；
  `FinishStopped` / 进程异常退出 / 主窗口关闭都会收掉它。
- **用户自己关窗看 `LauncherSettings.StopTavernOnWindowClose`**：开着 → `TavernRuntime.StopAsync()`
  （窗口关了就等于本次用完，不留占端口的后台进程），关着 → 酒馆继续跑，全局消息给「重新打开」，
  走 `DesktopWindow.Open` 重建。这个开关同时管启动器主窗口的关闭——两处都读同一个值，
  不要再出现「只挂在主窗口关闭上、关桌面窗口却不停」的半截实现（踩过）。
- **只有一个窗口**：`Open` 已有窗口时只切地址 + `Activate`；「打开酒馆」按钮和访问弹窗的
  「打开」都走 `OpenTavern`（桌面模式开窗、其余模式仍用浏览器，WebView2 初始化失败时回退浏览器）。
- **窗口被关掉要有地方找回来**：`DesktopWindow.Changed` 在开窗 / 关窗时触发（UI 线程），
  仪表盘的「打开酒馆」说明跟着在「窗口已打开 · 点击唤到前台」与「窗口已关闭 · 点击重新打开」
  之间切换；**服务在跑时**主卡就多一颗 `HeroOpenButton`（不再只限桌面模式）——排在
  「重启服务」「停止」右侧，两者之间一条 `OpenDivider` 竖线（20×1，`DividerStrokeColorDefaultBrush`）。
  **文案统一是「访问酒馆」**，三种模式的差别只用图标区分：普通模式 `\uE774`（地球 / 浏览器）、
  桌面模式 `\uE7F4`（显示器 / 内嵌窗口）、服务器模式 `\uE968`（设备 / 地址弹窗）——
  和「默认启动方式」选择器里那三颗图标是同一套，用户不用重新学。行为不变：
  浏览器 / 开窗口 / 弹地址弹窗。服务停下时按钮与竖线一起收起。
  **竖线的可见性跟按钮同一个布尔值**：按钮收起时线也得收起，否则启停两颗按钮右边会剩一根孤线。
  控制台那颗运行态胶囊在桌面模式下也变成**「打开酒馆」**（普通 / 服务器模式仍是本机 / 局域网 / 互联网）。
  **不要**把重开入口只放在关窗时那条全局消息上——消息一滑走就再没有入口了。
- **「访问酒馆」在三种模式里是三件事**：普通模式交给浏览器（`BrowserLauncher`，按设置的浏览器）、
  桌面模式开 / 唤回内嵌窗口、服务器模式弹设备访问弹窗（地址比在本机再开一页有用）。
  按钮文案三处统一为「访问酒馆」（主卡 `HeroOpenButton`、快捷操作 `Qa1`、控制台运行态胶囊），
  靠图标区分模式；分支只有 `DashboardPage.OpenTavern_Click` 与 `ConsolePage.NetworkButton_Click`。
  改文案时三处一起改，别又出现「打开酒馆 / 访问地址 / 打开酒馆」各说各话。
- **记住酒馆窗口的位置**（`startup.remember_tavern_window`，默认开）：关窗时把 `AppWindow`
  的 `Position`/`Size`（物理像素）写进 `LauncherSettings.TavernWindowRect` → `settings.toml`
  的 `[tavern_window]`，开窗时由 `PlaceWindow` 还原。三条硬规则：
  A. 存的时候要在窗口销毁之前（`Close()` 里先 `SaveBounds` 再清引用；用户点叉走的
  `OnWindowClosed` 也存一次），最小化的 `-32000` 哨兵坐标要跳过；
  B. 还原时必须过 `ClampToWorkArea`——用户可能拔了副屏或改了分辨率，坐标一律夹到最近那块屏的
  工作区里，尺寸按工作区收窄，保证标题栏可达；
  C. 开关关掉时既不存也不读（关掉后开窗回到居中 1600×900），但**不清已存的坐标**——
  用户临时关一下再打开，上次的位置还在。
  这一项只在「默认启动方式 = 桌面模式」时显示（`DesktopRows`），普通模式没有宿主窗口。
- **窗口图标必须给 .ico**：`AppWindow.SetIcon` 收下 `Sillytavern.png` 的路径时**不抛异常**，
  但窗口拿到的是一张空白图标（标题栏变成系统默认的页面图标）——这点很坑，实测过。
  现在的做法：`Assets\Sillytavern.ico` 由同目录的 `Sillytavern.png` 生成（16/24/32/48/64/128/256 七档），
  `ApplyIcon` 按 `Sillytavern.ico` → `app.ico` 的顺序取第一个存在的。换掉 PNG 后要重新生成 ico：
  在 `Assets` 目录下跑 `python -c "from PIL import Image; ..."`（sizes 给 16~256 七档），
  或直接把生成的 ico 覆盖进去。
- **WebView 内存上限**（`desktop.webview_memory_mb`，默认 2048）：Chromium 没有「整体内存上限」
  这种开关，实际能约束的是 V8 堆，所以走 `CoreWebView2EnvironmentOptions.AdditionalBrowserArguments`
  传 `--js-flags=--max-old-space-size=<MB>`（渲染进程命令行里能直接验证到）。取值夹在
  `LauncherSettings.MinWebViewMemoryMb`（1024）与 `MaxWebViewMemoryMb`（`SystemMemory.MaxLimitMb`：
  物理内存减去「20% 或 2 GB 取大者」，向下取整到整 GB）。**环境是每次开窗新建的**，
  所以改完必须重开窗口才生效——设置页那句「改完下次打开窗口生效」不能删。
- **下载与导出**：`DownloadStarting` 统一改到设置的导出目录、同名加 `_1` 后缀；
  页面里 `a[download]` 指向 blob / 大 data URL 的情况，由注入脚本经 IPC 频道 `fileDownloader`
  把 base64 交给原生层落盘（超过 64 MB 直接提示，不走 base64）。
- **文件选择兜底**：注入脚本在 `change` 后按 accept 检查扩展名，选错类型时给出中文说明，
  避免「选了文件但页面毫无反应」。
- **窗口**：1600×900 居中（小屏按工作区收窄）、图标用 `Assets\Sillytavern.ico`（酒馆自己的 ST 标志，
  取不到才退回 `app.ico`）、标题跟随页面 `DocumentTitle`；导航失败自动重试一次，
  仍失败给可点击的「重新加载」；浏览器进程退出也提示重开，而不是停在白屏。

## 快捷操作区

宽屏是 2 行 3 列、窄屏是 3 行 2 列，**两种状态都要给 `RowSpacing`**（10）。
宽屏的 VisualState 里曾把 `QuickGrid.RowSpacing` 设成 0，视觉上两排按钮直接贴在一起；
行距为 0 只适合只有一行的情况（比如同组的 `MetricsGrid`）。

## 仪表盘（真实数据）

仪表盘上**没有样例数字**：每一格都来自真实来源，切换页面 / 改设置 / 启停服务后都跟着变。

| 位置 | 来源 |
|---|---|
| 状态、PID、运行时长、启动耗时 | `TavernRuntime.State`（`StartedAt` / `StartupSeconds`） |
| 内存、CPU | `TavernMetricsService.SampleProcess()` 读子进程（CPU 要两次采样，第一秒显示「—」） |
| 今日访问 | 酒馆自己写的 `<dataRoot>/access.log`（按本地日期数行）；日志没开就显示「—」并提示原因 |
| 已装扩展 | 内置 = `<实例>/public/scripts/extensions/*/manifest.json`；第三方 = `third-party` + `<dataRoot>/extensions` + `default-user/extensions`，按目录名去重 |
| 角色卡 | `<dataRoot>/default-user/characters` 的**顶层** png——同名目录里是表情差分，递归数会把一个角色数成二十几张 |
| 磁盘占用 | 安装目录 + 数据目录的总字节（后台遍历，20 秒缓存，刷新按钮强制重算） |

**联动规则**（这是本轮的重点，改之前先读）：

- **端口只有一份**：`TavernRuntime.CurrentPort`。运行中取实际监听的端口，停下就回读
  `config.yaml`——只看快照里的 `Port` 会让「改成 8080 后仪表盘还显示 11451」。
- **配置写盘后要通知**：`GlobalTavernConfig.Saved` 在每次原子写之后触发（保存 / 导入 / 恢复默认 /
  首次获取），仪表盘据此重读端口与访问地址。订阅方可能不在 UI 线程，自己转投。
- **启动模式只有一个状态**：`TavernSettings.Mode` 是 `LauncherSettings.StartMode` 的视图
  （两个枚举顺序一致，直接按序号换算），存 `settings.toml`。设置页的「默认启动方式」也是三项，
  在任一页改，仪表盘、酒馆配置页、启动器实际行为同时变——以前这里是两份状态，
  设置里选桌面模式、仪表盘还显示普通模式、启动时按第三份来。
- **浏览器与服务范围属于酒馆配置**：改了要 `GlobalTavernConfig.PatchScalar(...)` 写回
  `config.yaml`（`browserLaunch.browser` / `listen` / `listenAddress.ipv4`），启动时
  `TavernSettings` 再从文件读回来。官方默认值是 `browser: default`（跟随系统），
  界面用「三个 chip 都不选中」表示它，别把 `default` 静默改成 `chrome`。
- **环境来源 / 数据存放只读展示**：`RuntimeEnvText` 显示内置/系统环境与 Node 版本，
  `DataModeText` 显示数据存放策略，点开 Tooltip 给路径。要改请去设置页。
- **主按钮随状态变**：没在跑是「启动服务」，跑起来才是「重启服务」；「停止」只在运行时出现。
  停止状态点「重启」什么都不会发生，那是以前的问题。

**快捷操作是真的会做事**：「打开酒馆」按启动模式分流——普通模式走 `BrowserLauncher.Open`
（按 App Paths 找 chrome/edge/firefox，找不到退回系统默认浏览器）、桌面模式开或唤回内嵌窗口
（说明文字读 `DesktopWindow.IsOpen`）、服务器模式弹设备访问弹窗；数据目录开资源管理器；
导入角色卡把选中的 PNG/JSON 复制进 `characters`（同名加 `(2)` 后缀），复制完刷新指标。
地址一律取自 `NetworkInfo.LocalAddresses()` + 实际端口，别再写示例 IP。

### config.yaml 写入的三个坑（都踩过）

1. **多行文本框必须按 `\r` 与 `\n` 一起切**（`SplitLines`）。WinUI 的回车可能只留 `\r`，
   只按 `\n` 切会把整段当一条，写出来是 `- 'localhost\ncdn…'` 这种跨行标量，酒馆直接解析失败。
2. **`YamlConfig.Format` 先把换行压成空格**。这个模块按行改，值里带换行必然产出坏 YAML；
   宁可压平也不能写坏配置。
3. **加载期间不许置脏**（`MarkDirty` 在 `_loading` 时直接返回）。否则「只是打开配置页看一眼」
   也会在离开时触发整份保存，把 `browser: default` 改成 `chrome`、把数组重排——用户没改任何东西。

## 扩展管理（真实环境）

页面上的每个数字都对得上磁盘，没有样例扩展。数据层是 `Services/TavernExtensions.cs`。

- **落点有五处**，顺序即优先级：`<实例>/public/scripts/extensions/third-party`（安装默认位置）→
  `<实例>/data/default-user/extensions` → `<ResolveUserRoot>/default-user/extensions`（全局数据模式下
  酒馆真正读的个人扩展目录，旧启动器 GUI 迁移过来的也在这）→ `<ResolveUserRoot>/extensions` → 自带
  `<实例>/public/scripts/extensions`。同一份扩展可能在两处都有，**按目录名去重，先出现的赢**。
  自带目录里只认带 `manifest.json` 的子目录（`assets` 这类纯资源目录不是扩展）；
  第三方目录连没有清单的一起列出来并标「清单损坏」，否则用户没法删掉装坏的残留。
- **作用域**：`TavernExtension.Scope`（`Global` / `User` / `System`）。Global = `ThirdPartyRoot`
  （实例共享）；User = `UserExtensionsRoot` / `<ResolveUserRoot>/default-user/extensions` /
  `<ResolveUserRoot>/extensions`（旧版用户目录）；System = 自带扩展。列表行显示「全局 / 当前用户」胶囊，
  目标卡同时展示两个根目录；`TavernExtensions.MoveScopeAsync` 整目录移动到另一作用域
  （`ScopeRoot` 给目标根，跨盘走复制后删源），同名目录拒绝覆盖；开关状态按目录名存 `disabledExtensions`，
  移动后保持。
- **开关状态只有一处真相**：`<ResolveUserRoot>/default-user/settings.json` 的
  `extension_settings.disabledExtensions`（数组，元素是目录名）。酒馆自己就是这么判的。
- **只改那一个数组**：`SetEnabled` 走 `JsonArrayEditor` 按字符扫描替换，绝不 `JsonNode.Parse` 再整体写回——
  settings.json 有一百多个字段，整体反序列化会改写数字格式、把中文转成 `\uXXXX`，
  一份用户配置为加一个名字被改了样。
- **缩进要从 `\n` 之后开始量**（已踩）：`IndentOf` 一开始写成 `json[lineStart..index]`，
  把行首那个 `\n` 也算进了缩进，写出来是 `[\r\n\n  "x"` 的空行。要写成 `json[(lineStart + 1)..index]`。
- **删除走回收站**（`ShellFile.MoveToRecycleBin`，`SHFileOperation` + `FOF_ALLOWUNDO`），
  `Directory.Delete` 一按就没了。酒馆正在运行时删不掉（文件占用），把失败原因原样提示。
- **检查更新是比 HEAD**：`git rev-parse HEAD` vs `git ls-remote origin HEAD`，只有 `.git` 目录存在
  （clone 来的）才查得动；离线包装的一律跳过，别报「已是最新」骗人。
- **安装不覆盖**：目标目录已存在就加 `-2`、`-3` 后缀另装一份。Git 走
  `git clone --depth 1 --branch <b>`（GitHub 地址按加速开关中转），离线包解压后
  在最多三层里找「直接含 manifest.json」的那一层再搬运。
- **分支列表把远端默认分支排第一**（`ls-remote --symref --heads`）。只按 main/master/字母序排，
  酒馆主仓库（默认 `release`）会把 `copilot/xxx` 顶到第一项，一不留神装错分支。
- **侧栏角标是真的**：`MainWindow.SetExtensionsBadge(pending)`，0 就整颗隐藏。
  以前 XAML 里写死 `Value="3"`，点进去一个都找不到。

### 离线包批量安装

对齐旧版 `pages/extensions.rs` 的 `offline_packages: Vec<…>` 语义：**先整批预检，再逐个安装**。

- `TavernExtensions.InspectOfflinePackages` 只读压缩包目录，不写盘：找最浅的 `manifest.json`
  （最多三层），装出来的目录名＝清单所在目录，清单在根上时用压缩包文件名。
  「同一批里两个包同名」**整组标为无效**——按「重名加后缀」的规则会装成 x 与 x-2，
  用户分不清哪个才是要的，必须让他自己删掉重复的。
- 有任何一个包无效就**整批不动**，弹窗里逐个标红并给出原因，右侧 ✕ 可以移除单个包后重试。
  半批装完再回滚比直接拦住更难收拾。
- `InstallFromZipBatchAsync` 逐个安装、单个失败不影响其余包（与旧版「遇错整批中止」不同：
  批量安装最怕「第三个坏了，前两个白装」）。进度按整批换算百分比，日志里带
  `▶ 文件名 → 目录`，失败逐条列在末尾。
- 文件名选择用 `PickMultipleFilesAsync`，路径去重后整批重检；每次重选＝替换整批。

### 一键启用 / 停用

- 页面右上「全部停用 / 全部启用」按当前状态决定方向（有开着的就整体停用），
  只作用于第三方扩展——自带扩展不受启动器控制。
- 走 `TavernExtensions.SetEnabledMany`：**一次算好目标集合、一次落盘**。
  逐个调 `SetEnabled` 会把整份 settings.json 重写 N 次，中途失败还会留下半套状态。
- 行里的 `Enabled` 是加载时抄下来的副本，批量改完必须同步回 `ExtensionRow`，
  否则开关与「已启用 x/y」会停在旧状态（这个坑真踩过）。
- 按钮在有数据前保持 Collapsed：XAML 里的默认文字会是一个错误的方向（写着「全部停用」
  而实际全都停用）。

## 资源管理（真实环境）

- `LibraryLoadContext` 固定用户目录和语言，对象身份即加载代次。静态资源变化由 `LibraryWatcher` 在通知页面之前使服务缓存失效，离页也能生效。页面取消只取消自身等待，旧任务不得更新索引、监听或当前视图。
- 聊天文件不做逐次监听；静态文件变动可沿用同目录、同语言且不足一分钟的聊天列表，只有真正读过聊天才更新时间。目录重绑、换根、换语言、手动刷新不得复用。启停结束由主窗口通知服务作废聊天，离页也有效。资源页与工作台之间按完整路径恢复选择。
- `LibraryCache` 独占扫描取消权，切换代次才取消扫描。`library.scan` / `library.scanStatic` / `library.chats` 分别记录全量、复用聊天的静态扫描和聊天读取，取消的样本另记 `.cancelled`，不能混算。
- `ResourcesPage.Loading.cs` 管理快照生命周期；`ConsolePage.Logs.cs` 用虚拟化列表和有界批次显示服务保留的 2,000 行；`DashboardPage.Metrics.cs` 管理统计刷新；设置搜索见 `SettingsPage.Search.cs`。

数据层是 `Services/TavernLibrary.cs`，只读磁盘；导入 / 删除由页面调用 `ImportAsync` 与 `ShellFile`。

| 分类 | 目录 | 解析方式 |
|---|---|---|
| 角色卡 | `<userRoot>/characters/*.png`、`*.json` | PNG 块链里的 `tEXt`/`zTXt` 找 `ccv3`（v3）或 `chara`（v2 兼容），base64 → JSON；`IHDR` 取像素尺寸。JSON 卡直接按 `chara_card_v2/v3` 读 |
| 世界书 | `<userRoot>/worlds/*.json` | `entries` 可能是对象字典也可能是数组，两种都认；`disable` = 停用 |
| 对话 | `<userRoot>/chats/<角色>/*.jsonl` | 逐行一个 JSON，`is_user` / `mes` / `send_date`；只留最后 8 条做预览，条数全量数 |
| 预设 | `<userRoot>/OpenAI Settings/*.json` | `prompt_order` 决定每条提示词的启停；按最近修改排序 |

- **`userRoot` 要用 `TavernRuntime.ResolveUserRoot()`**，不是 `ResolveDataRoot()`：
  后者在实例模式下返回的是代码目录，而酒馆没传 `--dataRoot` 时用的是 `<代码目录>/data`。
  另外全局数据目录可能刚切过去、只有空壳，方法里带「没有 `default-user` 就回退另一处」的兜底，
  否则资源页会突然一片空白，看起来像数据被删了。仪表盘的指标也改用同一个方法。
- **预设管理只认 `OpenAI Settings`**：扫描、监听、打开目录、导入共用 `LibraryFiles.PresetDirectory`，
  目录缺失时显示空列表，不回退到其他 `* Settings`。按文件所在目录筛选，不按模型或 `chat_completion_source` 筛选。
- **缩略图按解码宽度取**（`BitmapImage.DecodePixelWidth`，列表 96 / 详情 264）。
  直接绑原图，二十张 3 MB 的卡会把页面拖住好几秒。
- **导入不覆盖**：同名文件加 `(2)` 后缀；预设统一进 `OpenAI Settings`，别让用户猜该放哪一家。
- **删除走回收站**，与扩展一致。

### 导入前的结构检查

参考旧版 `core/library` 的 `validate_character` / `validate_world_book` / `validate_preset`，
但**刻意放松**——那套逐字段校验类型（每个数字、每个布尔），拦得住「类型写错的卡」，
也拦得住一堆酒馆自己都能读的老文件。这里只判断「这是不是这一类资源」（`Services/ResourceValidator.cs`）：

- **角色卡**：PNG 必须真有 `chara`/`ccv3` 文本块（普通 PNG 会被拦下），JSON 必须能解析；
  `spec`/`spec_version` 只认 v1/v2/v3，别的版本明确说认不出；`name` 不能为空。
  版本判定：`spec` 含 v3 或 `spec_version` 以 3 开头 ⇒ v3；v2 同理；没有 spec 时
  **`ccv3` 块 ⇒ v3**（不少 v3 卡的块里是平铺 JSON，没有 spec 外壳），有 `data` ⇒ v2，否则 v1。
- **世界书**：有 `entries`（对象或数组）且非空，至少一条 `content` 非空。
- **预设**：有 `prompts` 数组，或含常见生成参数（`temperature` / `openai_max_context` /
  `chat_completion_source` / `genamt` …）——老预设本来就没有 `prompts`。
- 不查字段类型、不查 extensions、不查字节大小（只设 64 MB 上限拦巨型文件）。
- **单个文件不合格只跳过它**，同批其它文件照常导入；结果用 `ImportReport` 返回，
  有失败才弹「导入结果」窗口逐条列原因（全成功走全局消息，不打扰）。
  复制仍然「同名加后缀」，不会覆盖用户已有的资源。

## 工作台（真实环境）

从「资源管理」右侧点「打开工作台」进入，编辑的是磁盘上那份文件本身。数据层是
`Services/WorkbenchDocument.cs`，表单与写回在 `Views/WorkbenchPage.xaml.cs`。

- **类型在打开时锁死**：`WorkbenchPage.PendingKind` + `PendingPath` 由资源页写入，页面里
  没有切换入口（原来的三段 RadioButton 已删）。角色卡 → 角色卡工作台，预设 → 预设工作台，
  世界书 → 世界书工作台；对话记录没有工作台（按钮本身不显示）。
  角色卡里的「打开世界书工作台」链接也一并删了——那同样是一次跨类型跳转。
- **PNG 角色卡改写的是文本块，不是整份文件**：保留 IHDR/IDAT 等全部块与像素数据，
  只替换 `chara` / `ccv3` 两个 `tEXt` 块的 base64 文本并重算 CRC。两种块各自的形状
  （v1 平铺 / v2-v3 带 `spec`+`data`）分别沿用，不能把一个的形状套给另一个。
- **JSON 定点改键**：世界书与预设的字段远多于界面露出来的那几个（`insertion_order`、
  `use_regex`、`prompt_order`…）。整体重建会把这些抹掉，所以只覆盖表单里有的键。
- **序列化必须走 `Utf8JsonWriter`**：本项目关了反射式序列化，
  `JsonNode.ToJsonString(options)` 会抛「must specify a TypeInfoResolver setting」。
- **TextBox 要 `UpdateSourceTrigger=PropertyChanged`**：默认的 LostFocus 会让「输入即保存」
  推迟到鼠标点到别处，防抖 700ms 等于白设。
- **没有改动就不写盘**（`_dirty`）。打开看一眼再关掉，文件的字节与修改时间都该原样。
- **预设的 `prompt_order` 是顺序的唯一真相**：保存时按原 order 更新 enabled，
  删掉的提示词从 order 里去掉，新加的接在末尾；**原本不在 order 里的提示词不能顺手加进去**
  （酒馆根本不会注入它，加进去等于替用户改了预设）。
- **标记类提示词**（`marker: true`：chatHistory / worldInfoBefore / dialogueExamples…）在文件里
  没有 `content`/`role`，保存时不要补这两个字段，补了就是脏数据。
- **世界书的 `entries` 形状要沿用**：可能是 `{uid: {...}}` 字典也可能是数组，保存时按原形状写回，
  字典的键不能重新生成。另外世界书用 `disable`（true = 停用），角色卡内嵌条目用 `enabled`，
  两者语义相反，写错会让所有条目开关翻转。
- **换卡面是「换图不换卡」**：取新 PNG 的块表、丢掉它自带的 `chara`/`ccv3`、
  接上这张卡自己的文本块，再整体写回。直接覆盖原图会让角色设定全部丢失。
  JSON 卡没有卡面，按钮是禁用的。
- **离开页面要补一次保存**：防抖计时器不会在页面卸载后继续跑，`OnNavigatedFrom` 与
  「完成 / 返回」都会调 `CommitSave()`。

### 打开速度（实测，改之前先看这张表）

工作台的打开耗时几乎全在**首帧布局**上，不是读文件：`WorkbenchDocument.Open` 只要 10 ms 上下，
剩下的都是 XAML 在量控件。长文本输入框尤其贵（一张卡 40–90 ms），列表项一多就成倍放大。

| 场景 | 优化前 | 现在 |
|---|---|---|
| 预设 171 条提示词 | 420 ms | **44 ms** |
| 世界书 6 条 | 535 ms | **83 ms** |
| 世界书 120 条 | 1104 ms | **94 ms** |
| 角色卡（简介 3009 字） | 183 ms | 183 ms（本就要显示四个编辑器） |

做法（改列表时别退回去）：

- **列表项里不要放长文本 TextBox**。预设卡片改成「名称 + 角色 + 正文预览（4 行截断）+
  笔形按钮」，正文在弹窗里改；世界书条目改成可折叠——收起时只有序号、标题、正文预览、
  关键词数、开关，点开才铺编辑区（一张展开卡约 90 ms，所以默认全收起）。
- **世界书编辑条目展开独占整行**：仅 `EntryList` 开启 `ColumnGrid.ExpandEntryRows`，短行平分可用宽度，保留原顺序和多条展开状态；预设与内嵌只读列表保持原布局。
- **列表分页**：预设一页 6 条、世界书一页 6 条。120 条的书写如果全铺，光是收起状态也要 1.1 秒。
- **页码条不要「每页一个按钮」**：171 条 = 29 个按钮 = 380 ms。页数 > 6 时收成
  「x / y」一个按钮，点开才填充固定六行的可滚动 `ListView`。世界书与预设共用正文滚动区外的底栏，
  仅鼠标悬停在页码与箭头区域时滚轮翻页，弹出列表内滚轮只浏览页码。
- **首帧只画框架**：预设的卡片列表改到 `Loaded` 之后才铺，先显示「正在准备提示词…」。
- 计时办法：临时在构造函数与 `Loaded` 里打 `Stopwatch` 段（init / load / paint / toLoaded），
  定位到具体是哪一段慢，别凭感觉改。

### 长文本编辑区（角色卡简介 / 性格 / 场景 / 开场白）

- **卡片高度写死 252**，不是 `MinHeight`。工作台整页在 ScrollViewer 里，高度约束是无限的，
  一旦只给 `MinHeight`，3000 字的简介会把输入框一路撑高、把整页拉成一条竖线——
  现在内容只在框内滚动，四块对齐、页面高度稳定。
- 真要仔细改就点表头的放大按钮（`ExpandText_Click`）：弹窗里给 420 高的大框 + 实时字数，
  关掉才写回模型（边打字边写回会让防抖保存每 700ms 触发一次）。
- **`TextBox.Text` 必须在挂进可视树之后（Loaded）再赋值**：构造时直接 `new TextBox { Text = 多行 }`，
  文末第一个换行之后的内容会被丢掉（实测 3009 字的简介只剩 369 字）。
  这条对所有「代码里临时造的多行 TextBox」都适用。
- 卡里的正文常是 CRLF：喂进框之前统一成 LF，保存时按原风格还原，避免「只是打开看一眼」
  就把整段换行改掉。

## 代理（系统代理状态）

读取系统代理只有一处：`Services/SystemProxy.cs`。设置页的「系统代理状态」行、
`TavernRuntime` 起酒馆时注入的 `--requestProxyUrl`，读的都是它。

- **「跟随系统」必须把 Windows 的真实状态摆出来**：这四个字本身不传递信息——
  系统那边很可能压根没开代理，用户却以为流量已经走了代理。所以选中「系统代理」时
  多出一行：绿色「已开启」+ 实际地址，或灰色「未开启」+ 「选这一项等于直连」。
- **三种开启形态要分开**：手动代理（`ProxyEnable=1` + `ProxyServer`）、PAC 脚本
  （`AutoConfigURL`，即使 `ProxyEnable=0` 也生效）、自动检测（`AutoDetect=1`，WPAD）。
  只有三者都不成立才是未开启；PAC 与 WPAD 拿不到固定地址，要说清楚而不是留空白。
- **`ProxyServer` 的四种写法都要归一**：`host:port`、`http://host:port`、
  `http=…;https=…`、`socks=…`。给 node / git 用时只认 http(s)，所以优先挑 http 段；
  socks 段要补 `socks5://`，否则会被当成 http 代理连。
- 这一行只在「系统代理」被选中、且不是小白版时出现（小白版整组收起）；
  旁边给「刷新」（重新读注册表）与「去设置」（`ms-settings:network-proxy`）。
- **每次 `RefreshDerived` 都重读**：用户在 Windows 设置里改了代理，回到启动器就该看到新状态。

## GitHub 连通性测试

数据层是 `Services/GithubConnectivity.cs`，弹窗在 `Views/SettingsPage.xaml.cs`
（`ShowGithubTestAsync` / `ProbeGithubAsync`）。

- **每个数字都是这次请求实测的**。以前是四条写死的延迟（412/268/0/168），
  换了代理、断了网，点「重新测试」照样一片绿——那种「测试」比没有更糟。
- **四项**：官网 `https://github.com`、API `…/repos/SillyTavern/SillyTavern/releases`、
  Raw `…/refs/heads/release/default/config.yaml`、**克隆仓库**（真把仓库完整拉一份到临时目录）。
- **出口按「代理 × 加速」四种组合决定**（`ResolveProxyPlan`）：
  都没开 → 不走代理、不拼前缀；只开代理 → 走代理；只开加速 → **不走代理**、API/Raw/克隆
  拼 `GithubAccel.Prefix`；两个都开 → 既走代理也拼前缀。
  代理是**显式**配到 `HttpClientHandler` 上的（`UseProxy = false` 就是真不走），
  不能靠系统默认——「只开加速」时测出来的绿必须是中转给的，否则用户关掉代理就装不上。
- **官网不拼前缀**：中转对 HTML 页面只会 301 回 github.com（实测），
  拼上去等于多绕一跳还看不出真实结果。`GithubProbe.Accelerable` 就是干这个的。
- **克隆怎么测**：与「从哪下载最快」用**同一套参数**（`GitCommand.CreateSpeedTestClone`：
  `--depth 1 --single-branch --no-tags --progress`），真把约 100 MB 的文件传下来，
  结果写「24.4 秒」而不是毫秒。以前用 `--filter=blob:none --no-checkout` 只取元数据：
  一两秒就绿，可安装时下的是完整仓库——测的根本不是同一件事（中转常见「元数据秒回、拉文件很慢」）。
- **必须隔离 git 配置**（`isolateGlobalConfig: true`）：加速开关会把 `insteadOf` 注入给 git 进程，
  不隔离的话「直连」会被 git 自己改写成加速地址，那一行的绿是错的那条线给的。
- **进度要报出来**：`GitProgressParser`（`Services/GitProgress.cs`，与测速共用一份正则）解析 stderr 的
  `Receiving objects: 45% …, 1.2 MiB/s`，折算成 0~100 后经 `IProgress<GithubCloneProgress>`
  交给界面写成文字进度。没有进度时界面只有一个「探测中…」，用户看不出它到底在传东西还是卡死了。
- **加速开着仍走「加速 → 直连」两条**（与 HTTP 三条同规矩）：中转自己也会 403，只试一条等于白丢一条线路。
  结果带上线路与出口（「24.4 秒 · 加速 · 走代理」），代理开没开一眼可见。
- 克隆有**硬超时，超了就是不可用**（不是「通了只是慢」）：
  - 单条线路 `CloneRouteTimeout = 45 秒`：约 100 MB 要在 45 秒内下完，等于 ≥2.3 MB/s；
  - 整个探测 `CloneBudget = 90 秒`，加速 → 直连两条线路**共用**这份预算，
    剩余不足 `MinCloneWindow = 8 秒` 就不再开下一条；
  - 到点 `GitCommand.Kill` 并返回「超时（45 秒没拉完，通道太慢）」，`MergeAttempts` 照常拼接两条线路的原因。
  - 为什么必须这么狠：装酒馆下载的就是同一份仓库，测出来「慢慢能拉完」的通道，安装时同样让人等到放弃。
- `finally` 里删目录（只读文件先归位，删不掉重试 8 次）；开测前 `TempDir.ClearStale("gh-connect", 2 小时)`
  收掉上次强关的残留。同时设 `GIT_TERMINAL_PROMPT=0` / `GIT_ASKPASS=echo` / `GIT_LFS_SKIP_SMUDGE=1`，
  别让凭据框或 LFS 把测试挂住；代理通过 `-c http.proxy= -c https.proxy=` 传（git 不认 PAC）。
- **克隆的进度是文字，跟引导「从哪下载最快」一模一样**：拉取中那一行右侧写
  「下载 45% · 10.56 MiB/s」（`ApplyCloneProgress`：阶段 + 百分比 + 网速），
  测完换成「5.5 秒 · 直连 · 走代理」，失败写 git 的原话。
  - 曾经做过「环形进度 + 悬浮胶囊」：环是自绘 Ellipse + `StrokeDashArray`，胶囊是 Border + 尖角。
    视觉上没问题，但胶囊是 `Canvas` 里的绝对定位元素，一旦行右对齐就贴着弹窗边缘，
    文字稍长就被弹窗裁掉（截图里就剩「下载 8% · 直连 · 走代」）。**回归简单文本**：
    右对齐的 TextBlock 永远在内容区内，长度再长也只会截断加省略号，不会跑出去。
  - 想再上图形化进度，先解决「浮层要不要参与布局」：`Canvas` 溢出在 ContentDialog 里会被裁，
    要么让它占位（撑开行宽），要么换成 `Popup` 并自己算边界。
- **弹窗里的 Esc 提示要关掉**：`CreateShell` 给 `ContentDialog` 补了 Esc 快捷键，
  默认会在弹窗中间飘一个「Esc」小方块（正好压在进度行旁边，用户以为是自己长出来的）。
  设 `dialog.KeyboardAcceleratorPlacementMode = Hidden`，快捷键仍然生效，提示不再显示。

- 延迟 = 从发请求到拿到响应头。只读到响应头就断开（`ResponseHeadersRead` + `Range: 0-2048`）。
- 弹窗顶部写出「当前出口」（`DescribeExit`），免得用户猜到底走了哪条。
- 网络异常要翻成人话（`DescribeHttpError`）：`The SSL connection could not be established…`
  对用户毫无意义，界面写「TLS 握手失败（域名可能被阻断）」。
- 「最快」只统计三条 HTTP：克隆要建仓库、要握手，混进去比会失真；克隆单独在汇总里说一句
  （「克隆通道正常（24.4 秒）」），也**不写** `GithubTestResult`。
- 测试并发跑（`Task.WhenAll`），HTTP 超时 10 秒、克隆单线路 45 秒 / 总预算 90 秒；串行四条能让人等到关弹窗。
  克隆本身在线程池里跑（`Task.Run` + 轮询进程状态），不占 UI 线程。

## 首次引导（5 步）

`Views/OnboardingView.xaml` 是外壳（840×500 卡片 + 左侧 208 宽竖向时间轴 + 底部按钮），
每步的内容是 `Views/Onboarding/OnboardingStepN*.xaml` 里的独立面板，
统一实现 `Views/Onboarding/IOnboardingStep.cs`（`CanContinue` / `IsBusy` / `BlockingReason` /
`EnterAsync` / `Leave` / `Reset` + `StateChanged` 事件）。

- **左轨是时间轴，不是列表**：`OnboardingRailItem` 一节固定 71 高（圆点 24 + 标题 13/18 + 副标 11/15），
  连线画在条目内部的第二行（`Line` 2×47，从圆点底一路连到下一节圆点顶），五节叠起来才是一条不断的线。
  **连线必须显式给 Width/Height**：`Shape` 的 `MeasureOverride` 只按几何包围盒算，竖线的包围盒宽度是 0，
  靠 `Stretch` 撑开就画不出来（踩过）。跳过态用虚线 + 空心圆，`Skipped` 只在 `Finish(Skipped)` 时下发。
- **文案规范**：主文案 ≤14 汉字、说明 ≤22 汉字；`8.8.8.8`、`403`、`浅克隆`、`bin\`、`.migrate-*`
  这类技术细节一律下沉到灰字或 (i)，不占主句；路径单独一行灰字（`SetMeta`），必须是展开后的真实路径。
- **不要动这几个哨兵字符串**：`RuntimeSetup` 产出 `"完成"` / `"准备中…"`，`InstallTaskDialog` 拿它们判行胶囊；
  `MirrorBenchmark` 的 `"已取消"` 也用同一套比较。改文案只改显示侧，比较基准保持原样。
- **第 3 步必须一屏装下**：两张卡（`MinHeight=168`、`Padding=14,10`、组件行 22 高）+ 两个按钮；
  再加一行说明就会把按钮挤出可视区（踩过，包选择那行已删）。卡头留 26 右边距给 `OptionCardStyle` 的选中角标。
- **页脚「先跳过」唯一**：第 2 步限流卡里的按钮叫「跳过这项」，别再出现两颗同名按钮——
  自动化和用户都会点错。
- **外壳只做三件事**：切面板、按当前面板算页脚（`NextButton.IsEnabled = CanContinue && !IsBusy`）、
  切步骤时取消上一步的 CTS（`Leave()`）。面板改了状态必须发 `StateChanged`，否则按钮会停在旧状态。
- **完成标记仍是 `OnboardingState`**（`%LOCALAPPDATA%\AstraBrew Launcher\onboarding.state`），
  只在 `Finish()` 里写一次；「跳过引导」全程保留，两步都走同一个出口。
- **入口只有首启动**（`MainWindow` 里 `!OnboardingState.IsCompleted` 时进引导页）。设置页原来那栏
  「首次引导」（重放按钮 + 引导状态文件路径）已整组删除，别再往回加。

### 第 1 步 · 数据迁移（`Services/OnboardingMigration.cs`）

- 两条来源都先**预演**（`PlanGui` / `PlanLegacy` 纯读），用户看到清单并确认后才动磁盘。
- GUI 迁移：按候选列表自动找 `%AppData%\SillyTavern Launcher GUI\data\st_data`、`%AppData%\com.sillytavern-launcher-gui\data\st_data`、`%AppData%\sillytavern-launcher\data\st_data`（多个存在取 config.yaml 最新），都没找到再让用户手选 config.yaml；
  整目录复制到 `GlobalTavernConfig.GlobalDataRoot`，**同名覆盖**——覆盖前把旧文件移进
  `.migrate-backup-<ts>`，逐文件写 journal，失败逆序回滚。成功后自动把 `data_location` 设为 Global
  （数据搬到了全局目录，还留在「跟随实例」等于白搬）。
- 旧版迁移：旧根就是 `AppPaths.RoamingRoot`，只按**目录内容**识别组件
  （`node.exe`→nodejs、`cmd/git.exe`→mingit、`caddy.exe`→caddy、`node_modules/pm2`→pm2），
  `lib\` → `bin\`、`data\sillytavern\data\*` 抬升一层；**不认识的目录原样保留**，
  `config.json` 不解析。目标已存在就把旧目录移进 `.migrate-old-<ts>`，绝不覆盖。
- **本地实例的数据位置**：引导第 4 步启用本地实例时，若实例自带 `config.yaml` 且全局还没有配置，自动把 `data_location` 设为 `instance`，沿用实例自己的配置与数据；`local_instances.json` 的 `active_path` 记住选中的实例，重启后自动恢复（目录缺失时回落内置）。
- **生效配置跟随数据位置**：`GlobalTavernConfig.ActivePath` 在全局模式是 `<数据根>\data\sillytavern\config.yaml`，实例模式是实例目录下的 `config.yaml`；`HasGlobalConfig / ReadGlobal / SaveGlobal / FetchAsync / ResetAsync / PatchScalar / ApplyWhitelist` 都走生效配置，配置页、白名单、仪表盘浏览器设置因此对两种模式都一致。`GlobalPath / GlobalDataRoot` 仍指全局那份（迁移目标等用）。
- 引导第 4 步本地模式的「自动找一找」按钮文案由 `Scan_Changed` / `Reset` 初始化；`Mode_Checked` 切到本地时会主动刷新一次，否则按钮为空不可见。
- 旧版内置 Node 是 v24、当前规范 v22：`CheckLegacyNodeAsync` 主版本不等即提示重装，
  `ReinstallNodeAsync` 先把旧目录改名保住，装失败自动还原。

### 第 2 步 · 网络检查（`Services/NetworkProbe.cs` / `MirrorBenchmark.cs`）

- 顺序：PING 8.8.8.8 → HTTPS www.baidu.com → GitHub API + Raw（并发）→ 四条镜像测速。
  「没网」和「DNS 坏了」要分开报，否则后面测 GitHub 只会给出一堆看不懂的错。
- **API 403 是限流不是断网**：判据是 `GithubProbeResult.Status == 403`（不要解析错误文案）。
  **API 或 Raw 任意一条 403 都要弹卡片**——以前只看 API，Raw 那行写着「HTTP 403」却没出口。
- **一条探测要试两条线路**（`ResolveUrls` / `MergeAttempts`）：加速开着时先 `gh-proxy.org` 再直连。
  中转侧自己也会被限流（实测 403），只试一条就下结论，会出现「开了加速反而 403、设置里却能通」的假故障。
  两条都 403 才是真限流（`Route = null`、`Error = 两条线路都返回 403`）；一条 403 一条别的错就报 403 那条。
  成功时 `Route` 写进那一行的状态（`568 ms · 直连`），加速开着却回落直连用户看得见。
- **403 卡片按「谁被限流」给动作**（`RateLimitFix`）：直连 403 → 「开加速再试」；加速 403 → 「关加速再试」；
  两条都 403 → 「再查一次」。加速明明开着却叫用户「开加速」是最招人烦的提示，别写死。
- **点「开加速再试」要立刻作废旧的那一轮**（`AbortRun` + `BeginRun` + `_runId`）：
  卡片是在测速开始**之前**弹出来的，用户很可能在四条线正拉仓库时点它。以前 `RunAsync` 只管起、
  不管停，旧的那一轮拿着旧 token 继续按**旧出口**拉到几十秒后，界面上的进度还在爬，
  用户看到的就是「点了开启加速，还在没加速的环境里测」。现在的规矩：
  - 每次 `RunAsync` 都 `BeginRun()`：取消并换掉 `_runCts`、`_runId++`，新 token 从 `_cts` 链接；
  - 点击瞬间先 `AbortRun()`（同步全局 git 要起子进程，这一两秒里旧轮次还在拉）；
  - 每个 `await` 之后 `if (runId != _runId) return;`，被取代的那轮不许写界面、不许动 `_busy`；
  - 测速的 `IProgress` 回调也认轮次（`Progress<T>` 会排队进 UI 线程，旧回调可能后到）；
  - `StartMirrorsAsync` 开跑前 `ResetMirrorRows()`，把上一轮的「下载 45% · 6 MiB/s」清回「等着」。
- **测速要真拉仓库**（`GitCommand.CreateSpeedTestClone`）：`--depth 1 --single-branch --progress`，
  四条通道各拉一次完整工作区（约 100 MB）到临时目录，谁先拉完用谁。
  **不能用 `CreateClone`**（那是元数据克隆：`--filter=blob:none --no-checkout`，一两秒就「成功」）——
  拿它测速，四条线永远秒回，名次与真实安装速度毫无关系。
- **拉取中要显示进度**：`--progress` 让 git 把 `Receiving objects / Resolving deltas / Updating files`
  写进 stderr，`MirrorBenchmark` 解析后折算成 0~100（下载 3~85、整理 85~95、写入 95~99），
  按整数百分比节流后经 `IProgress<MirrorProgress>` 发给界面（`下载 45% · 6.3 MB/s`）。
  必须 `BeginErrorReadLine` 读流，且 stdout 也要读掉，否则管道写满会把 git 卡死。
- **第一条拉完就定胜负**：胜者出现后再等 6 秒（`GraceAfterFirstWin`），其余直接取消并显示
  「没等它拉完」——为一条死线路挂满 90 秒超时没有意义。单条超时 90 秒。
- **代理开着时 GitHub 拆成两条**（`BuildChannels`）：`GitHub 直连 · 不走代理` / `· 走代理`、
  `GitHub 加速 · 不走代理` / `· 走代理`，共六条；代理没开就只有四条、名字也不带后缀。
  镜像（Gitee / GitCode）**永远直连**——中转方不认镜像站，套代理只会更慢。
  「不走代理」的克隆要显式 `-c http.proxy= -c https.proxy=` 并清 `HTTP_PROXY` 等环境变量，
  只靠「不给 -c」拦不住 git 从环境里捡代理。
- **选中即对齐设置**（`ApplyAsync`），**但只对 GitHub 线路**：
  - GitHub 加速线 → 开加速并同步 `insteadOf`；GitHub 直连线 → 关掉加速
    （否则 git 会把直连地址改写成加速地址，最快等于白测）；标着「不走代理」→ 代理设为「不使用代理」；
  - **Gitee / GitCode 镜像胜出时只换 `download_channel`，加速与代理一个都不碰**。
    镜像本来不走 GitHub，而加速开关管的是 Raw / API / 安装包那些直链；
    以前「镜像更快」顺手把加速关了，用户刚为 Raw 打开的加速转头就被关掉，
    到第 3 步装工具时又连不上 GitHub（实际踩到过）。
- 应用被强关时会留下没删干净的克隆目录：`TempDir.ClearStale("mirror-test", 2 小时)` 在每轮开测前收一次。
- **单条失败不上原文，重试一次**：`CloneOnce` 返回 `Probe(结果, 失败类型, 原始输出)`，
  `Settle` 只把原始输出写 `RuntimeLog`（`bm.fail` / `bm.retry`），界面上只给一句话：
  `Bm.Err.Broken`（数据不完整）/ `Bm.Err.Unreachable`（连不上）/ `Bm.Err.Clone`（拉取失败）。
  以前直接把 stderr 最后一行返回，界面上出现过 `fetch-pack: invalid index-pack output`
  ——用户以为启动器坏了。**超时与取消不重试**（超时是这条线真的慢，再挂 90 秒没意义）；
  重试那次常常失败得更早、连原因都吐不出来（`detail` 只剩 `exit code 128`），
  这时沿用第一次的分类，别把「连不上」降级成「拉取失败」。
  单条没测通**不是错误**，界面用警告色（`SystemFillColorCautionBrush`）而不是红色。
- **单位是秒**：`MirrorBenchmark.DescribeElapsed` 把毫秒折成「13.8 秒」；界面不要再出现 `ms`。
  克隆耗时也**不写** `GithubTestResult`（那是 HTTP 延迟，混进去会让设置页显示「最佳 13800 ms」）。
- **必须隔离 `GIT_CONFIG_GLOBAL`（指向空文件）**：加速开关会往 `~/.gitconfig` 写 `insteadOf`，
  不隔离的话「GitHub 直连」会被 git 自己改写，四条通道实际只剩三条。
- 继续判据：ping ✔ && dns ✔ && (api ✔ || 已跳过 403) && raw ✔ && 至少一条镜像可用。
- **设置页的连通性弹窗同理**（`ShowGithubTestAsync` / `ProbeGithubAsync`）：每一轮自带
  `CancellationTokenSource`，「重新测试」或**出口（加速 / 代理）被改动**都会先取消旧的一轮再重跑，
  顶部那行「当前出口」一并刷新；被取消的那轮结果不写进界面（`token.IsCancellationRequested` 守卫），
  `Progress<GithubCloneProgress>` 同样先看 token 再写「下载 45%」。
- **Raw 不通时也要给出口**：403 走「限流卡片」（`ShowRateLimit`），**非 403 的失败**（TLS 握手失败、
  域名解析失败、连接重置）走 `ShowBlocked` —— 同一张卡片，文案写实际原因：
  - 加速没开 → 「GitHub 文件地址连不上：TLS 握手失败（域名可能被阻断）。打开加速换条线路就能继续。」
    + 按钮「开加速再试」（一键开加速 + 重测）；
  - 加速已经开着还连不上 → 不再劝「开加速」，改成提示检查代理 + 按钮「再查一次」。
  以前只有 403 才弹卡片，于是 Raw 那行红着「TLS 握手失败」，用户既不知道该开加速，也没地方点。
- 卡片出现时**测速照跑**（不 return）：用户能顺便看到哪条镜像快；`_busy` 在测速结束后显式复位。

### 第 3 步 · 运行环境（`Services/RuntimeSetup.cs`）

- 两侧（内置 / 系统）各出一张卡片，组件状态来自 `RuntimeProbe`；每行都有 (i) 说明「用途 / 缺失后果」。
- **不再让人选包**：以前有「基础包 / 完整包」两个胶囊，可引导阶段用户根本无从判断该选哪个；
  少装 Git 的话，下一步测速直接跑不起来。现在**恒装完整包**（Node → Git → Caddy → PM2），
  按钮文案固定「补全环境」，全齐了变「已经装齐了」并禁用。
- **两侧都跑不起来时默认选内置**（`AutoSelectSide`）：内置是启动器能自己装好的那一侧。
  以前这里给 `null`，两张红卡都不选中，用户只能自己猜该点哪边。
- **页脚按钮会变成「补全」**：`IOnboardingStep` 有两个默认成员（`WantsPrimaryAction` /
  `PrimaryActionAsync`），只有这一步覆写。内置侧没到 `BasicReady` 时，
  `OnboardingView.UpdateFooter` 把「下一步」换成「补全」并且**可点**，`Next_Click` 走
  `PrimaryActionAsync()` 就地开装（不进下一步）；装完 `CanContinue` 变真，按钮自己变回「下一步」。
  其余三步不覆写，行为不变。
- 自动选中「能跑的那一侧」并写 `LauncherSettings.Runtime`（全局只有一套运行环境，
  引导里选的和仪表盘显示必须同源）。
- **切换环境不弹安装窗**：`Side_Checked` 只刷新卡片与按钮。用户可能只是想看看这边缺什么，
  自动弹窗会像「已经动手装了」。
- **安装窗顶部写清补全范围**：`InstallTaskDialog.ShowAsync(..., note: L.Get("Setup.S3.Note.Full"))`，
  文案是「Node.js → Git → Caddy → PM2，按顺序安装，中途可以取消」，否则一套四行会显得莫名其妙。
- 内置侧走 `InstallTaskDialog`：`ContentDialog.Closing` 里取消关闭（倒计时阶段与安装结束后放行），
  3 秒倒计时自动开始，行内进度 + 总进度按权重合成，串行安装（PM2 依赖 Node）。
  系统侧**不代装**（要 UAC / msi 交互）：`InstallButton` 在系统侧直接 `Collapsed`，旁边一颗
  `SystemHelpButton`「缺什么？」用 `GhostButtonStyle` 进说明窗。
  **按钮状态要在 `RefreshAsync` 的 finally 里再算一次**——探测期间 `_busy = true`，那时算出来的永远是禁用（踩过）。
- 装完必须 `ProbeAsync(force: true)` 重探，卡片版本号只能来自磁盘。
- 取消安装后弹窗会停在「已取消安装。」等用户点「关闭」，此时 `_busy` 仍是 true、页脚是灰的——这是正常时序，
  关掉弹窗后 `InstallAsync` 才继续走到重探。别把这个状态当成卡死。

**PM2 的装法与共享**（`Services/Pm2Installer.cs`）：

- npm 包，不走 zip 那套，`npm install -g pm2@6.0.5 --prefix %AppData%\AstraBrew Launcher\bin\pm2`：
  包落在 `bin\pm2\node_modules\pm2`，命令 shim 落在 `bin\pm2\pm2.cmd`。
- **内置与系统共用同一份**：安装位置写死成 `InstallRoot`，不看用的是哪套 Node.js；
  `RuntimeProbe.ProbeSystemAsync` 也把这条路径放进候选，因此切到「系统环境」时 PM2 仍显示同一个版本
  （以前会显示「未安装」）。
- **`PM2_HOME` 也统一**：`Pm2Installer.HomePath` = `%AppData%\AstraBrew Launcher\pm2`，
  任何要跑 pm2 的子进程先过 `Pm2Installer.ApplyEnvironment(startInfo)`（注入 PM2_HOME + 把安装目录塞进 PATH），
  否则内置、系统各起一份 daemon，`pm2 ls` 看到的是两套进程。
- `IsInstalled` 要求 **package.json 与 `pm2.cmd` 都在**：早期「非全局装」只有包没有命令，
  只认 package.json 会把它当成已装、永远不会补 shim。
- 设置页 PM2 行**常显入口**（`ApplyDependency(..., alwaysInstall: true)`），未装写「安装」、已装写「重装」——
  从旧的非全局安装升级到全局安装只能靠重装。

**安装弹窗的收尾**（`InstallDialogAsync` / 模拟弹窗 / `InstallTaskDialog` 三处一致）：

- 成功 → **3 秒后自动收起**（`DispatcherQueue.CreateTimer`，一次性）：结论能看清，又不用再点一次「关闭」。
  失败 / 取消**不自动关**——那时的报错、日志路径比「关得快」重要。
- 关闭后（`dialog.Closed`）再 `RefreshEnvironmentAsync(force: true)` 探一次：
  弹窗里那份是安装当口的快照，卡片上的版本号必须以磁盘为准。引导侧由
  `OnboardingStep3Runtime` 在 `ShowAsync` 之后自己 `RefreshAsync(force: true)`，效果一样。
- 手动关闭、点「重试」都会先 `autoClose.Stop()`，避免对着已经消失的弹窗再 `Hide()`。
- **PM2 的安装弹窗没有进度条**：`InstallJob.HasProgress = false` —— npm 只吐日志、不给百分比，
  挂一条永远停在 0% 的进度条比没有更像卡死。无进度模式下：
  - 右上角换成 `ProgressRing`（一直转），细进度条与百分比文字都收起；
  - 标题固定「正在安装 PM2…」不随日志跳，npm 的当前动作写进下面一行小字（`Clip` 截到 110 字）；
  - 完成 / 失败 / 取消时环停下并收起，也不写「100%」。
  Git / Node.js / Caddy 仍走真实百分比（`HasProgress` 默认 true）。

**Caddy 的装法**（`Services/CaddyInstaller.cs`）：

- 官方 Release 的 zip，`caddy_{Version}_windows_{arch}.zip`，解压到 `bin\caddy`；
  版本只写 `Version` 一处，`ReleaseUrl` 由它拼出来。
- **按系统架构选包**：`BuildArch` 看 `RuntimeInformation.OSArchitecture` 而不是进程架构——
  启动器可能以 x64 跑在 ARM64 上（系统模拟），那时候照样该装 arm64 的原生 exe。
  Caddy 只发 windows-amd64 / windows-arm64，没有 x86，所以非 ARM64 一律 amd64。
- 下载源 `GithubAccel.ExpandSources`：**加速优先、直连兜底**（开关关着就只有直连）；
  `ComponentInstaller` 逐个源尝试，失败换下一个，全挂了才报错。
- 设置页同样常显入口（安装 / 重装）：换版本、换架构都靠重装。

### 第 4 步 · 添加实例（`Services/OnboardingInstances.cs`）

- 本地：`InstanceScan` 扫描（可取消、实时出行）或手选 `package.json`；缺依赖就地补装再启用。
- 内置：`TavernReleases` 取最新稳定版 + 当前通道 + 镜像可用性 → `TavernInstaller.InstallAsync`，
  装完 `ReloadBuiltin()` 再 `Use()`（版本以磁盘为准），缺依赖时有「补装依赖」。
- 任一实例启用后「完成」才可点；`TavernInstaller` 有 `IsRunning` 闸门，避免与版本页同时安装。

### 第 5 步 · 酒馆配置（`Views/Onboarding/OnboardingStep5Config.xaml`）

实例装完不等于能跑：没有 `config.yaml` 酒馆起不来（端口、模型、扩展全从它读），所以单独一步判定。

- **只看「在不在」，不在这里编辑**：端口/模型那套表单在「酒馆配置」页，引导里塞精简版只会让人
  以为两处设置不一样。已存在就显示路径 + 端口，然后「完成」。
- **没有配置时页脚主按钮变成「创建」**：靠 `IOnboardingStep.WantsPrimaryAction`，
  点击走 `PrimaryActionAsync` → `GlobalTavernConfig.FetchAsync`（镜像 → 加速 → 直连）。
  成功后 `Refresh()` 立刻反映「已找到」，按钮自动变回「完成」——不用用户再找一遍。
- 按钮文案不能写死：`WantsPrimaryAction` 的默认文案是「补全环境」（环境那一步用的），
  这里用 `PrimaryActionLabelKey` / `PrimaryActionTipKey` 覆写成「创建」与对应提示。
- 失败不清空已有文件（`FetchAsync` 只在成功时写盘），提示留在状态卡里让用户重试。

## 路径显示

界面上出现的路径一律是展开后的真实路径，不要直接显示 `%AppData%`、`%Temp%`、`%LOCALAPPDATA%`
这类环境变量——用户没法把变量粘进资源管理器。

- 取值统一走 `Services/AppPaths.cs`（`RoamingRoot` / `LocalRoot` / `TempRoot`），
  或用 `Environment.GetFolderPath(...)`、`AppPaths.Expand(...)` 把变量换成实际目录；
- 覆盖范围：页面文本、ToolTip、反馈条（InfoBar）、控制台日志、对话框、复制到剪贴板的文本；
- 宽度不够时用 `TextTrimming="CharacterEllipsis"` 截断 + ToolTip 给完整路径，
  **不要**反过来把真实路径折叠成 `%APPDATA%\…` 来省宽度；
- 变量形式只允许出现在存储值（配置文件里记的默认目录）与注释 / 文档示意中，
  这类值读出后必须先 `Expand` 再交给界面。

> 反例（已修）：仪表盘「打开数据目录」曾直接弹 `%AppData%\AstraBrew Launcher\data`；
> 设置页曾把 `C:\Users\…\AppData\Roaming\…` 折叠成 `%APPDATA%\…` 显示。

## 目录结构

%AppData%/AstraBrew Launcher/   ← 根目录 (root)
├── .sillytavern-staging/       ← 换版暂存目录，安装过程中才存在
├── .sillytavern-old/          ← 被替换下来的旧版本，删除失败时才会残留
├── data/                       ← 软件数据目录
│   ├── default/                ← 默认数据子目录
│   │   └── sillytavern/        ← 酒馆默认数据子目录
│   │       ├── config.yaml     ← 全局统一酒馆配置文件
│   │       └── settings.json   ← 全局统一酒馆WebUI配置文件
│   ├── sillytavern/            ← 酒馆数据子目录
│   │   └── data/               ← 默认全局酒馆数据目录
│   │       ├── config.yaml     ← 全局统一酒馆配置文件
│   │       └── default-user/  ← 全局统一酒馆默认用户目录
│   │           └── settings.json ← 全局模式酒馆WebUI设置
│   └── local_instances.json
├── logs/                    ← 软件日志目录
│   ├── <task>-<时间戳>.log   ← 安装日志（一个任务一份，只增不删）
│   └── runtime/             ← 运行日志（按天滚动，受清理策略约束）
│       ├── launcher-YYYYMMDD.log
│       └── tavern-YYYYMMDD.log
├── sillytavern/             ← 内置酒馆路径
├── bin/                    ← 内置环境目录 (内置 NodeJS、MinGit 等)
│   ├── nodejs/             ← 内置 NodeJS 目录
│   ├── git/                ← 内置 Git/MinGit 目录
│   ├── pm2/                ← 内置 PM2 目录
│   └── caddy/              ← 内置 Caddy 目录
└── settings.toml              ← 启动器配置文件

%Temp%/astrabrew-launcher/          ← 根目录·临时目录 (temp)
├── caches/                         ← 缓存目录，存放API数据缓存等 (caches)
│   └── sillytavern-releases.json   ← 内置实例的版本列表缓存
└── <组件安装包>.zip                 ← 下载中的安装包，落位/失败后即删