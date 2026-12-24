# 跨平台桌面启动器

启动器内嵌启动配置地址和验签公钥，独立分发到 cdn/updater/。玩家无需安装 .NET。修改链接、公钥或启动器代码时重新发布，日常构建游戏无需重新发布启动器。

## 发布

Windows 双击 Publish.bat，macOS 双击 Publish.command。两者共用 `Publish.bat` 顶部的目标列表。`GameMode.<目标名>` 指定启动游戏时传递的 `--game-mode`，同时决定默认配置链接中的环境目录。`UpdaterUrl.<目标名>` 定义完整链接，`%RepoUrl%` 取自 Repository.config 的 LanIP 和 DownloadPort。填写 `OverrideUrl.<目标名>` 即可覆盖对应的完整链接，留空则使用默认地址。脚本检查 .NET 11 SDK，缺少时 Windows 通过 WinGet 安装，macOS 安装到当前用户目录。首次发布前需准备 `Keys/public.xml`。

脚本自动扫描 `Project/Properties/PublishProfiles/*.pubxml` 并依次发布所有平台，无需选择。自动化调用使用 `Publish.bat --no-pause` 或 `./Publish.command --no-pause`。

新增目标时复制一份配置，文件名和 RuntimeIdentifier 使用相同的 .NET 运行时标识，例如 linux-arm64。确认目标运行时、UI 依赖和游戏客户端支持该架构。新增操作系统还需实现平台识别、包校验及启动逻辑。

输出目录为 bin/<目标名>/<运行时标识>/。直接用 Visual Studio 或 dotnet publish 时需设置 `BuildFlavor`（对应 GameMode 成员，如 test 或 publish）和 `BootstrapUrl`（完整配置链接）。macOS 应使用 Mac 上的 Publish.command 封装 Updater.app，正式分发仍需开发者签名和公证。

Linux 需要可用的桌面图形环境。当前 构建服务 仅生成 Windows 桌面游戏包。各平台共用同一启动配置地址，在 players 下分别提供对应平台的签名清单。macOS 的 Entry 指向根目录的 .app，Linux 指向游戏可执行文件，旁边需要 UnityPlayer.so 和对应的 _Data 目录。

## 首次配置

- 启动器通过 `--game-mode` 传递环境名，不传递链接。游戏读取 `bootstrap.json` 的 `debug` 字段控制日志窗口。

- 启动器直接读取嵌入的完整地址，自动识别平台。安装包目录相对于配置地址为 `../../cdn/player/<平台>/`。游戏用自身主备下载根地址和环境名定位 origin/<环境>/bootstrap.json，读取同目录下的 Raw.version 和 Res.version。直接运行游戏默认使用下载根目录下的 origin/publish/bootstrap.json。
- 与 Project 同级的 `Keys/` 已被 Git 忽略。发布启动器时只嵌入 `public.xml` 公钥，在 发布工作台刷新 PlayerBuilder 参数，勾选仅后台字段 `signingKey`，填写 `{Tools}/Updater/Keys/private.xml` 或构建机绝对路径。未勾选或留空时仅上传 ZIP，保留原更新清单。路径无效或私钥不可用时终止上传。新构建机需要安全同步所需密钥，不能直接从 Git 获取。请单独备份，禁止将私钥分发给玩家或上传到下载站。
- 首先执行 构建服务 的 Windows 客户端构建与上传。`cdn/player/StandaloneWindows64/` 先收到 `版本_Web批次本地时间.zip`，再更新 `origin/test/bootstrap.json` 的 players.StandaloneWindows64，保留 open、app、text 和其他平台，历史包保留。清单包含签名及其覆盖的版本、入口、相对下载路径、ZIP 摘要。不同应用或渠道使用独立目录及密钥。同版本按 ZIP 的 SHA256 判断更新，摘要变化或旧版 app.version 缺少第三行摘要时重新下载。以 bootstrap.json 中验签通过的当前平台清单为准，版本不同就安装清单指定的 ZIP，支持回退到较低版本。

## 使用

打开启动器后自动检查更新并启动游戏。窗口显示版本、进度和速度，失败时可重试。首次启动需要可访问的已签名清单及完整 ZIP。清单不可用时启动器会报错，不自动离线运行。

current 存放游戏，previous 只在更新期间临时备份旧版本。启动进程创建失败会恢复旧目录，成功后自动清理备份。文件占用导致清理失败时，下次启动会重试。游戏启动后崩溃不触发自动回滚。不要把存档或个人文件放进这两个目录。更新前关闭运行中的游戏。
