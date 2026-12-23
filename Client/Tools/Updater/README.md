# 跨平台桌面启动器

只在首次分发、启动器逻辑变化或更换信任公钥时按目标平台发布。将目标目录中的 Updater 可执行文件与 update.json 一起分发，放在用户可写的独立目录。玩家无需安装 .NET。日常构建游戏无需编译或上传启动器。

## 发布

在本目录使用 .NET 11 SDK 执行以下命令之一。

- Windows x64 使用 `dotnet publish Project -c Release -r win-x64`，输出到 bin。
- Apple Silicon 使用 `dotnet publish Project -c Release -r osx-arm64`，输出到 bin/osx-arm64。
- Linux x64 使用 `dotnet publish Project -c Release -r linux-x64`，输出到 bin/linux-x64。

macOS 产物为原生可执行文件，正式分发还要打包并签名公证。Linux 需要可用的桌面图形环境。当前 RPC 仅生成 Windows 桌面游戏包。其他平台必须提供独立地址与对应的签名清单，不能复用 Windows 地址。macOS 的 Entry 指向根目录的 .app，Linux 指向游戏可执行文件，旁边需要 UnityPlayer.so 和对应的 _Data 目录。

## 首次配置

- 发布时从工程目录向上查找 `Repository.config`，读取 `LanIP` 和 `DownloadPort`，按 `Player/<平台>/` 在发布目录生成 `update.json`。玩家无需仓库配置。若 RPC 下载地址包含额外子目录或使用正式 HTTPS 地址，分发前将生成文件中的 url 调整为实际的平台目录。
- 与 Project 同级的 `Keys/` 已被 Git 忽略。发布启动器时只嵌入 `public.xml` 公钥，在 RPC 工作台刷新 PlayerBuilder 参数，勾选仅后台字段 `signingKey`，填写 `{Tools}/Updater/Keys/private.xml` 或构建机绝对路径。未勾选或留空时仅上传 ZIP，保留原更新清单。路径无效或私钥不可用时终止上传。新构建机需要安全同步所需密钥，不能直接从 Git 获取。请单独备份，禁止将私钥分发给玩家或上传到下载站。
- 首先执行 RPC 的 Windows 客户端构建与上传。`Player/StandaloneWindows64/` 先收到 `版本_Web批次本地时间.zip`，再更新同目录的 latest.json，历史包保留。清单包含签名及其覆盖的版本、入口、相对下载路径、ZIP 摘要。不同应用或渠道使用独立目录及密钥。同版本按 ZIP 的 SHA256 判断更新，摘要变化或旧版 app.version 缺少第三行摘要时重新下载。以签名验证通过的 latest.json 为准，版本不同就安装清单指定的 ZIP，支持回退到较低版本。

## 使用

打开启动器后自动检查更新并启动游戏。窗口显示版本、进度和速度，失败时可重试。首次启动需要可访问的已签名清单及完整 ZIP。清单不可用时启动器会报错，不自动离线运行。

current 存放游戏，previous 只在更新期间临时备份旧版本。启动进程创建失败会恢复旧目录，成功后自动清理备份。文件占用导致清理失败时，下次启动会重试。游戏启动后崩溃不触发自动回滚。不要把存档或个人文件放进这两个目录。更新前关闭运行中的游戏。

