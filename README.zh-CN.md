# Lunar Cookie 账号切换器

![Release](https://img.shields.io/github/v/release/naczo5/lunar-cookies?style=flat-square&label=release)
![Downloads](https://img.shields.io/github/downloads/naczo5/lunar-cookies/total?style=flat-square&label=downloads)
![License](https://img.shields.io/github/license/naczo5/lunar-cookies?style=flat-square&label=license)

[English](README.md) | 简体中文

一个便携式 WinUI 3 账号切换器，适用于多种 Minecraft Java 客户端。支持离线
档案、档案列表、可选的 Microsoft 浏览器登录、Localts 刷新令牌（`M.C…`）、
Minecraft 访问令牌（JWT）以及 Netscape 或 cookie 请求头格式的 Microsoft 会话
cookie。

## 展示

[![Lunar Cookies 账号选择界面](docs/showcase.png)](https://youtu.be/t8smWCKkc6M)

观看 [Lunar Cookies 展示视频](https://youtu.be/t8smWCKkc6M)。

## 客户端兼容性

注入的辅助模块通过运行时结构校验来定位 Minecraft 单例以及会话/用户对象，
已知名称仅用作快速路径。

- Minecraft 1.8.9 支持 Forge、Lunar Client 和 OneClient（使用 Calamus Gen 2
  映射的 Ornithe）。
- Minecraft 1.21.x 使用 Fabric/intermediary 映射，包括 OneClient 和 Lunar + Fabric。
- Minecraft 26.1 至 26.4.1 的原版和 Fabric 客户端（包括 OneClient 和 Lunar +
  Fabric）使用官方的五参数 `User` 构造函数。

使用 [OneClient](https://github.com/Polyfrost/OneLauncher) 时，请启动游戏并等待
主菜单或 PolyPlus 大厅加载完毕。请只打开一个 Minecraft 实例。切换与恢复账号
仅影响正在运行的游戏，启动器账号保持不变。外观与账号管理器集成仅适用于 Lunar。

有关支持的输入格式、存储差异和已知限制，请参阅
[与 Account Switcher 模组的对比（英文）](docs/account-compatibility.md)。

辅助模块在写入前会校验会话结构。PolyPlus 在大厅渲染临时世界时，辅助模块会在
两帧之间通过游戏线程重新检查玩家和世界状态。如果仍在游戏世界中或检查失败，
则会阻止切换。

## 界面

- **Accounts（账号）** 以三列卡片网格显示已保存的账号，支持按名称/UUID/来源
  搜索以及多选（Ctrl / Shift / **Select all**）。选择一张卡片可使用底部工具栏切换
  账号或恢复 Minecraft 启动时使用的账号，多选后可经确认批量删除已保存的凭据。
- **Account Settings（账号设置）** 提供所选账号的皮肤更换器与昵称修改功能。
  可上传自定义 PNG 皮肤（经典 Classic 或纤细 Slim 模型）或重置为默认皮肤，并通过
  Mojang 官方 API 更新游戏内名称（或为离线/盗版账号进行本地更名与 UUID 重新推导）。
- **Servers（服务器）** 列出已保存的 Minecraft 服务器以及一个直连输入框。
  加入服务器时使用 Minecraft 自带的连接界面。可以对已保存的服务器发起 ping
  请求，获取延迟、玩家数量和 MOTD。
- **Providers（服务商）** 是统一的账号服务商中心，支持 **Localts Store** 与
  **RaveAlts**（并为后续服务商预留位置）。支持服务商 API 密钥、余额/积分、
  实时库存、购买、订单同步、发放账号导入、复制到剪贴板、购买记录、账号数据
  查询以及 Localts 替换请求。
- 账号文件可以拖放到窗口的任意位置。多个文件会按顺序依次认证，请求之间保持
  间隔。
- 临时的 Microsoft/Xbox/Minecraft 故障会通过退避重试，并支持 `Retry-After`。
  批量结果会指出每个失败的文件名和安全 HTTP 状态码，不会记录 cookie、令牌或
  响应正文。
- **Injection（注入）** 包含桥接连接控制、当前 Minecraft 会话详情、进程检测和
  诊断日志。
- **Settings（设置）** 控制最小化到托盘的行为、是否在注入或切换时自动解锁
  外观（默认关闭）、切换器是否在检测到的 Minecraft 进程关闭后自动退出，以及
  是否尝试填充 Lunar Client 的本地账号管理器（默认关闭）。
- 切换账号会在需要时自动注入或重连桥接。当 Minecraft 处于世界内或已连接到服务器
  时，切换和恢复操作会被阻止。
- 界面跟随 Windows 浅色或深色主题，并在各标签页之间保持所选账号与桥接状态的
  同步。

## 构建

前置条件：

- .NET 8 SDK
- 首次还原 Microsoft Windows App SDK 2.3.1 与 MSAL.NET（`Microsoft.Identity.Client`）时需要互联网访问
- 用于 `switcher.dll` 的 MinGW-w64 `g++`
- 用于注入式会话辅助模块的 JDK 8+（`javac`）

构建原生桥接，并发布免安装、自包含的 x64 WinUI 3 应用：

```bat
build_dll.bat
build_exe.bat
```

便携版输出位于 `publish\`。请将 `LunarCookies.exe` 和 `switcher.dll` 一起分发。
WinUI 和 .NET 运行时依赖已捆绑进可执行文件中，并在启动时自动解压，因此无需
单独安装 Windows App SDK 运行时。

构建 Debug 版本：

```bat
build_dll.bat
dotnet run --project LunarCookies -c Debug
```

运行解析器冒烟检查：

```bat
LunarCookies\bin\Debug\net8.0-windows10.0.19041.0\win-x64\LunarCookies.exe --smoke-parser
```

运行合成解析器回归测试套件：

```bat
dotnet run --project LunarCookies.Tests -c Release
```

## 使用方法

1. 启动受支持的 Minecraft 客户端并停留在主菜单。
2. 运行 `LunarCookies.exe`。
3. 在 **Accounts** 中导入档案、添加离线账号或使用可用的 Microsoft 登录功能。
4. 选择一个账号并点击 **Use account**。桥接会在需要时自动连接。
5. 通过 **Servers** 或游戏内的多人游戏菜单加入服务器。
6. 切换或恢复账号前，先断开连接返回主菜单。

**Restore launch account** 会恢复 Minecraft 启动时使用的会话；它并非真正的登出
状态。**Delete** 仅删除已保存的凭据，不会更改 Minecraft 中当前活动的会话。

支持 Netscape 格式的 cookie 导出文件，包括以账号用户名为文件名的文件。cookie
文件名不影响解析。cookie 认证会跟随 Microsoft/Xbox 重定向，同时保留域作用域
的 cookie 和响应 cookie 更新。文件、粘贴文本以及服务商发放的账号也支持 Localts
`M.C…`、`M.…`、`0.…` 刷新令牌、`username:token` / `email:pass:token` 包装、
`Bearer`/`MCToken` 前缀、`{"mcToken":"…"}` JSON 导出以及 Minecraft 访问令牌 JWT。

## Microsoft 登录与档案管理

如果 **Accounts** 中显示 **Sign in with Microsoft**，点击后在系统浏览器中选择账号并完成
验证。返回应用后点击 **Use account**。用户无需填写应用 ID。未包含有效应用 ID 的
版本会隐藏浏览器登录入口。Minecraft 会话以明文保存，过期后需重新登录。

维护者可在构建时设置环境变量 `LUNARCOOKIES_MICROSOFT_CLIENT_ID`，或在 GitHub
Actions 中设置同名仓库变量。使用本应用的公开客户端 ID，桌面重定向 URI 应为
`http://localhost`。切勿填写客户端密钥。

可按用户名、UUID 或来源搜索，按住 Ctrl 或 Shift 多选。**Select all** 只选中当前
搜索结果，批量删除需要确认。切换与编辑时只能选中一个账号，且只能连接一个游戏
进程。**Account Settings** 可查看所选账号当前是否允许改名。

在 **Import** 下选择多个档案文件、文件夹或粘贴档案列表，确认后保存。支持每行一个
离线用户名的 TXT、每行 `name,uuid` 的 CSV、JSON 数组或单对象/`accounts`/`profiles`
包装对象，以及现代 CookieIAS 的 `accounts_v1.do_not_send_to_anyone` 或 `.ias` 文件。也可以直接拖放文件夹。
只导入用户名和 UUID，跳过已有档案，不会复制凭据或改写原文件。Microsoft 档案
需要在浏览器中登录并验证 UUID。不支持浏览器登录的版本会保留档案，但无法切换到该账号。文件夹导入不递归，每批最多 500 个文件、10,000
个档案，每个文件最多 8 MiB。格式错误的文件会被整体跳过。

## 账号服务商（Localts 与 RaveAlts）

打开 **Providers**（也可在 **Accounts → Import → Account providers…** 中进入）
即可连接 Localts Store 或 RaveAlts API。只有当您使用服务商功能时，请求才会发送到
`localts.store` 或 `ravealts.com`。

### Localts Store

- 保存 Localts API 密钥（提供前往 `localts.store/user/settings#api-keys` 的
  **Get API Key** 链接），查看用户名、积分余额以及订单中的可导入账号。
- 浏览商品，显示分类、描述、标签、库存、价格和数量折扣；按数量购买前会弹出
  确认框，显示总积分消耗与当前余额。
- 购买完成后从已打包订单提取账号，可立即导入账号列表，也可稍后在摘要页点击
  **Import Accounts (N)** 导入。
- **Orders & Replacements** 加载分页订单历史，显示订单与替换状态，可导入选中
  订单的已打包账号，也可提交替换请求（问题描述、替换数量、可选问题标签及最多
  10 个 20 MB 以内的证明文件），并打开 Localts 替换页面。
- 支持刷新商品、商店链接以及带订单号的发放失败提示；缺少/无效密钥、缺货和
  限流等 Localts 错误会就地显示。

### RaveAlts

- 无需 API 密钥即可浏览每种账号类型的实时库存；设置密钥后可查看可用积分和
  脱敏密钥状态。
- 可按所选类型购买 1–10 个账号，支持实时预检与自动退款；确认框显示数量、
  类型、账号类型 slug 与余额，发放结果以安全标签显示（绝不显示密码或令牌）
  以及消耗/退款积分。
- 返回 `validating` 的订单会每 3 秒轮询 `/alts/history`（最多 10 次），也可
  手动点击 **Check Validation Status**。退款、部分退款和空发放都会更新状态并
  刷新库存/余额。
- **Purchase History** 浏览最近订单，显示可导入账号数、邮箱数、状态、积分与
  退款；可导入全部可用 cookie/令牌账号、导入选中订单、复制凭据到剪贴板，或
  查看订单邮箱的账号数据。
- **Account Data** 查询已购账号邮箱的 24 小时缓存扩展验证/档案数据；字段会被
  展平并分页（每页 5 条），密码、令牌、cookie、JWT、API 密钥、XSTS 等敏感
  键值会被脱敏，并可复制脱敏后的原始 JSON。
- 支持全部文档化账号格式：`email:pass`（仅展示/复制）、`email:pass:token`、
  cookie/文件以及 raw；发放的 cookie/令牌会逐个导入账号列表并显示结果，
  延迟发放的账号仍可通过 **Import (N)** 导入。

Localts 和 RaveAlts API 密钥存储在 `%AppData%\LunarCookies\settings.json` 中，
在 Windows 上通过当前用户 DPAPI（`dpapi:v1:`）加密保存，但仍请将该文件视为机密。
服务商错误会脱敏原始 API 密钥与凭据，日志和状态信息也不会泄露 cookie 或令牌。

## 离线（Cracked）账号

**Add cracked** 仅凭用户名即可创建离线模式档案——无需 Microsoft 账号、cookie
或令牌：

1. 在 Accounts 标签页点击 **Add cracked**，输入 Minecraft 用户名（3–16 个
   字母、数字和下划线字符；无效名称会被拒绝）。
2. 像其他账号一样选择卡片并点击 **Use account**。桥接会直接替换会话，不触及
   Microsoft 认证。
3. 离线档案会在卡片上标记为 **Cracked**。

应用根据账号类型和 UUID 匹配档案。同名的离线和 Microsoft 账号可以同时保存。

UUID 按 Minecraft 的标准离线约定生成——对 `"OfflinePlayer:" + name` 计算 v3
（MD5）UUID——因此采用相同方式计算 UUID 的离线服务器和插件能够一致地识别该
账号。访问令牌是约定俗成的 `"0"` 占位符；离线服务器从不验证它。

限制：

- 离线会话仅在运行于 `online-mode=false` 的服务器上有效。任何在线服务器或
  Mojang 会话服务都会拒绝它们。
- 如果启用了 **Populate Lunar account manager**，离线条目会被写入 Lunar 的
  `accounts.json`，但 Lunar 期望的是 Microsoft 凭据，可能会在重启时拒绝或
  覆盖它们。
- **Restore launch account** 始终恢复 Minecraft 启动时使用的会话，绝不会是离线
  会话。

默认情况下，最小化窗口会将 Lunar Cookies 移至通知区域；双击其托盘图标即可
恢复。应用也会在先前检测到的 Minecraft 进程关闭后退出。这两种行为都可以在
**Settings** 中禁用。

账号与早期版本保持兼容，存储在 `%AppData%\LunarCookies\accounts.json`。令牌
当前以明文存储，请将该文件视为机密。

偏好设置存储在 `%AppData%\LunarCookies\settings.json`，其中配置的 Localts 与
RaveAlts API 密钥在 Windows 上使用当前用户 DPAPI 加密保存。已保存的服务器存储在
`%AppData%\LunarCookies\servers.json`。

如果启用了 **Populate Lunar account manager**，Lunar Cookies 会使用 Lunar
自身的账号文件字段，将当前 Microsoft 会话写入
`%USERPROFILE%\.lunarclient\settings\game\accounts.json`，并在存在 MSA 刷新
令牌时一并写入。Lunar 在进程启动时读取该文件，因此写入后必须完全关闭并重新
启动客户端。没有刷新令牌的纯 cookie 账号仍可能被忽略。该设置默认关闭。

- 桥接日志：`%TEMP%\lunar_cookies_bridge.log`
- 界面崩溃日志：`%TEMP%\lunar_cookies_ui_crash.log`
- TCP 控制端口：`127.0.0.1:25591`

TCP 握手包含协议版本和目标 PID。这可以防止另一个 Minecraft 实例中已在运行的
桥接接收命令。同一时间只能有一个桥接占用该固定端口；切换账号前请关闭其他已
注入的实例。

本地安全模型和私有漏洞报告说明记录在 [SECURITY.md](SECURITY.md) 中。

## 外观解锁器

Lunar Cookies 包含一个针对 Lunar Client 的内存内外观解锁器：

- **衣柜访问**：直接在 Lunar Client 原生衣柜界面中解锁全部披风、翅膀、表情、
  徽章和外观饰件。
- **内存内修补**：通过原生 JVMTI 桥接在 JVM 内存中动态重定义 Lunar Client 的
  gRPC 桩（`CosmeticService`、`BadgeService`、`EmoteService`、`SprayService`），
  不修改磁盘上的游戏文件。
- **本地持久化**：装扮、已装备的表情、喷漆和徽章会本地保存到
  `%APPDATA%\.minecraft\prometheus\saved\`，并在后续游戏启动时恢复。

**Cosmetics（外观）** 标签页已隐藏。**Settings（设置）** 中仍保留独立的
自动解锁选项，默认关闭。

## 账号设置（皮肤更换与昵称修改）

Lunar Cookies 在 **Account Settings（账号设置）** 标签页中提供账号管理功能：

- **皮肤更换器**：选择并直接向 Mojang 上传自定义 `.png` 皮肤，支持选择模型样式（**Classic** 4px 粗臂或 **Slim** 3px 细臂），或一键重置为默认皮肤。
- **昵称修改**：修改您的 Minecraft 游戏内名称。对于 Microsoft 账号，调用 Mojang 官方 API 更新 IGN（受 Mojang 30 天更名限制约束）；对于离线/盗版账号，立即更新本地配置并重新计算离线 UUID。若修改的账号当前正在 Minecraft 中运行，桥接会自动立即同步刷新当前会话。

## 兼容性设计

- 界面只选择被明确识别的 Minecraft 游戏 JVM；绝不会回退到任意 Java
  应用程序。
- 加载器使用 `LoadLibraryW`，验证 JVM/注入器架构，检查远程写入是否完整，并且
  在超时的加载器线程可能仍在使用远程路径内存时绝不释放该内存。
- DLL 会以基于内容哈希的文件名暂存，避免升级时出现过期或被锁定的二进制文件。
- 辅助模块在每次写入前验证当前会话值和构造函数，在有调度器可用时将变更调度到
  Minecraft 线程，在该线程上重新检查世界内防护，并验证写入结果。
- 命令有大小限制，诊断日志仅记录操作名称；访问令牌不会写入桥接日志。

Java 兼容性测试使用模拟游戏类和离线账号。运行前请先创建 `JavaHelper/out` 目录。

```sh
javac -source 1.8 -target 1.8 -d JavaHelper/out JavaHelper/SessionSwitcher.java JavaHelper/SessionSwitcherCompatibilityTest.java JavaHelper/test/PolyPlusLobbyScreen.java
java -cp JavaHelper/out com.lunarcookies.SessionSwitcherCompatibilityTest
```

## 致谢

- 基础的 cookie 解析和认证流程源自 The_Fireplace 与 VidTu 的
  [In-Game Account Switcher](https://github.com/VidTu/In-Game-Account-Switcher)。
- 外观解锁逻辑、RPC protobuf 响应模式以及本地装扮持久化架构改编自
  [prometheusreengineering](https://github.com/prometheusreengineering) 的
  [Prometheus](https://github.com/prometheusreengineering/minecraft-lunar) 补丁。

## 许可证

Lunar Cookies 采用 GNU 通用公共许可证第 3 版或更高版本授权。参见 `LICENSE`
和 `NOTICE.md`。
