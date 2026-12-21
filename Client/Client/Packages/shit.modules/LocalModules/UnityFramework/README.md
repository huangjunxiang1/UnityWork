# Unity.Framework

保留 `UnityFramework` 目录名，依赖声明请使用清单的 `name`。Unity 会把以 `.framework` 结尾的目录当作插件处理，目录中的 C# 脚本可能无法参与编译。

## 启动与释放

通过 `runtime/core/Shit.Runtime.asmref` 扩展 `partial Game`。在 `EC_Initialize` 的 -1000 顺序创建 World、Data 和 Loader。World 驱动每帧更新。调用 `Game.Data.Add` 时，同一个对象也会写入当前场景的 `Scene.Data`。直接写入场景不会影响全局。新场景从空容器开始，`Remove` 和 `Clear` 只作用于调用它们的容器。

退出和编辑器重载调用 `Game.Close()`。模块在 `EC_GameQuit` 的最后释放 World，清空 Scene，派发 `EC_WorldDisposed` 后再释放 Loader。需要使用加载器的清理工作应在它释放前完成。

## 场景切换

未指定场景地址时，`Game.InScene<T>` 通过 `SceneManager.CreateScene` 创建并激活运行时场景，卸载原活动场景。需要加载场景资源时使用 `[Scene(资源地址)]`。

- `Game.InScene<T>(params object[])` 在切换期间忽略重复请求。清除旧场景后、加载新场景前派发 `EC_SceneTransitionStarted`，首次进入也会触发。场景加载完成后等待下一帧，再按顺序执行 `OnEnter()`、`OnEnterAsync()`，完成后派发 `EC_SceneEntered`。异步准备使用返回 `STask` 的 `OnEnterAsync()`，避免 `async void`。

## 资源加载

- 运行时通过 Shit 的 `Game.Loader` 使用字符串地址，`Load<T>`、`LoadAsync<T>`、预制体与场景方法走 Res，`LoadRaw`、`LoadRawAsync` 走 Raw。 Unity 内置资源使用 `Resources.Load`。 插件实现 `IResourceProvider` 和 `IResourceLease`，GameStart 通过 `SLoader.Initialize(provider)` 注册默认资源提供器，每个加载器在构造时确定提供器。 用 `HasAsset` 和 `HasRaw` 分别检查 Res 和 Raw 地址。

- 资源加载器的异步加载返回 `Task` 或 `Task<T>`。资源和预制体实例由原加载器释放，普通对象由创建方销毁。加载器销毁后不再接受新请求。
