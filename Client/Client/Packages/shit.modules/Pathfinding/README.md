# Pathfinding

## 地图保存与加载

- 寻路地图由场景所在的 Assets 项目模块管理。编辑器从场景文件向上查找最近的 `module.json`，地图保存到该模块的 `assets/raw/Map/<场景名>.bytes`，由模块在 Raw 勾选 `.bytes`。构建时给场景内的寻路组件写入 `Module_<模块标识>_<场景名>` 地址，玩家端按地址加载。共享场景的地图路径可填 `ShareAssets`、`ShareAssets/raw` 或 `Assets/ShareAssets`，自动使用 `Assets/ShareAssets/raw/Map/`。也可填 `ShareAssets/raw/Map/Forest.bytes` 或项目模块的 Raw 路径。共享地图由 Raw 包的 ShareAssets 组收集，排除内置 Resources 子目录，寻址为 `Map_<文件名>`，子目录间文件名须唯一。填写目录时使用场景名，填写文件时按文件名生成资源地址。未填写、未保存场景或没有地图时使用空白网格。
