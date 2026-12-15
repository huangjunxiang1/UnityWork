# UnityWork

Unity 工程在 [Client/Client](Client/Client)。启动场景固定在 [Assets/Game/Init.unity](Client/Client/Assets/Game/Init.unity)，打开后点 Play，从登录菜单选择玩法。模块开发规则只维护一份，放在 Codex 可自动发现的项目技能目录。其他工具也可以从这里打开。[unitywork-module skill](.agents/skills/unitywork-module/SKILL.md)

## 框架特性

- **启动与热更新。** [GameStart 模块](Client/Client/Assets/Game/GamePlay/Infrastructure/GameStart) 的 Main 端显示加载界面，初始化 YooAsset 包并调用 `Program.Main`。热更入口固定在 [GamePlay/Infrastructure/GameStart/runtime/hotfix/Program.cs](Client/Client/Assets/Game/GamePlay/Infrastructure/GameStart/runtime/hotfix/Program.cs)。框架初始化后先派发 `EC_GamePreview` 并等待模块完成准备，再派发 `EC_GameStart`，由登录模块打开首个场景。HybridCLR 的 AOT 设置对接、元数据加载和程序集导出工具归启动器。全局初始化和退出清理由 GameStart 管理，各模块先释放自身资源，最后由 GameStart 关闭框架。Localization 加载或热重载语言包后派发 `EC_LanguageChange`，各界面模块自行应用译文。
- **对象和组合系统。** Shit.Runtime 的 `World` 管理对象树。玩法可以在 `SObject` 上组合 `SComponent`，通过进入、变更和退出系统处理符合组件条件的对象。事件和计时器驱动场景逻辑。编译时，IL 后处理器会给符合条件的组件属性 setter 注入 `SetChangeFlag()`；直接写字段或修改集合内容时，由玩法代码在需要时显式通知变更。[组件变更处理器](Client/Client/Packages/Shit/Editor/ILPostProcessor/SetChangePostProcessor.cs)
- **玩法生命周期。** `Game.InScene<T>()` 切换场景。每个框架 `Scene` 有自己的根对象、数据和资源加载器，退出时释放场景资源。模块可以跨 Main 和 HotFix 组织。
- **编辑器观察。** 打开 `Shit/GraphView`，在 `WorldGraph` 查看运行中的 World 实例、对象树和组件，在 `ModuleGraph` 查看模块清单、依赖和资源。模块页在编辑模式下也能使用。
- **UI、资源和数据。** FairyGUI 与 UGUI 都有代码绑定生成器。YooAsset 从模块清单和共享收集器生成寻址常量。Luban、ExcelToDB 和协议生成工具分别维护配置表、语言数据及消息代码。

## 目录约定

Unity 项目代码和模块统一在 `Assets/Game/`。`Assemblies/`、`_Gen/`、`Core/`、`GamePlay/` 和 `ShareRes/` 同级。下表中的模块路径均相对 `Assets/Game/`，`<模块包>` 指 `Core/` 或 `GamePlay/` 下含 `module.json` 的目录。新模板创建 `runtime/`、`assets/`、`editor/` 和 `test/`。`runtime/` 下区分 `main/` 与 `hotfix/`，`assets/` 下区分 `res/`、`raw/` 与 `Resources/`，实际开发时可删除用不到的目录及其 `.meta`。

| 位置 | 放什么 |
| --- | --- |
| `GamePlay/` | 项目专用模块和模块组，按 `Play/`（玩法）、`Plugins/`（插件组）和 `Infrastructure/`（基础设施）组织。 |
| `Core/` | 由 `module.json` 声明的模块组，集中管理跨项目共享的框架功能。核心算法和测试应能在另一项目独立使用。具体表结构、协议消息、业务数据和场景入口归各自的项目模块。 |
| `<模块包>/runtime/main/_Gen/`、`<模块包>/runtime/hotfix/_Gen/` | Luban 表和 PB 协议的生成代码随所属模块存放，分别编入 `Game.Main` 和 `Game.HotFix`。 |
| `_Gen/hotfix/` | 存放工程级生成的配置访问与 Shader 绑定。资源地址类 `AssetAddresses` 生成到 `GamePlay/Plugins/YooAsset/runtime/hotfix/_Gen/`。生成代码通过修改输入或生成器重新生成。 |
| `<模块包>/runtime/main/` | 主程序集代码，通过 `runtime/main/Game.Main.asmref` 编入 `Game.Main`。 |
| `<模块包>/runtime/hotfix/` | 热更程序集代码，包括玩法入口、规则、状态与手写 UI。可继承 `Core/` 或 `GamePlay/` 下的 `Game.HotFix.asmref`，也可在此单独指定。 |
| `<模块包>/editor/` | 模块专用编辑器脚本。`Game.Editor.asmref` 的 `reference` 填写程序集名 `Game.Editor`。 |
| `<模块包>/test/` | 模块专属的 Edit Mode 测试。Core 测试在内存中创建输入或测试契约，覆盖读取、边界或格式兼容行为。`Game.Test.asmref` 的 `reference` 填写程序集名 `Game.Test`。 |
| `<模块包>/module.json` | 一个模块一份清单，记录功能、依赖和资源收集规则。 |
| `<模块包>/assets/res/` | YooAsset `Res` 包加载的资源，例如预制体、材质和字体。 |
| `<模块包>/assets/raw/` | YooAsset `Raw` 包按原始文件加载的资源，例如配置表、语言 CSV 和热更 DLL 的 `.bytes` 文件。 |
| `<模块包>/assets/Resources/` | Unity 随 Player 内置的资源，使用 `Resources.Load` 等 Unity API 加载。 |
| 辅助代码 | 模块内部辅助代码放在所属模块的 `Util/`，跨项目独立功能归 `Core/` 模块，框架通用的 Unity 扩展归 `Packages/Shit/Runtime/View/Util/`。场景的灯光、相机配置和专属数据跟随各自模块。 |
| `GamePlay/Play/Scene/` | 场景模块组，每个场景独立维护模块清单、代码与资源。 |
| `GamePlay/Play/Camera/` | Play 组直属的共用相机模块。 |
| `GamePlay/Play/UI/` | UI 模块组，包含 `FGUI/` 和 `UGUI/` 两个直属模块包。 |
| `ShareRes/` | 全工程共享且需要通过 YooAsset 加载的资源，按类型存放。 |
| `Packages/Shit/` | 框架核心，按 `Runtime/`、`Editor/` 和 `Test/` 组织。框架窗口、创建菜单和模板工具都归 `Editor/`。 |
| `Packages/Shit/Editor/GraphView/` | 框架图窗口和共用节点样式。`WorldGraph/` 展示运行中的 World 实例，`ModuleGraph/` 扫描模块清单、展示依赖并支持编辑资源后缀。两个页签都编入 `Shit.Editor`。`GamePlay/Plugins/YooAsset/editor/` 提供按 YooAsset 收集规则生成的资源预览。 |
| `Assemblies/<程序集名>/` | 分别保存 `Game.Main`、`Game.HotFix`、`Game.Editor` 和 `Game.Test` 的 `.asmdef`。根目录的 `Game.HotFix.asmref` 为普通脚本指定默认程序集。 |

### Main 与 HotFix 怎么选

脚本继承所在目录或最近祖先目录的 `.asmref` 或 `.asmdef`。`Game.HotFix` 引用 `Game.Main`，当前只对 Editor 平台编译。Unity 回调组件（包括通过 `AddComponent<T>()` 挂载的组件）、场景和预制体引用的组件、`ScriptableObject` 资源类型放入 `Game.Main`。玩法状态与手写 UI 默认归 `Game.HotFix`。

多个玩法共用的独立功能可以建成单独的模块，沿用相同的程序集和目录约定。通用数学运算归 maths。通用实体移动逻辑、属性枚举 `KType` 和来源枚举 `KSource` 由 `Core/Movement/runtime/hotfix/` 统一维护，编入 `Game.HotFix`。使用这些枚举或移动组件的模块在清单中声明对 `Movement` 的依赖。`Shit.Runtime` 提供通用数值组件 `KVComponent`，使用方直接调用组件，在整数参数处转换枚举。地图尺寸、平衡参数和玩法判定归所属玩法。

热更加载前必须运行的启动代码放在 Main 模块。启动界面若要在 YooAsset 初始化前通过 Unity `Resources` 加载，资源放入该模块的 `assets/Resources/`，并将对应的资源导出工具指向同一目录。模块收集器跳过 `assets/Resources/`，这些文件由 Unity 随 Player 内置。

`Core/RPC/` 提供 Unity 工作进程与命令契约。`GamePlay/Infrastructure/BuildTools/` 负责核心目录同步与项目生成，`editor/RPC/` 通过 `RPC` 和 `YooAsset` 实现远程构建与上传。两个模块的 Unity 代码均编入 `Game.Editor`。独立 Web 服务和构建机服务位于 `Client/Tools/RPC/`。

### 创建 Module

在 Unity 的 Project 窗口、Visual Studio 的解决方案资源管理器或 Rider 的 Explorer 中，右键“创建模组”会在所选目录下按输入的名称创建新模块，遇到同名目录时停止。右键“补全模组”按最近的 `module.json` 识别模块包，在模块根目录补全整套模板，在 `runtime`、`assets`、`editor`、`test` 或其模板子目录只补齐所选子树。保留已有文件和程序集归属，模块组及非模板目录不能补全。Unity 菜单随 Shit 框架提供，支持 `Assets`、嵌入包和本地包。

| IDE | 安装方式 |
| --- | --- |
| Visual Studio 2022 17.14 或 2026（Windows x64） | 安装或更新 [UnityWork.ModuleMenu.vsix](Client/Tools/ModuleMenu/publish/UnityWork.ModuleMenu.vsix) 后重开 VS。创建后可立即在解决方案资源管理器中展开新模块。 |
| Rider 2024.3 及以上 | 打开 Settings → Plugins → 齿轮 → Install Plugin from Disk，选择 [UnityWork.ModuleMenu-Rider.zip](Client/Tools/ModuleMenu/publish/UnityWork.ModuleMenu-Rider.zip)。生成器使用 PATH 中的 `dotnet` 和 .NET 8 或更高版本运行时。 |

新建时在选定目录下创建 `<模块名>/`，包含 `module.json` 和 `assets/res/`、`assets/raw/`、`assets/Resources/` 三个资源目录。模板在 `runtime/main/`、`runtime/hotfix/`、`editor/`、`test/` 中分别放置指向 `Game.Main`、`Game.HotFix`、`Game.Editor` 和 `Game.Test` 的具名 `.asmref`，在任意父目录下都能指定编译归属。`runtime/main/<模块名>Main.cs` 和 `runtime/hotfix/<模块名>Module.cs` 各定义一个普通空类。`test/<模块名>Tests.cs` 包含一个空的 `[Test] public void Test()`，可在 Unity Test Runner 的 Edit Mode 页运行。

在 VS 和 Rider 的解决方案树中，展开 `GamePlay` 可浏览工程级生成代码，以及各模块的清单、手写代码、生成代码、资源和空目录。解决方案隐藏 `Game.Main`、`Game.Editor` 和 `Game.Test` 的独立节点。VS 在 `GamePlay` 中联合索引 Main、HotFix、Editor 和 Test 的脚本，使用 Unity 启用的包宏和对应程序集的依赖，支持跨模块查找引用。各程序集自己的 `AssemblyInfo.cs` 按原归属处理。Unity 2022 及以上使用传统工程生成器时，通过 `AssetPostprocessor` 处理 `.sln` 或 `.slnx`，`GamePlay.csproj` 仍输出 `Game.HotFix.dll`。Unity 7 启用 MSBuild 时，`Main.EntryPoint.csproj` 在生成解决方案后调用 `Packages/Shit/Editor/ProjectGeneration/GamePlay.targets`，仅为 IDE 生成 `GamePlay` 视图。由入口工程按原有四个程序集构建，保留 `.asmdef`、`.asmref` 和 DLL 名称。`Assets/Game/` 下分别在 `Core/`、`GamePlay/`、`_Gen/hotfix/` 放置默认 `Game.HotFix.asmref`，避免 Unity 7 将同级 `Assemblies/` 内的脚本重复编入 HotFix。Shit.Editor 加载后检查入口工程，并监听该文件的创建、改写和重命名。仅在缺失时补入 `GamePlay.targets` 并请求重新编译。Unity 7 使用 MSBuild 时，从 Unity 打开 C# 脚本若发现本地工程文件缺失，先恢复 SDK 配置并调用 Unity 自带的 MSBuild 生成解决方案，必要时请求重新编译，等解决方案包含 `GamePlay.csproj` 后再打开最后一次请求的脚本。Unity 2022 至 6 沿用原有打开流程。提交生成规则，Unity 工程根目录的 `Main.EntryPoint.csproj`、`global.json`、`NuGet.config` 仅保留在本地，生成的工程文件与解决方案也不提交。

右键入口支持用点分隔模块名，生成 C# 类型名时将点替换成下划线。ModuleGraph 和 YooAsset 使用同一份模块目录索引。需要从登录菜单进入时，在模块中实现属于 `Game.HotFix` 的玩法 `Scene`。

通用模块工具目录以 `Module` 开头。Unity 菜单和生成器位于 Shit 的 [Editor/ModuleTemplate](Client/Client/Packages/Shit/Editor/ModuleTemplate)，由 `Shit.Editor` 编译。各入口共用的模板原件位于 [Client/Tools/ModuleMenu/ModuleTemplate](Client/Tools/ModuleMenu/ModuleTemplate)。Unity、VS 和 Rider 创建或补全时从目标目录向上查找最近的 `Tools/ModuleMenu/ModuleTemplate/`，每次从磁盘读取模板。找不到目录时，VS 和 Rider 使用 DLL 内嵌模板，Unity 使用当前工程对应的模板目录。已有模板目录缺少所需文件时会报错。

IDE 扩展工程位于 [ModuleMenu/Project](Client/Tools/ModuleMenu/Project)，用 [Build.ps1](Client/Tools/ModuleMenu/Build.ps1) 打包。`bin/` 存放 Git 忽略的本地构建产物，`publish/` 存放随仓库提交的安装包。调整 VS 菜单时同步递增 `ProvideMenuResource` 菜单修订号和 VSIX 版本。

终端通过 [.template.config/template.json](Client/Tools/ModuleMenu/ModuleTemplate/.template.config/template.json) 识别模板。它声明 `dotnet new` 的命令名，并指定将文件名和代码里的 `ModuleSeed` 替换为输入的模块名。从仓库根目录安装后，可在任意目标目录执行创建命令。

```sh
dotnet new install "./Client/Tools/ModuleMenu/ModuleTemplate"
cd Client/Client/Assets/Game/GamePlay/Play
dotnet new unity-module -n Fishing
```

之前从旧目录安装过命令行模板的用户，重新执行上面的安装命令即可使用新路径。

### 模块清单

模块发现工具仅在 `Assets/Game/Core/` 和 `Assets/Game/GamePlay/` 中递归查找 `module.json`。两个目录内任意深度的子目录都可作为模块或模块组。普通目录仅用于组织文件，不阻断对子目录的发现。同一模块的不同程序集共用此目录、清单和资源。

| 字段 | 内容 |
| --- | --- |
| `schemaVersion` | 当前格式版本为 `2`。 |
| `name` | 模块包和模块组默认使用 `"name": ""`。缺失、为 null 或仅含空白时使用所在文件夹名，否则使用去掉首尾空白的 `name`。目录改名时默认保持 `name` 为空，同步更新依赖、资源地址和生成工具路径。 |
| `type` | 省略或填 `"module"` 表示模块包，填 `"group"` 表示模块组。组通过目录层级组织下级组和包。 |
| `displayName`、`description` | 界面显示的名称和一句话用途说明。 |
| `features`、`dependencies` | 可选。功能说明列表、直接依赖的模块标识列表。 |
| `collect` | 可选。分包后缀，如 `{"res":[".prefab"],"raw":[".bytes"]}`。留空或省略时没有直接寻址资源。 |

模块包标识全局唯一，供依赖和资源地址使用。模块归入最近一层带组清单的祖先目录，也可以独立于任何组。组可嵌套，成员由目录结构决定。不同路径的组可以同名，资源地址只包含模块包名和文件名。组只用 `schemaVersion`、`type`、`displayName` 和 `description` 即可。现有玩法归入 [Play 模块组](Client/Client/Assets/Game/GamePlay/Play/module.json)。

打开 `Shit/GraphView → ModuleGraph` 查看组及其成员。每个组用外框围住所属模块包和子组。拖动标题可移动模块包或整个模块组，子组和成员随组移动。拖动结束时按模块路径将手动偏移保存到 Unity 工程的 `Library/ModuleGraphLayout.json`，重开窗口或 Unity 后自动恢复。点击“重置布局”清除本工程保存的偏移并恢复自动排列。可平移、缩放画布，点选组或模块包查看详情。连线从提供方模块标题右侧出发，接到使用方模块标题左侧。同组模块直接相连。同一模块在所属组同侧的多条跨组依赖共用一条主线，在组框两侧的端口附近分叉或汇合。端口按组内对应模块的标题高度水平对齐，拥挤时上下错开。悬停主线高亮整束依赖，悬停分支高亮单条路线。跨组依赖逐层经过提供方各级组框的右侧出口，再逐层经过使用方各级组框的左侧入口。两端共有的祖先组内无需绕行。每个组端口单占一行，标出“提供方 → 使用方”。悬停连线或组端口行可追踪整条依赖及两端模块。点击独立线段或端口行锁定两端模块之间的完整路径，点击共用主线可从菜单选择具体依赖。再次点击同一路线或按 Esc 解除。点击详情中的关系名称可跳到对应节点。“模块详情”可收起侧栏，给画布留出空间。项目目录按 `runtime` 展示 `main`、`hotfix`，按 `assets` 展示 `res`、`raw`、`Resources`。点击子目录可定位实际文件夹。

组标题用紫色底框显示组名和描述，组框内部透明。节点和详情面板分包显示已选后缀。点击旁边的“选择引用资源”可按后缀勾选或取消引用。展开“引用资源”后，每个资源包的每种后缀各用一个边框，框内显示文件数和该类型实际收集的文件。展开文件名可查看所属包、地址、项目路径和 Unity 直接依赖。点击路径或依赖文件名可在 Project 窗口定位。节点会按内容增高或收起。

两个下拉框分别递归扫描模块的 `assets/res/` 和 `assets/raw/`，勾选后写回清单并刷新资源列表。已选但不再存在的后缀仍可取消。YooAsset 忽略的文件类型在下拉框中标出。运行 `Tools/Module/检查模块清单` 核对清单、依赖、包枚举及收集器绑定。

### 模块、资源与 UI

- 可运行示例共用 [Empty.unity](Client/Client/Assets/Game/ShareRes/Scene/Empty.unity)。登录菜单枚举 HotFix 中的具体玩法 `Scene` 子类。场景类可通过 `[DisplayName]` 提供选关页名称，通过 `[Description]` 提供操作提示。Esc 由登录导航统一处理，先关闭顶层弹窗，再按当前场景决定返回图鉴或在登录页确认退出。切场景期间忽略 Esc，退出时解绑并释放输入。在子类上用 `[Scene(AssetAddresses.Res.ShareRes.scene_Empty)]` 指定空场景，在 `OnEnter()` 中通过代码创建或实例化场景内容，挂到模块的 `root` 下。退出时解除订阅、释放自建资源并调用 `base.Dispose()`。
- 模块私有资源放入该模块的 `assets/`，按加载方式创建子目录。纯代码模块可省略 `assets/`。资源由负责加载或生成它的模块管理；其他模块使用时声明依赖。供图集打包的源图可放在 `Assets/Art/`，图集随所属模块寻址。
- `GamePlay/Play/UI/` 使用 `type: "group"`。FairyGUI 包和项目界面归 `UI/FGUI/`，`ComPkg_fui.bytes` 发布到 `assets/raw/ComPkg/`，按原始字节加载。`Items` 和 `ResPkg` 的包描述及图集分别发布到 `assets/res/Items/` 和 `assets/res/ResPkg/`，包描述通过 `TextAsset` 加载。界面字体统一存于 `FGUI/assets/res/Font/`。UGUI 预制体和精灵图集归 `UI/UGUI/assets/res/`。模块清单声明收集后缀。使用方按实际用途依赖 `FGUI`、`UGUI`、`TGUI` 中所需的模块。FGUI 和 UGUI 各自维护控件生成器，共用的生成逻辑归 `Core/EditorTools/editor/`。相机使用 `Game.UI.IsPointerOverUI` 查询屏幕位置，合并 TGUI 命中检测和 FGUI 回调。TMP 字体清理工具归 UGUI。
- 启动器保持通用，界面只展示启动状态、进度和错误信息，不包含项目名称、品牌或玩法内容。启动器在 Main 用 UI Toolkit 创建加载页，主题由 `GameStart/assets/Resources/GameTGUITheme.tss` 提供，TGUI 复用该主题，资源就绪前无需热更代码或 YooAsset。FGUI、UGUI 各保留一个 Login 示例。
- 公共界面的手写脚本放在对应界面包的 `runtime/hotfix/`，玩法专属界面随玩法模块维护。FGUI 和 UGUI 生成器直接输出控件字段，界面逻辑通过控件自身的 API 更新属性。生成器优先复用热更程序集中同名的手写脚本，缺少实现时在目标包创建。UGUI 预制体在所属包勾选 `.prefab` 收集，绑定使用 YooAsset 的实际地址。手写 `partial class` 的文件名须与 UI 类名一致，移动时保留 `.meta`。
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
- Core 的模块清单只依赖 Core 内的模块。运行时通过 Shit 的 `Game.Loader` 使用字符串地址，`Load<T>`、`LoadAsync<T>`、预制体与场景方法走 Res，`LoadRaw`、`LoadRawAsync` 走 Raw。Unity 内置资源使用 `Resources.Load`。插件实现 `IResourceProvider` 和 `IResourceLease`，GameStart 通过 `SLoader.Initialize(provider)` 注册默认资源提供器，每个加载器在构造时确定提供器。用 `HasAsset` 和 `HasRaw` 分别检查 Res 和 Raw 地址。模块清单检查和 IDE 工程生成回调归 `Packages/Shit/Editor/ModuleTemplate/`。框架通过 `ModuleResourceProvider` 校验收集规则，Core 的编辑器工具通过该接口生成资源地址。
- 资源加载器的异步加载返回 `Task` 或 `Task<T>`。资源和预制体实例由原加载器释放，普通对象由创建方销毁。加载器销毁后不再接受新请求。RawImage 和 GLoader 通过 `SetTextureAsync` 换图，传入空地址清图。控件请求状态用弱键表管理，过期结果主动释放，保留业务的 `GLoader.data`。
- `TGUI` 宏由程序集根据 `com.unity.modules.uielements` 自动定义，仅用于框架和 TGUI 模块内部。业务代码直接依赖所用 UI 模块，不加 `#if TGUI`。UI Toolkit 的屏幕界面继承 `TUI`，类名使用 `TUI` 前缀，通过 `Game.UI.Open<T>()` 或 `OpenAsync<T>()` 打开。框架按需创建共享的 `UIDocument` 和 `PanelSettings`。运行时业务界面采用 TUI，公共控件、加载遮罩与弹窗归 TGUI 模块，默认主题归 `GamePlay/Play/UI/TGUI/assets/Resources/`，使用方在清单中依赖 `TGUI`。玩法专属界面随玩法模块维护。纯代码界面在 `Binding()` 中向 `ui` 添加元素。使用 UXML 时，在模块 `assets/res/` 中放置模板，声明 `.uxml` 收集后缀并让 `url` 返回生成的资源地址，框架负责克隆模板和释放资源。装饰层可使用 `PickingMode.Ignore`，避免拦截底层交互。当前仅提供屏幕空间的 TUI。
- `UIManager` 和 `UIBase` 继承 `UIContainer`。普通根界面和子界面共用 `Open<T>`、`OpenAsync<T>`、`CloseUI`，同一容器内重复打开同类界面时，加载中的实例共享完成通知，已成功的实例直接复用。跳过已销毁、加载失败或已取消的实例，即使在失败回调中立即重试也能重新加载。UI 操作在 Unity 主线程执行，不同类型可并行加载，加载期间可以等待同一容器的其他界面，但要避免循环等待。新界面按加载完成顺序置顶。FGUI、UGUI 和 UI Toolkit 界面，无论同步还是异步打开，均在 `OnAwake()` 后启动 `OnTask()`，随后立即加载资源。`OnTask()` 用于发起数据请求等准备工作，不依赖已绑定的控件。资源就绪后执行 `Binding()`，绑定和准备任务均成功后调用 `OnEnter()`。关闭时仅取消本界面的等待，保留共享任务，回收迟到的界面实例。显示和隐藏动画分别由 `ShowAsync()` 和 `HideAsync()` 管理，`Show()` 和 `Hide()` 复用对应流程。同一界面只保留一个显示或隐藏任务。同方向重复请求共享任务，反向请求以最后一次操作为准，包括不播放动画的请求。被中断的任务取消并释放输入锁，不调用成功回调。销毁中的界面不能重新显示。动画完成回调丢失时，按预计时长加 1 秒的实际时间兜底结束，完成本次等待并释放该动画的输入锁。正常结束或切换方向时取消超时检查，迟到的回调不再生效。普通界面的延迟遮罩和超时由 `UIContainer` 统一管理，覆盖资源加载和 `OnTask`。每个实例结束等待时释放自己的遮罩请求，最后一个请求结束后隐藏遮罩。独立 3D 界面不参与。根界面由 `UIManager` 按 `HideIfOpenOtherUI` 管理上一层，子界面独立显示。`Open3D<T>` 和 `Open3DAsync<T>` 仅由 `UIManager` 提供，每次创建独立实例。
- `STask` 和 `STask<T>` 的 `IsCompleted` 表示任务已结束，成功用 `IsSucceeded` 判断。`await` 传播原异常，取消会唤醒等待者并抛出 `OperationCanceledException`。仅成功时执行的回调用 `AddEvent`，主动放弃等待但需要记录失败时用 `Forget()`。取消等待不会自动终止底层操作。
- `Game.InScene<T>(params object[])` 在切换期间忽略重复请求。场景加载完成后等待下一帧，再按顺序执行 `OnEnter()`、`OnEnterAsync()`，完成后派发 `EC_InScene`。异步准备使用返回 `STask` 的 `OnEnterAsync()`，避免 `async void`。
- 本地化使用 `Localization.Current` 读取语言、`Localization.ChangeLanguage(SystemLanguage)` 切换语言。语言包热重载调用 `Localization.ApplyLanguagePack`，与配置表重载分开。
- `GamePlay/Plugins/YooAsset/` 是项目接入 YooAsset 的模块包。`AssetPackages` 负责包的初始化和更新，`YooResourceProvider` 负责资源加载与原始文件读取。启动器提供运行模式、资源地址和进度显示，资源就绪后进入热更。直接使用这些接口或 YooAsset 编辑器工具的模块在清单中依赖 `YooAsset`。包的创建、模拟、构建、上传和地址生成共用 Main 的 `ResourcePackageName` 枚举，YooAsset 配置和接口边界使用其名称。新增包时追加枚举值，配置同名收集器包，核对资源路由、原始文件模式及平台目录。已有枚举数值用于构建工具配置，须保持稳定。
- 项目自定义 YooAsset 规则的类名统一以 `UnityWork` 开头，在收集器界面显示为 `UnityWork · …`。[自定义规则代码](Client/Client/Assets/Game/GamePlay/Plugins/YooAsset/editor/YooAssetRules.cs)

## 工具与验证

连续修改期间，先完成当前改动，只做能快速完成的检查，例如核对路径、引用和清单格式。Unity 冷导入、完整构建和全量测试等耗时校验集中到最后。用户确认这轮修改完成后，统一验证所有累积改动。

| 改动 | 相关入口与验证 |
| --- | --- |
| 增加或移动可加载资源 | 在 [YooAsset 收集设置](Client/Client/Assets/Game/GamePlay/Plugins/YooAsset/editor/AssetBundleCollectorSetting.asset) 核对收集路径、目录 GUID、分组和寻址规则。移动时保留 `.meta` 和已使用的资源地址。运行 `Tools/YooAsset Location Generator`，使用生成的 `AssetAddresses` 加载。 |
| 修改 UI 包或预制体 | 使用 `Tools/生成FGUI代码` 或 `Tools/生成UGUI代码` 将绑定写入对应 UI 模块的 `runtime/hotfix/_Gen/`。再次生成时，确认手写逻辑完好且只有一份。 |
| 移动模块或 Shader | 检查 [Shader 属性生成器](Client/Client/Assets/Game/Core/EditorTools/editor/Shaders/ShaderPropertyGenerator.cs)、[Compute Shader 生成入口](Client/Client/Assets/Game/Core/EditorTools/editor/Shaders/ComputeShaderCodeGenerator.cs)。Compute Shader 绑定从 `Res` 包实际可寻址的资源生成。对应菜单为 `Tools/Shader Property Generator` 和 `Tools/生成ComputerShader代码`。 |
| 修改场景生命周期 | 从 Init 进入模块，切出后再进入，检查相机、UI、事件订阅和资源释放。所有平台共用 [RenderPipeline.asset](Client/Client/Assets/URP/RenderPipeline.asset) 和 Ultra 画质。管线引用同目录的 `Renderer.asset` 和 `PipelineVolumeProfile.asset`，统一使用无平台前缀的名称。 |
| 修改 PB 协议 | 运行 `PB/pb_cs.bat`，将 `PB/main/` 和 `PB/hot/` 中的协议分别生成到 `GamePlay/Plugins/Protobuf/runtime/main/_Gen/pb.cs` 和 `GamePlay/Plugins/Protobuf/runtime/hotfix/_Gen/pb.cs`。通用序列化和兼容性测试在模块的 `test/` 中。 |
| 修改配置表 | Unity 使用 `Tools/生成表数据` 导出，运行中可用 `Tools/热重载配置表` 读回。客户端导表时按原配置读取 `Excel/l10n/text.csv` 的 `key` 列校验本地化引用。命令行导表入口是 `Excel/Client_luban.bat`。`GamePlay/Plugins/Luban/` 统一维护表读取、绑定、导出、热重载及通用内存测试。托管表代码生成到模块的 `runtime/hotfix/_Gen/Luban.cs`，原生表代码生成到 `runtime/main/_Gen/Luban.cs`，二进制表写入模块的 `assets/raw/`。`Native_` 和 `Bytes_` 文件名前缀分别标识原生和托管格式，使同一张表能在 Raw 包中独立寻址。 |
| 修改语言包 | 运行中通过 `Tools/热重载语言包` 单独刷新当前语言。语言包使用 `Excel/l10n/` 的 `.bat` 或 `.command`，按需发布并运行 `Client/Tools/ExcelToDB/bin/ExcelToDB.dll`（.NET 8），输出到 `Assets/Game/Core/Localization/assets/raw/`。语言包由 Raw 包的 Module 组收集。Git 忽略本地发布产物。语言 CSV 使用 UTF-8，允许 BOM。 |

项目约定只记录跨模块适用的规则。新增或修改约定时，在同一次变更中同步更新本 README 和 [unitywork-module skill](.agents/skills/unitywork-module/SKILL.md)。
