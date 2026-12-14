---
name: unitywork-module
description: 在 UnityWork 中新增、修改或迁移模块、Demo、UI 和模块资源时使用。按 Main 与 HotFix 的程序集边界安排代码，沿用项目的空场景、UI 生成器和 YooAsset 收集规则。
---

# UnityWork 模块开发

Unity 工程在 `Client/Client/`。项目代码和模块共用根 `Assets/Game/`。根下 `Assemblies/`、`_Gen/`、`Core/`、`GamePlay/`、`ShareRes/` 同级，依次存放程序集定义、工程级生成代码、跨项目共享代码、项目业务和项目共享资源。以下模块路径均相对 `Assets/Game/`，Main 和 HotFix 指程序集。

## 目录与程序集

- 只在 `Assets/Game/Core/` 和 `Assets/Game/GamePlay/` 递归发现 `module.json`。每个模块独占一个目录，在其中维护一份清单。普通目录不阻断对子目录的发现。`schemaVersion` 为 `2`，`name` 与目录名一致，`displayName` 和 `description` 用于展示。按需填写功能列表 `features` 和直接依赖的模块标识列表 `dependencies`。编辑器按约定发现模块的 `runtime/`、`editor/`、`assets/` 和 `test/`，清单省略文件列表。省略 `type` 或填写 `"module"` 表示模块包，包的 `name` 全局唯一。填写 `"group"` 表示模块组。组按路径识别，成员归入最近的祖先组，支持嵌套组和独立包。ModuleGraph 用组框围住组内模块包和子组。组框与包节点均由布局定位，禁用拖动，保留点选详情和画布平移、缩放。组只需填写类型、版本、名称和说明，资源后缀和直接依赖由模块包维护。模块引用增减时更新直接依赖列表。`Shit/GraphView → ModuleGraph` 展示清单声明的依赖关系。模块标题左侧接收依赖，右侧连接使用方。同组模块直接相连。跨组连线沿提供方所在组逐层从标题右端出组，再沿使用方所在组逐层从标题左端入组，经过每个实际跨越的组边界。每条跨组依赖独占一个端口行，标明提供方和使用方。悬停连线或组端口行可追踪整条依赖及两端模块。点击端口行可固定高亮，再次点击该行或按 Esc 解除。选择模块后可定位清单或编辑资源后缀。在“项目目录”中，`runtime` 下列出已有的 `main` 和 `hotfix`，`assets` 下列出已有的 `res`、`raw` 和 `Resources`。`Tools/Module/检查模块清单` 检查目录、清单、依赖和包配置。
- 每个模块包独占带清单的目录，GamePlay 下的玩法和界面归 `Play/`，Luban、PB 和 YooAsset 归 `Plugins/`（插件组），Camera、ProjectBuild 和 RPC.Builder 归 `Dependencies/`（依赖模块）。新模板创建 `runtime/main/`、`runtime/hotfix/`、`editor/`、`test/` 以及 `assets/res/`、`assets/raw/`、`assets/Resources/`，后续可按实际内容精简。移走最后一份内容后可删除相应目录和目录的 `.meta`，包括仅剩程序集引用的编辑器目录。模块可以只含清单。主程序集脚本放 `runtime/main/`，热更脚本放 `runtime/hotfix/`，两者内部均可按需分目录。私有资源放 `assets/` 下对应的子目录，由负责加载或生成它的模块管理。其他模块使用时声明依赖。需要通过 YooAsset 加载的全工程共享资源按类型放入 `Assets/Game/ShareRes/`。供图集打包的源图可放在 `Assets/Art/`，图集随所属模块寻址。
- `Assemblies/<程序集名>/` 分别保存四个 `.asmdef`。根目录的 `Game.HotFix.asmref` 使脚本默认编入热更程序集，更近的 `.asmref` 决定局部归属。模块的 `runtime/main/` 通过同目录的 `Game.Main.asmref` 编入 `Game.Main`。`runtime/hotfix/` 可继承 `Assets/Game/Game.HotFix.asmref`。在其他程序集边界下创建热更代码时，在 `runtime/hotfix/` 中放置具名 `Game.HotFix.asmref`。`Game.HotFix` 引用 `Game.Main`，当前程序集设置仅包含 Editor。所有 Unity 回调组件（包括代码用 `AddComponent<T>()` 挂载的 `MonoBehaviour`）以及 `ScriptableObject` 资源类型放 Main。专属 HUD 在本模块的 Main 接收 Unity 回调，HotFix 绑定绘制方法并管理状态。框架的 `Scene`、`SComponent` 和手写 UI 逻辑都可放在 HotFix。热更加载前必须运行的启动逻辑归 Main 模块。需要在 YooAsset 初始化前从 Unity Resources 加载的模块资源放入 `assets/Resources/`，迁移时同步导出路径。模块收集器跳过 `assets/Resources/`，这些文件由 Unity 随 Player 内置。
- 模块专属编辑器脚本放在所属模块的 `editor/`。目录内的 `Game.Editor.asmref` 使用 `{"reference":"Game.Editor"}`。模块专属测试放在所属模块的 `test/`，`Game.Test.asmref` 使用 `{"reference":"Game.Test"}`，测试在 Unity Test Runner 的 Edit Mode 页运行。
- 在 Unity Project、VS 解决方案资源管理器或 Rider Explorer 中右键任意可写实体文件夹，选择“创建或补全模组”。选中已有模块包时原地补缺；选中父目录或模块组时输入子模块名。补全保留已有代码、清单及程序集边界。各入口共用一份模板，生成 `module.json`、`assets/` 的三个资源子目录和四个代码目录。在 `runtime/main/`、`runtime/hotfix/`、`editor/`、`test/` 中分别创建对应的具名程序集引用 `Game.Main.asmref`、`Game.HotFix.asmref`、`Game.Editor.asmref`、`Game.Test.asmref`。`runtime/hotfix/<模块名>Module.cs` 定义无显式基类的空类，`test/<模块名>Tests.cs` 提供一个空的 NUnit `[Test] public void Test()`。VS 创建后立即把目录加入项目树。生成 IDE 解决方案时，`GamePlay` 节点集中展示工程级生成代码和各模块的清单、手写代码、生成代码、资源及空目录。解决方案隐藏 `Game.Main`、`Game.Editor` 和 `Game.Test` 的独立节点。VS 在 `GamePlay` 中联合索引 Main、HotFix、Editor 和 Test 的脚本，使用 Unity 启用的包宏和对应程序集的依赖，支持跨模块查找引用。各程序集自己的 `AssemblyInfo.cs` 按原归属处理。实际构建按 Unity 的 `.asmdef` 和 `.asmref` 分工，IDE 构建 HotFix 时引用 Unity 编译出的依赖 DLL。`GamePlay.csproj` 编译输出 `Game.HotFix.dll`。模块放入 `Assets/Game/Core/` 或 `Assets/Game/GamePlay/` 后，模块图和 YooAsset 会自动发现清单。不同程序集共用模块目录与清单，移动已有 Unity 文件或目录时保留 `.meta`。终端入口和安装方法见 [README](../../../README.md#创建-module)。
- Shit 是框架核心，按 `Packages/Shit/Runtime/`、`Editor/`、`Test/` 组织。框架编辑器工具直接归入 `Editor/` 并继承 `Shit.Editor` 程序集，无需套用玩法模块的清单和目录布局。通用模块工具目录以 `Module` 开头。创建菜单和生成器放在 `Packages/Shit/Editor/ModuleTemplate/`，模板原件放在与 ModuleMenu 同级的 `Client/Tools/ModuleTemplate/`，其中的 `.template.config/template.json` 供 `dotnet new` 识别命令和替换模块名。IDE 扩展在 `Client/Tools/ModuleMenu/Project/` 中维护，打包时嵌入同一份模板。工具的 `bin/` 存放 Git 忽略的本地构建产物，同级 `publish/` 存放随仓库提交的安装包。调整 VS 菜单时同步递增 `ProvideMenuResource` 的菜单修订号和 VSIX 版本，并重新打包。
- 场景的灯光、相机、初始化和专属数据由所属模块管理。项目共用的辅助操作放 `GamePlay/Util/`，跨项目复用的辅助操作放 `Core/Util/`。创建对象、设置父节点等简单操作直接调用 Unity API。多个玩法共用的独立功能可以建成单独的模块。通用数学运算归 maths。通用实体移动逻辑、属性枚举 `KType` 和来源枚举 `KSource` 由 `Core/MoveStyle/runtime/hotfix/` 统一维护，编入 `Game.HotFix`。使用这些枚举或移动组件的模块在清单中声明对 `MoveStyle` 的依赖。`Shit.Runtime` 提供通用数值组件 `KVComponent`，使用方直接调用组件，在整数参数处转换枚举。地图尺寸、平衡参数和玩法判定归所属玩法。
- `Core/module.json` 将 `Core/` 声明为模块组，管理跨项目共享的模块包。通用功能接受调用方提供的输入。项目表结构、协议消息、业务数据和初始场景选择归 `GamePlay/` 的所属模块。Luban 表和 PB 协议的生成代码按编译归属写入各自模块的 `runtime/main/_Gen/` 或 `runtime/hotfix/_Gen/`。资源地址类 `AssetAddresses` 写入 `GamePlay/Plugins/YooAsset/runtime/hotfix/_Gen/`。工程级配置访问与 Shader 绑定写入 `Assets/Game/_Gen/hotfix/`。Core 测试使用内存数据或测试契约，覆盖通用行为，使其在更换项目表和协议后仍可独立运行。生成目录由工具维护，需要变更时修改输入或生成器并重新生成。图窗口入口为 `Shit/GraphView`。`WorldGraph` 展示运行中的 World 实例，`ModuleGraph` 展示模块关系和资源。窗口和共用样式放在 `Packages/Shit/Editor/GraphView/`。两个页签均编入 `Shit.Editor`，实现放在各自的同名子目录。`ModuleGraph/` 负责清单扫描、依赖展示和资源后缀编辑。`GamePlay/Plugins/YooAsset/editor/` 提供按 YooAsset 收集规则生成的资源预览。

## 场景与 UI

- 可运行示例共用 `Assets/Game/ShareRes/Scene/Empty.unity`。在 HotFix 定义 `Scene` 子类并标记 `[Scene(AssetAddresses.Res.ShareRes.scene_Empty)]`。在 `OnEnter()` 中通过代码创建或实例化场景内容，挂到模块的 `root` 下。退出时解除订阅、释放自建资源并调用 `base.Dispose()`。
- 启动场景固定在 `Assets/Game/Init.unity`，Build Settings 保留该入口。登录菜单枚举 HotFix 中的具体玩法场景。场景类可通过 `[DisplayName]` 提供选关页名称，通过 `[Description]` 提供操作提示。图鉴统一处理 Esc 返回，新增玩法可直接复用。修改生命周期后，验证进入、切出、再次进入时的相机、UI、订阅和资源释放。
- `GamePlay/Play/UI.Play/` 是 UI 模块组，清单填写 `type: "group"`，其直属模块包为 `FGUI/` 和 `UGUI/`。FairyGUI 项目界面和发布资源归 `FGUI/`，`ComPkg_fui.bytes` 发布到 `assets/raw/ComPkg/`，按原始字节加载。`Items` 和 `ResPkg` 的包描述及图集分别发布到 `assets/res/Items/` 和 `assets/res/ResPkg/`，包描述通过 `TextAsset` 加载。界面字体统一存于 `FGUI/assets/res/Font/`。UGUI 项目界面、预制体和精灵图集归 `UGUI/`。由叶包管理 `assets/` 和收集后缀，使用方按实际用途声明对 `FGUI`、`UGUI` 或两者的依赖。`Core/UI.Core/` 维护跨项目复用的控件绑定、输入检测和生成算法。
- 公共界面的手写脚本放在对应界面包的 `runtime/hotfix/`，玩法专属界面随玩法模块维护。FGUI 和 UGUI 生成器直接输出控件字段，界面逻辑通过控件自身的 API 更新属性。生成器优先复用热更程序集中同名的手写脚本，缺少实现时在目标包创建。UGUI 预制体在所属包勾选 `.prefab` 收集，绑定使用 YooAsset 的实际地址。
- 热更前使用的加载界面及其 FairyGUI 发布目标归 Main 启动器的 `assets/Resources/`。启动器加载热更程序集并调用 `Program.Main`，负责程序集导出和 HybridCLR 的 AOT 元数据集成。热更入口固定在 `Core/Program.cs`。模块在 `EC_GamePreview` 完成启动准备，准备完成后由 `EC_GameStart` 触发首个场景等启动行为。
- 使用 `Tools/生成FGUI代码` 或 `Tools/生成UGUI代码` 更新对应 UI 模块 `runtime/hotfix/_Gen/` 下的绑定。两套工具按文件名递归扫描 `Assets/Game/` 下属于 `Game.HotFix` 的脚本，缺少同名脚本时才创建默认逻辑。手写 `partial class` 的文件名须与 UI 类名一致，移动时保留 `.meta`。

`Core/RPC.Core/` 提供 Unity 工作进程与命令契约。`GamePlay/Dependencies/RPC.Builder/` 依赖 `RPC.Core` 和 `YooAsset`，负责项目的资源包构建与上传。两个模块的 Unity 代码均编入 `Game.Editor`。独立 Web 服务和构建机服务位于 `Client/Tools/RPC/`。

## 资源与工具

- `Res` 和 `Raw` 两个包的 `Module` 组各以 `Assets/Game/` 为唯一收集根，分别收集已识别模块的 `assets/res/` 和 `assets/raw/`。UGUI 共享图标按图集寻址，通过图集按精灵名加载。
- `Res` 包的 `ShareRes` 组按类型配置七个收集器。收集根分别为 `Assets/Game/ShareRes/` 下的 `UI/`、`Texture/`、`Model/`、`Config/`、`Scene/`、`Other/` 和 `Shader/`，对应地址前缀依次为 `UI_`、`Texture_`、`model_`、`config_`、`scene_`、`other_` 和 `shader_`。前缀后接去掉最后一个扩展名的文件名。同一类型内的可寻址文件名须唯一。通过生成的 `AssetAddresses.Res.ShareRes` 引用。
- `module.json` 的 `collect` 使用 `res`、`raw` 两份独立的后缀数组，分别递归作用于对应目录。后缀带点、忽略大小写，每种只填一次。省略或留空时没有直接寻址入口。模块节点和详情面板直接显示全部已选后缀，通过旁边的“选择引用资源”下拉框独立勾选各自目录中出现的后缀，勾选后立即写回清单。紫色标题底框显示组名和描述，组框内部透明。展开的资源列表按包和后缀分组，每组以独立边框围住类型标题、数量和对应文件。已消失的后缀可取消。YooAsset 忽略规则仍生效。旧版清单可读取，编辑后缀会写回分包配置。 WorldGraph 与 ModuleGraph 共用节点和分区样式，资源选择、展开和节点高度要一起验证。
- 模块按目录选择资源包。`assets/res/` 中匹配 `collect` 的文件归 YooAsset `Res`，`assets/raw/` 中匹配的文件归 `Raw`。迁移现有资源时，按原 YooAsset 收集目录保留包归属，并同步发布工具和加载代码。同一后缀可在两个包中使用。Unity 会将 `Resources/` 目录中的文件随 Player 内置，模块收集器在两棵目录树中也会跳过嵌套的 `Resources/`。预制体等资源的依赖随包收集。
- `GamePlay/Plugins/YooAsset/` 是项目接入 YooAsset 的模块包。`runtime/main/AssetPackages.cs` 管理包的初始化、更新和原始文件读取。启动器提供运行模式、资源地址和进度显示，资源就绪后进入热更。直接使用这些接口或 YooAsset 编辑器工具的模块在清单中依赖 `YooAsset`。包的创建、模拟、构建、上传和地址生成共用 Main 的 `ResourcePackageName` 枚举。新增包时追加枚举值，配置同名 YooAsset 包，核对资源路由、原始文件模式及平台目录。已有枚举数值用于构建工具配置，须保持稳定。
- 模块资源地址格式为 `Module_<模块名>_<文件名>`，文件名去掉最后一个扩展名。同一包、同一模块内的可寻址文件名须唯一，范围包括该模块的所有资源子目录。移动资源时保留 `.meta`。修改清单或移动资源后运行 `Tools/YooAsset Location Generator`，核对两个包的收集结果并更新 `AssetAddresses` 调用方。发布新地址时，以同一版本构建资源清单和引用这些地址的热更代码。
- 项目自定义 YooAsset 规则的类名以 `UnityWork` 开头，收集器显示名以 `UnityWork · ` 开头。改名时同步更新 `Assets/Game/GamePlay/Plugins/YooAsset/editor/AssetBundleCollectorSetting.asset` 中的绑定。
- Shader、Compute Shader 和 HLSL 源文件按功能放进所属模块的 `assets/res/`。跨模块使用 HLSL 时，引用方在清单中声明对提供方的依赖。只通过 `#include` 或 Shader Graph 自定义函数引用的源文件由 Unity 在导入时解析，无需为它们配置直接寻址。
- 移动模块或 Shader 时核对生成器、导出工具使用的路径。Compute Shader 绑定从 `Res` 包的可寻址资源生成，执行 `Tools/生成ComputerShader代码` 后编译验证。
- 所有平台共用一份 URP 管线和 Ultra 画质。`Assets/URP/` 下的 `RenderPipeline.asset`、`Renderer.asset`、`PipelineVolumeProfile.asset` 使用无平台前缀的名称。模块有专属环境效果时沿用项目管线。
- `PB/pb_cs.bat` 将 `PB/main/` 和 `PB/hot/` 中的协议生成到 `GamePlay/Plugins/PB/runtime/main/_Gen/pb.cs` 和 `GamePlay/Plugins/PB/runtime/hotfix/_Gen/pb.cs`。通用序列化和兼容性测试放在该模块的 `test/`。
- Luban 和 ExcelToDB 都通过 `dotnet` 运行 DLL。Unity 的 `Tools/生成表数据` 只导出配置表，运行时使用 `Tools/热重载配置表` 只刷新配置表。语言包由独立语言工具导出，使用 `Tools/热重载语言包` 刷新当前语言。客户端导表时按原配置读取 `Excel/l10n/text.csv` 的 `key` 列校验本地化引用。命令行导表入口是 `Excel/Client_luban.bat`。`GamePlay/Plugins/Luban/` 统一维护表读取、绑定、导出、热重载和通用内存测试。托管表代码生成到模块的 `runtime/hotfix/_Gen/Luban.cs`，原生表代码生成到 `runtime/main/_Gen/Luban.cs`，二进制表写入模块的 `assets/raw/`。`Native_` 和 `Bytes_` 文件名前缀分别标识原生和托管格式，使同一张表能在 Raw 包中独立寻址。ExcelToDB 使用 .NET SDK 按需发布 `net8.0`，Windows 与 macOS/Linux 的导表脚本使用同一份源码，DLL 统一发布到 `Client/Tools/ExcelToDB/bin/ExcelToDB.dll`。各脚本沿用这个入口，发布目录独立于构建配置和目标框架版本，由 Git 忽略。语言 CSV 使用 UTF-8，允许 BOM。语言包输出和热重载都使用 `Assets/Game/Core/Language/assets/raw/`，由 Raw 包的 Module 组收集。

## 验证时机

连续修改期间，先完成当前改动，只做能快速完成的检查，例如核对路径、引用和清单格式。Unity 冷导入、完整构建和全量测试等耗时校验集中到最后。用户确认这轮修改完成后，统一验证所有累积改动。

项目约定只记录跨模块适用的规则。新增或修改约定时，在同一次变更中同步更新本 skill 和[项目 README](../../../README.md)。
