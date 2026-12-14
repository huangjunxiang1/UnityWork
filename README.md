# UnityWork

Unity 工程在 [Client/Client](Client/Client)。启动场景固定在 [Assets/Game/Init.unity](Client/Client/Assets/Game/Init.unity)，打开后点 Play，从登录菜单选择玩法。模块开发规则只维护一份，放在 Codex 可自动发现的项目技能目录。其他工具也可以从这里打开。[unitywork-module skill](.agents/skills/unitywork-module/SKILL.md)

## 框架特性

- **启动与热更新。** Main 的 [GameStart 模块](Client/Client/Assets/Game/GamePlay/Play/GameStart) 显示加载界面，初始化 YooAsset 包并调用 `Program.Main`。热更入口固定在 [Core/Program.cs](Client/Client/Assets/Game/Core/Program.cs)。框架初始化后先派发 `EC_GamePreview` 并等待模块完成准备，再派发 `EC_GameStart`，由登录模块打开首个场景。HybridCLR 的 AOT 设置对接、元数据加载和程序集导出工具归启动器。
- **对象和组合系统。** Shit.Runtime 的 `World` 管理对象树。玩法可以在 `SObject` 上组合 `SComponent`，通过进入、变更和退出系统处理符合组件条件的对象。事件和计时器驱动场景逻辑。编译时，IL 后处理器会给符合条件的组件属性 setter 注入 `SetChangeFlag()`；直接写字段或修改集合内容时，由玩法代码在需要时显式通知变更。[组件变更处理器](Client/Client/Packages/Shit/Editor/ILPostProcessor/SetChangePostProcessor.cs)
- **玩法生命周期。** `Game.InScene<T>()` 切换场景。每个框架 `Scene` 有自己的根对象、数据和资源加载器，退出时释放场景资源。模块可以跨 Main 和 HotFix 组织。
- **编辑器观察。** 打开 `Shit/GraphView`，在 `WorldGraph` 查看运行中的 World 实例、对象树和组件，在 `ModuleGraph` 查看模块清单、依赖和资源。模块页在编辑模式下也能使用。
- **UI、资源和数据。** FairyGUI 与 UGUI 都有代码绑定生成器。YooAsset 从模块清单和共享收集器生成寻址常量。Luban、ExcelToDB 和协议生成工具分别维护配置表、语言数据及消息代码。

## 目录约定

Unity 项目代码和模块统一在 `Assets/Game/`。`Assemblies/`、`_Gen/`、`Core/`、`GamePlay/` 和 `ShareRes/` 同级。下表中的模块路径均相对 `Assets/Game/`，`<模块包>` 指 `Core/` 或 `GamePlay/` 下含 `module.json` 的目录。新模板创建 `runtime/`、`assets/`、`editor/` 和 `test/`。`runtime/` 下区分 `main/` 与 `hotfix/`，`assets/` 下区分 `res/`、`raw/` 与 `Resources/`，实际开发时可删除用不到的目录及其 `.meta`。

| 位置 | 放什么 |
| --- | --- |
| `GamePlay/` | 项目专用模块和模块组，按 `Play/`（玩法）、`Plugins/`（插件组）和 `Dependencies/`（依赖模块）组织。 |
| `Core/` | 由 `module.json` 声明的模块组，集中管理跨项目共享的框架功能。核心算法和测试应能在另一项目独立使用。具体表结构、协议消息、业务数据和场景入口归各自的项目模块。 |
| `<模块包>/runtime/main/_Gen/`、`<模块包>/runtime/hotfix/_Gen/` | Luban 表和 PB 协议的生成代码随所属模块存放，分别编入 `Game.Main` 和 `Game.HotFix`。 |
| `_Gen/hotfix/` | 存放工程级生成的配置访问与 Shader 绑定。资源地址类 `AssetAddresses` 生成到 `GamePlay/Plugins/YooAsset/runtime/hotfix/_Gen/`。生成代码通过修改输入或生成器重新生成。 |
| `<模块包>/runtime/main/` | 主程序集代码，通过 `runtime/main/Game.Main.asmref` 编入 `Game.Main`。 |
| `<模块包>/runtime/hotfix/` | 热更程序集代码，包括玩法入口、规则、状态与手写 UI。可继承 `Assets/Game/Game.HotFix.asmref`，也可在此放 `Game.HotFix.asmref`。 |
| `<模块包>/editor/` | 模块专用编辑器脚本。`Game.Editor.asmref` 的 `reference` 填写程序集名 `Game.Editor`。 |
| `<模块包>/test/` | 模块专属的 Edit Mode 测试。Core 测试在内存中创建输入或测试契约，覆盖读取、边界或格式兼容行为。`Game.Test.asmref` 的 `reference` 填写程序集名 `Game.Test`。 |
| `<模块包>/module.json` | 一个模块一份清单，记录功能、依赖和资源收集规则。 |
| `<模块包>/assets/res/` | YooAsset `Res` 包加载的资源，例如预制体、材质和字体。 |
| `<模块包>/assets/raw/` | YooAsset `Raw` 包按原始文件加载的资源，例如配置表、语言 CSV 和热更 DLL 的 `.bytes` 文件。 |
| `<模块包>/assets/Resources/` | Unity 随 Player 内置的资源，使用 `Resources.Load` 等 Unity API 加载。 |
| `GamePlay/Util/`、`Core/Util/` | 项目共用的辅助代码可放 `GamePlay/Util/`，跨项目共用的放 `Core/Util/`。场景的灯光、相机配置和专属数据跟随各自模块。 |
| `Core/UI.Core/` | 公共控件绑定、输入命中检测和界面代码生成算法。 |
| `GamePlay/Play/UI.Play/` | UI 模块组，包含 `FGUI/` 和 `UGUI/` 两个直属模块包。 |
| `ShareRes/` | 全工程共享且需要通过 YooAsset 加载的资源，按类型存放。 |
| `Packages/Shit/` | 框架核心，按 `Runtime/`、`Editor/` 和 `Test/` 组织。框架窗口、创建菜单和模板工具都归 `Editor/`。 |
| `Packages/Shit/Editor/GraphView/` | 框架图窗口和共用节点样式。`WorldGraph/` 展示运行中的 World 实例，`ModuleGraph/` 扫描模块清单、展示依赖并支持编辑资源后缀。两个页签都编入 `Shit.Editor`。`GamePlay/Plugins/YooAsset/editor/` 提供按 YooAsset 收集规则生成的资源预览。 |
| `Assemblies/<程序集名>/` | 分别保存 `Game.Main`、`Game.HotFix`、`Game.Editor` 和 `Game.Test` 的 `.asmdef`。根目录的 `Game.HotFix.asmref` 为普通脚本指定默认程序集。 |

### Main 与 HotFix 怎么选

脚本继承所在目录或最近祖先目录的 `.asmref` 或 `.asmdef`。`Game.HotFix` 引用 `Game.Main`，当前只对 Editor 平台编译。Unity 回调组件（包括通过 `AddComponent<T>()` 挂载的组件）、场景和预制体引用的组件、`ScriptableObject` 资源类型放入 `Game.Main`。玩法状态与手写 UI 默认归 `Game.HotFix`。

多个玩法共用的独立功能可以建成单独的模块，沿用相同的程序集和目录约定。通用数学运算归 maths。通用实体移动逻辑、属性枚举 `KType` 和来源枚举 `KSource` 由 `Core/MoveStyle/runtime/hotfix/` 统一维护，编入 `Game.HotFix`。使用这些枚举或移动组件的模块在清单中声明对 `MoveStyle` 的依赖。`Shit.Runtime` 提供通用数值组件 `KVComponent`，使用方直接调用组件，在整数参数处转换枚举。地图尺寸、平衡参数和玩法判定归所属玩法。

热更加载前必须运行的启动代码放在 Main 模块。启动界面若要在 YooAsset 初始化前通过 Unity `Resources` 加载，资源放入该模块的 `assets/Resources/`，并将对应的资源导出工具指向同一目录。模块收集器跳过 `assets/Resources/`，这些文件由 Unity 随 Player 内置。

`Core/RPC.Core/` 提供 Unity 工作进程与命令契约。`GamePlay/Dependencies/RPC.Builder/` 依赖 `RPC.Core` 和 `YooAsset`，负责项目的资源包构建与上传。两个模块的 Unity 代码均编入 `Game.Editor`。独立 Web 服务和构建机服务位于 `Client/Tools/RPC/`。

### 创建 Module

在 Unity 的 Project 窗口、Visual Studio 的解决方案资源管理器或 Rider 的 Explorer 中，**右键目标文件夹 → 创建或补全模组**。选中模块包时原地补齐模板缺项，保留已有内容；在父目录或模块组上输入名称创建子模块。可以选任意可写的实体目录。Unity 菜单随 Shit 框架提供，支持 `Assets`、嵌入包和本地包。

| IDE | 安装方式 |
| --- | --- |
| Visual Studio 2022 17.14 或 2026（Windows x64） | 安装或更新 [UnityWork.ModuleMenu.vsix](Client/Tools/ModuleMenu/publish/UnityWork.ModuleMenu.vsix) 后重开 VS。创建后可立即在解决方案资源管理器中展开新模块。 |
| Rider 2024.3 及以上 | 打开 Settings → Plugins → 齿轮 → Install Plugin from Disk，选择 [UnityWork.ModuleMenu-Rider.zip](Client/Tools/ModuleMenu/publish/UnityWork.ModuleMenu-Rider.zip)。生成器使用 PATH 中的 `dotnet` 和 .NET 8 或更高版本运行时。 |

新建时在选定目录下创建 `<模块名>/`，包含 `module.json` 和 `assets/res/`、`assets/raw/`、`assets/Resources/` 三个资源目录。模板在 `runtime/main/`、`runtime/hotfix/`、`editor/`、`test/` 中分别放置指向 `Game.Main`、`Game.HotFix`、`Game.Editor` 和 `Game.Test` 的具名 `.asmref`，在任意父目录下都能指定编译归属。`runtime/hotfix/<模块名>Module.cs` 定义一个普通空类。`test/<模块名>Tests.cs` 包含一个空的 `[Test] public void Test()`，可在 Unity Test Runner 的 Edit Mode 页运行。

在 VS 和 Rider 的解决方案树中，展开 `GamePlay` 可浏览工程级生成代码，以及各模块的清单、手写代码、生成代码、资源和空目录。解决方案隐藏 `Game.Main`、`Game.Editor` 和 `Game.Test` 的独立节点。VS 在 `GamePlay` 中联合索引 Main、HotFix、Editor 和 Test 的脚本，使用 Unity 启用的包宏和对应程序集的依赖，支持跨模块查找引用。各程序集自己的 `AssemblyInfo.cs` 按原归属处理。实际构建按 Unity 的 `.asmdef` 和 `.asmref` 分工，IDE 构建 HotFix 时引用 Unity 编译出的依赖 DLL。`GamePlay.csproj` 编译输出 `Game.HotFix.dll`。

右键入口支持用点分隔模块名，生成 C# 类型名时将点替换成下划线。ModuleGraph 和 YooAsset 使用同一份模块目录索引。需要从登录菜单进入时，在模块中实现属于 `Game.HotFix` 的玩法 `Scene`。

通用模块工具目录以 `Module` 开头。Unity 菜单和生成器位于 Shit 的 [Editor/ModuleTemplate](Client/Client/Packages/Shit/Editor/ModuleTemplate)，由 `Shit.Editor` 编译。各入口共用的模板原件位于 [Client/Tools/ModuleTemplate](Client/Tools/ModuleTemplate)，与 `ModuleMenu` 同级。

IDE 扩展工程位于 [ModuleMenu/Project](Client/Tools/ModuleMenu/Project)，用 [Build.ps1](Client/Tools/ModuleMenu/Build.ps1) 打包。`bin/` 存放 Git 忽略的本地构建产物，`publish/` 存放随仓库提交的安装包。调整 VS 菜单时同步递增 `ProvideMenuResource` 菜单修订号和 VSIX 版本。

终端通过 [.template.config/template.json](Client/Tools/ModuleTemplate/.template.config/template.json) 识别模板。它声明 `dotnet new` 的命令名，并指定将文件名和代码里的 `ModuleSeed` 替换为输入的模块名。从仓库根目录安装后，可在任意目标目录执行创建命令。

```sh
dotnet new install "./Client/Tools/ModuleTemplate"
cd Client/Client/Assets/Game/GamePlay/Play
dotnet new unity-module -n Fishing
```

之前从旧目录安装过命令行模板的用户，重新执行上面的安装命令即可使用新路径。

### 模块清单

模块发现工具仅在 `Assets/Game/Core/` 和 `Assets/Game/GamePlay/` 中递归查找 `module.json`。两个目录内任意深度的子目录都可作为模块或模块组。普通目录仅用于组织文件，不阻断对子目录的发现。同一模块的不同程序集共用此目录、清单和资源。

| 字段 | 内容 |
| --- | --- |
| `schemaVersion`、`name` | 当前格式版本为 `2`。模块标识 `name` 与目录名一致。 |
| `type` | 省略或填 `"module"` 表示模块包，填 `"group"` 表示模块组。组通过目录层级组织下级组和包。 |
| `displayName`、`description` | 界面显示的名称和一句话用途说明。 |
| `features`、`dependencies` | 可选。功能说明列表、直接依赖的模块标识列表。 |
| `collect` | 可选。分包后缀，如 `{"res":[".prefab"],"raw":[".bytes"]}`。留空或省略时没有直接寻址资源。 |

模块包的 `name` 全局唯一，供依赖和资源地址使用。模块归入最近一层带组清单的祖先目录，也可以独立于任何组。组可嵌套，成员由目录结构决定。不同路径的组可以同名，资源地址只包含模块包名和文件名。组只用 `schemaVersion`、`type`、`name`、`displayName` 和 `description` 即可。现有玩法归入 [Play 模块组](Client/Client/Assets/Game/GamePlay/Play/module.json)。

打开 `Shit/GraphView → ModuleGraph` 查看组及其成员。每个组用外框围住所属模块包和子组。组框与模块包节点的位置由布局决定，均不可拖动。可平移、缩放画布，点选组或模块包查看详情。连线从提供方模块标题右侧出发，接到使用方模块标题左侧。同组模块直接相连。跨组依赖逐层经过提供方各级组标题的右侧出口，再逐层经过使用方各级组标题的左侧入口。两端共有的祖先组内无需绕行。每个组端口单占一行，标出“提供方 → 使用方”。悬停连线或组端口行可追踪整条依赖及两端模块。点击端口行可固定高亮，再次点击该行或按 Esc 解除。点击详情中的关系名称可跳到对应节点。“模块详情”可收起侧栏，给画布留出空间。项目目录按 `runtime` 展示 `main`、`hotfix`，按 `assets` 展示 `res`、`raw`、`Resources`。点击子目录可定位实际文件夹。

组标题用紫色底框显示组名和描述，组框内部透明。节点和详情面板分包显示已选后缀。点击旁边的“选择引用资源”可按后缀勾选或取消引用。展开“引用资源”后，每个资源包的每种后缀各用一个边框，框内显示文件数和该类型实际收集的文件。展开文件名可查看所属包、地址、项目路径和 Unity 直接依赖。点击路径或依赖文件名可在 Project 窗口定位。节点会按内容增高或收起。

两个下拉框分别递归扫描模块的 `assets/res/` 和 `assets/raw/`，勾选后写回清单并刷新资源列表。已选但不再存在的后缀仍可取消。YooAsset 忽略的文件类型在下拉框中标出。运行 `Tools/Module/检查模块清单` 核对清单、依赖、包枚举及收集器绑定。

### 模块、资源与 UI

- 可运行示例共用 [Empty.unity](Client/Client/Assets/Game/ShareRes/Scene/Empty.unity)。登录菜单枚举 HotFix 中的具体玩法 `Scene` 子类。场景类可通过 `[DisplayName]` 提供选关页名称，通过 `[Description]` 提供操作提示。图鉴统一处理 Esc 返回，新增玩法可直接复用。在子类上用 `[Scene(AssetAddresses.Res.ShareRes.scene_Empty)]` 指定空场景，在 `OnEnter()` 中通过代码创建或实例化场景内容，挂到模块的 `root` 下。退出时解除订阅、释放自建资源并调用 `base.Dispose()`。
- 模块私有资源放入该模块的 `assets/`，按加载方式创建子目录。纯代码模块可省略 `assets/`。资源由负责加载或生成它的模块管理；其他模块使用时声明依赖。供图集打包的源图可放在 `Assets/Art/`，图集随所属模块寻址。
- `GamePlay/Play/UI.Play/` 使用 `type: "group"`。FairyGUI 包和项目界面归 `UI.Play/FGUI/`，`ComPkg_fui.bytes` 发布到 `assets/raw/ComPkg/`，按原始字节加载。`Items` 和 `ResPkg` 的包描述及图集分别发布到 `assets/res/Items/` 和 `assets/res/ResPkg/`，包描述通过 `TextAsset` 加载。界面字体统一存于 `FGUI/assets/res/Font/`。UGUI 预制体和精灵图集归 `UI.Play/UGUI/assets/res/`。模块清单声明收集后缀。使用方按实际用途依赖 `FGUI`、`UGUI` 或两者。跨项目复用的控件绑定、输入检测和生成算法归 `Core/UI.Core/`。
- 公共界面的手写脚本放在对应界面包的 `runtime/hotfix/`，玩法专属界面随玩法模块维护。FGUI 和 UGUI 生成器直接输出控件字段，界面逻辑通过控件自身的 API 更新属性。生成器优先复用热更程序集中同名的手写脚本，缺少实现时在目标包创建。UGUI 预制体在所属包勾选 `.prefab` 收集，绑定使用 YooAsset 的实际地址。手写 `partial class` 的文件名须与 UI 类名一致，移动时保留 `.meta`。
- 热更前显示的加载界面由启动器维护。FairyGUI 的 `Loader` 包发布到 `GamePlay/Play/GameStart/assets/Resources/Loader/`，启动场景使用 `Loader/Loader` 加载。
- UGUI 共享图标按图集打包，YooAsset 为图集分配地址，运行时通过图集按精灵名取图。

### YooAsset 资源收集

`Res` 和 `Raw` 两个包的 `Module` 组各配置一个 `Assets/Game/` 收集器，分别按模块清单收集 `assets/res/` 和 `assets/raw/` 中的资源。

`Res` 包的 `ShareRes` 组包含七个收集器。每个收集器指向 `Assets/Game/ShareRes/` 下的一个类型目录，按下表的地址前缀寻址。同一类型内的可寻址文件名须唯一，文件名去掉最后一个扩展名。例如 `Scene/Empty.unity` 的地址是 `scene_Empty`，代码通过 `AssetAddresses.Res.ShareRes.scene_Empty` 引用。

| 类型目录 | 地址前缀 |
| --- | --- |
| `UI/` | `UI_` |
| `Texture/` | `Texture_` |
| `Model/` | `model_` |
| `Config/` | `config_` |
| `Scene/` | `scene_` |
| `Other/` | `other_` |
| `Shader/` | `shader_` |

Shader、Compute Shader 和 HLSL 源文件按功能放进所属模块的 `assets/res/`。跨模块使用 HLSL 时，引用方在清单中声明对提供方的依赖。只通过 `#include` 或 Shader Graph 自定义函数引用的源文件由 Unity 在导入时解析，无需为它们配置直接寻址。

- `collect.res` 和 `collect.raw` 分别递归作用于对应目录，可独立勾选同一后缀。后缀带点、忽略大小写，每种只填写一次。旧版清单仍可读取，编辑后缀时会写回分包后缀配置。
- 模块按目录选择资源包。`assets/res/` 中匹配 `collect` 的文件归 YooAsset `Res`，`assets/raw/` 中匹配的文件归 `Raw`。迁移现有资源时，按原 YooAsset 收集目录保留包归属，并同步发布工具和加载代码。同一后缀可在两个包中使用。Unity 会将 `Resources/` 目录中的文件随 Player 内置，模块收集器在两棵目录树中也会跳过嵌套的 `Resources/`。各包的 YooAsset 忽略规则仍生效。预制体引用的材质、纹理等随依赖打包。共享资源沿用各自的收集器。
- 模块资源地址格式为 `Module_<模块名>_<文件名>`，文件名去掉最后一个扩展名。同一包、同一模块内的可寻址文件名须唯一，范围包括该模块的所有资源子目录。改清单或移动资源后运行 `Tools/YooAsset Location Generator`，更新生成的 `AssetAddresses` 和调用方。改动 Compute Shader 时再运行 `Tools/生成ComputerShader代码`。发布新地址时，以同一版本构建资源清单和引用这些地址的热更代码。
- `GamePlay/Plugins/YooAsset/` 是项目接入 YooAsset 的模块包。`runtime/main/AssetPackages.cs` 管理包的初始化、更新和原始文件读取。启动器提供运行模式、资源地址和进度显示，资源就绪后进入热更。直接使用这些接口或 YooAsset 编辑器工具的模块在清单中依赖 `YooAsset`。包的创建、模拟、构建、上传和地址生成共用 Main 的 `ResourcePackageName` 枚举，YooAsset 配置和接口边界使用其名称。新增包时追加枚举值，配置同名收集器包，核对资源路由、原始文件模式及平台目录。已有枚举数值用于构建工具配置，须保持稳定。
- 项目自定义 YooAsset 规则的类名统一以 `UnityWork` 开头，在收集器界面显示为 `UnityWork · …`。[自定义规则代码](Client/Client/Assets/Game/GamePlay/Plugins/YooAsset/editor/YooAssetRules.cs)

## 工具与验证

连续修改期间，先完成当前改动，只做能快速完成的检查，例如核对路径、引用和清单格式。Unity 冷导入、完整构建和全量测试等耗时校验集中到最后。用户确认这轮修改完成后，统一验证所有累积改动。

| 改动 | 相关入口与验证 |
| --- | --- |
| 增加或移动可加载资源 | 在 [YooAsset 收集设置](Client/Client/Assets/Game/GamePlay/Plugins/YooAsset/editor/AssetBundleCollectorSetting.asset) 核对收集路径、目录 GUID、分组和寻址规则。移动时保留 `.meta` 和已使用的资源地址。运行 `Tools/YooAsset Location Generator`，使用生成的 `AssetAddresses` 加载。 |
| 修改 UI 包或预制体 | 使用 `Tools/生成FGUI代码` 或 `Tools/生成UGUI代码` 将绑定写入对应 UI 模块的 `runtime/hotfix/_Gen/`。再次生成时，确认手写逻辑完好且只有一份。 |
| 移动模块或 Shader | 检查 [Shader 属性生成器](Client/Client/Assets/Game/Core/ModuleTools/editor/Shaders/ShaderPropertyGenerator.cs)、[Compute Shader 生成入口](Client/Client/Assets/Game/Core/ModuleTools/editor/Shaders/ComputeShaderCodeGenerator.cs)。Compute Shader 绑定从 `Res` 包实际可寻址的资源生成。对应菜单为 `Tools/Shader Property Generator` 和 `Tools/生成ComputerShader代码`。 |
| 修改场景生命周期 | 从 Init 进入模块，切出后再进入，检查相机、UI、事件订阅和资源释放。所有平台共用 [RenderPipeline.asset](Client/Client/Assets/URP/RenderPipeline.asset) 和 Ultra 画质。管线引用同目录的 `Renderer.asset` 和 `PipelineVolumeProfile.asset`，统一使用无平台前缀的名称。 |
| 修改 PB 协议 | 运行 `PB/pb_cs.bat`，将 `PB/main/` 和 `PB/hot/` 中的协议分别生成到 `GamePlay/Plugins/PB/runtime/main/_Gen/pb.cs` 和 `GamePlay/Plugins/PB/runtime/hotfix/_Gen/pb.cs`。通用序列化和兼容性测试在模块的 `test/` 中。 |
| 修改配置表 | Unity 使用 `Tools/生成表数据` 导出，运行中可用 `Tools/热重载配置表` 读回。客户端导表时按原配置读取 `Excel/l10n/text.csv` 的 `key` 列校验本地化引用。命令行导表入口是 `Excel/Client_luban.bat`。`GamePlay/Plugins/Luban/` 统一维护表读取、绑定、导出、热重载及通用内存测试。托管表代码生成到模块的 `runtime/hotfix/_Gen/Luban.cs`，原生表代码生成到 `runtime/main/_Gen/Luban.cs`，二进制表写入模块的 `assets/raw/`。`Native_` 和 `Bytes_` 文件名前缀分别标识原生和托管格式，使同一张表能在 Raw 包中独立寻址。 |
| 修改语言包 | 运行中通过 `Tools/热重载语言包` 单独刷新当前语言。语言包使用 `Excel/l10n/` 的 `.bat` 或 `.command`，按需发布并运行 `Client/Tools/ExcelToDB/bin/ExcelToDB.dll`（.NET 8），输出到 `Assets/Game/Core/Language/assets/raw/`。语言包由 Raw 包的 Module 组收集。Git 忽略本地发布产物。语言 CSV 使用 UTF-8，允许 BOM。 |

项目约定只记录跨模块适用的规则。新增或修改约定时，在同一次变更中同步更新本 README 和 [unitywork-module skill](.agents/skills/unitywork-module/SKILL.md)。
