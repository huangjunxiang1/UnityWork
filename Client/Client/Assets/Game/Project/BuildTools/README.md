# BuildTools

在发布工作台选择已授权的 Unity 工程，刷新任务以获取当前工程的构建参数和环境变量。

构建机通过 `UnityBuildWorker.Start` 连接 Unity。资源包和运行包均通过 `BuildArgs.Build()` 返回产物，用 `Query()` 查询环境，通过 `ReportProgress` 上报进度。运行包的 `Prepare()` 可能触发宏重编译，构建机会重新连接再执行打包。

源码更新、上传及清理由工作台按任务选择。独立服务见 [Client/Tools/Release](../../../../../Tools/Release/)。
