# YooAsset

- `AssetPackages` 负责包的初始化和更新，`YooResourceProvider` 负责资源加载与原始文件读取。启动器提供运行模式、资源地址和进度显示，资源就绪后进入热更。直接使用这些接口或 YooAsset 编辑器工具的模块在清单中依赖 `YooAsset`。包的创建、模拟、构建、上传和地址生成共用 `Shit.Runtime` 的 `ResourcePackageName` 枚举，YooAsset 配置和接口边界使用其名称。新增包时追加枚举值，配置同名收集器包，核对资源路由、原始文件模式及平台目录。已有枚举数值用于构建工具配置，须保持稳定。

## 资源收集

`Res` 和 `Raw` 两个包的 `Module` 组都使用 `UnityWorkModuleGroup`，在预览和构建时按模块清单的收集后缀动态生成对应的 `assets/res/` 和 `assets/raw/` 收集器，无需手动添加包路径。

`Res` 包的 `ShareAssets` 组包含七个收集器。每个收集器指向 `Assets/ShareAssets/res/` 下的一个类型目录，按下表的地址前缀寻址。同一类型内的可寻址文件名须唯一，文件名去掉最后一个扩展名。例如 `Scene/Empty.unity` 的地址是 `scene_Empty`，代码通过 `AssetAddresses.Res.ShareAssets.scene_Empty` 引用。

| 类型目录 | 地址前缀 |
| --- | --- |
| `UI/` | `UI_` |
| `Texture/` | `Texture_` |
| `Model/` | `model_` |
| `Config/` | `config_` |
| `Scene/` | `scene_` |
| `Other/` | `other_` |
| `Shader/` | `shader_` |

- 项目自定义 YooAsset 规则的类名统一以 `UnityWork` 开头，在收集器界面显示为 `UnityWork · …`。[自定义规则代码](editor/YooAssetRules.cs)
