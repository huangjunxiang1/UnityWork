# GameStart

Player 启用 Debug 后，按 F8、三指同时按住屏幕 0.6 秒，或同时按住手柄左右摇杆键 0.6 秒，均可打开或关闭日志控制台。长按只触发一次，松开后可再次操作。编辑器内使用 Unity Console。

启动界面和热更入口分别位于 `runtime/main/` 和 `runtime/hotfix/Program.cs`。Main 初始化资源提供器后进入 Program.Main。先调用 Game.Initialize，再等待 EC_GamePrepare 完成，最后派发 EC_GameStart。

热更加载前必须运行的启动代码放在 Main 模块。启动界面若要在 YooAsset 初始化前通过 Unity `Resources` 加载，资源放入该模块的 `assets/Resources/`，并将对应的资源导出工具指向同一目录。模块收集器跳过 `assets/Resources/`，这些文件由 Unity 随 Player 内置。

- 启动器保持通用，界面只展示启动状态、进度和错误信息，不包含项目名称、品牌或玩法内容。启动器在 Main 用 UI Toolkit 创建加载页，主题由 `GameStart/assets/Resources/GameTGUITheme.tss` 提供，TGUI 复用该主题，资源就绪前无需热更代码或 YooAsset。FGUI、UGUI 各保留一个 Login 示例。
