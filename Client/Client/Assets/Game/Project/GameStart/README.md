# GameStart

`GameStart.Mode` 使用单值枚举 `GameMode`。构建服务 网页可同时选择 Test 和 Publish 构建两个 APK，每个 APK 只写入一个环境。PC 只构建一个客户端，启动器仅传入 `--game-mode`，游戏按环境和自身主备根地址读取启动配置，直接运行默认 Publish。Test 读取 `origin/test/`，跳过维护检查并派发模块测试。Publish 读取 `origin/publish/`，遵循维护设置。联网启动从当前环境 `bootstrap.json` 的 `versions.Raw` 和 `versions.Res` 读取包版本。

各平台联网启动时读取 `bootstrap.json` 的布尔字段 `debug`。设为 true 启用游戏内日志控制台，设为 false、缺少字段或离线启动时关闭。修改后下次启动生效。主包与热更 DLL 的 DebugEnable 可以不同，控制台无法补回已被编译宏移除的日志。

启用后，按 F8、三指同时按住屏幕 0.6 秒，或同时按住手柄左右摇杆键 0.6 秒，均可打开或关闭日志控制台。长按只触发一次，松开后可再次操作。编辑器内使用 Unity Console。

启动界面和热更入口分别位于 `runtime/main/` 和 `runtime/hotfix/Program.cs`。Main 初始化资源提供器后进入 Program.Main。先调用 Game.Initialize，再等待 EC_GamePrepare 完成，最后派发 EC_GameStart。

热更加载前必须运行的启动代码放在 Main 模块。启动界面若要在 YooAsset 初始化前通过 Unity `Resources` 加载，资源放入该模块的 `assets/Resources/`，并将对应的资源导出工具指向同一目录。模块收集器跳过 `assets/Resources/`，这些文件由 Unity 随 Player 内置。

- 启动器保持通用，界面只展示启动状态、进度和错误信息，不包含项目名称、品牌或玩法内容。启动器在 Main 用 UI Toolkit 创建加载页，主题由 `GameStart/assets/Resources/GameTGUITheme.tss` 提供，TGUI 复用该主题，资源就绪前无需热更代码或 YooAsset。FGUI、UGUI 各保留一个 Login 示例。
