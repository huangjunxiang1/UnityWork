# TGUI

- `TGUI` 宏由程序集根据 `com.unity.modules.uielements` 自动定义，仅用于框架和 TGUI 模块内部。业务代码直接依赖所用 UI 模块，不加 `#if TGUI`。UI Toolkit 的屏幕界面继承 `TUI`，类名使用 `TUI` 前缀，通过 `Game.UI.Open<T>()` 或 `OpenAsync<T>()` 打开。框架按需创建共享的 `UIDocument` 和 `PanelSettings`。运行时业务界面采用 TUI，公共控件、加载遮罩与弹窗归 TGUI 模块，默认主题归 `GamePlay/UI/TGUI/assets/Resources/`，使用方在清单中依赖 `TGUI`。玩法专属界面随玩法模块维护。纯代码界面在 `Binding()` 中向 `ui` 添加元素。使用 UXML 时，在模块 `assets/res/` 中放置模板，声明 `.uxml` 收集后缀并让 `url` 返回生成的资源地址，框架负责克隆模板和释放资源。装饰层可使用 `PickingMode.Ignore`，避免拦截底层交互。当前仅提供屏幕空间的 TUI。
