# UnityWork

Unity 工程在 [Client/Client](Client/Client)。启动场景固定在 [Assets/Game/Init.unity](Client/Client/Assets/Game/Init.unity)，打开后点 Play，从登录菜单选择玩法。模块开发规则只维护一份，放在 Codex 可自动发现的项目技能目录。其他工具也可以从这里打开。[unitywork-module skill](.agents/skills/unitywork-module/SKILL.md)

## 工具环境

各工具工程独立维护环境检测和安装脚本，只在同一工程内复用。Luban 的检测脚本放在 `Excel/ps`，更新第三方目录时保留。

日常使用直接运行各工具的启动脚本。Windows 缺少依赖时通过 WinGet 安装，验证成功后继续原任务。缺少 WinGet 时先安装 [应用安装程序](https://aka.ms/getwinget)。首次安装或还原依赖需要联网，系统可能要求管理员授权。

- 跨平台桌面启动器见 [Updater](Client/Tools/Updater/README.md)，使用 .NET 11 SDK 独立构建。
- 构建服务、ExcelToDB、模块生成器和 PB 统一使用 .NET 11 SDK。Luban 优先使用 .NET 11 运行时，缺失时安装同一个 SDK。只有 Luban 启动或导表失败才按需安装 .NET 8 运行时并重试一次。两次分别生成到临时目录，成功后才合并和写入。
- HTTP/FTP 启动时检查 Node.js 18 或更高版本，缺失时安装 LTS。Git、Unity 及平台组件、IDE 插件开发环境需另装。
- macOS 的 构建服务和语言工具通过 .command 启动，缺少兼容环境时使用微软的 dotnet-install.sh 安装 SDK 到当前用户的 ~/.dotnet。

## 框架特性

- **启动与热更新。** [GameStart](Client/Client/Assets/Game/Project/GameStart/README.md) 管理启动流程，框架通过有序事件通知模块初始化和释放。
- **对象和组合系统。** Shit.Runtime 的 `World` 管理对象树。玩法可以在 `SObject` 上组合 `SComponent`，通过进入、变更和退出系统处理符合组件条件的对象。事件和计时器驱动场景逻辑。编译时，IL 后处理器会给符合条件的组件属性 setter 注入 `SetChangeFlag()`；直接写字段或修改集合内容时，由玩法代码在需要时显式通知变更。[组件变更处理器](Client/Client/Packages/Shit/Editor/ILPostProcessor/SetChangePostProcessor.cs)
- **玩法生命周期。** `Game.InScene<T>()` 切换场景。每个框架 `Scene` 有自己的根对象、数据和资源加载器，退出时释放场景资源。模块可以跨 Main 和 HotFix 组织。
- **编辑器观察。** 打开 `Shit/GraphView`，在 `WorldGraph` 查看运行中的 World 实例、对象树和组件，在 `ModuleGraph` 查看模块清单、依赖和资源。模块页在编辑模式下也能使用。
- **UI、资源和数据。** FairyGUI 与 UGUI 都有代码绑定生成器。YooAsset 从模块清单和共享收集器生成寻址常量。Luban、ExcelToDB 和协议生成工具分别维护配置表、语言数据及消息代码。

## 目录约定

框架公共模块保存在嵌入包 [Packages/shit.modules/](Client/Client/Packages/shit.modules)。其余项目目录 `GamePlay/` 和 `Project/` 相对 `Assets/Game/`。表中 `<模块包>` 指 `Packages/shit.modules/LocalModules/`、`Packages/shit.modules/RemoteModules/<仓库名>/` 或 `Assets/Game/` 下含 `module.json` 的目录。新模板创建 `runtime/`、`assets/`、`editor/` 和 `test/`。`runtime/` 下区分 `core/`、`main/` 与 `hotfix/`，`assets/` 下区分 `res/`、`raw/` 与 `Resources/`，实际开发时可删除用不到的目录及其 `.meta`。

| 位置 | 放什么 |
| --- | --- |
| `GamePlay/` | 玩法模块组，直接包含 Camera、Scene 和 UI。各模块组维护 `module.json`。 |
| `Packages/shit.modules/LocalModules/Plugins/` | 插件组，包含 Luban、Protobuf、HybridCLR 和 YooAsset。 |
| `Project/` | 项目组，包含 GameStart、BuildTools 和 DebugTools。 |
| `Packages/shit.modules/RemoteModules/<仓库名>/` | 存放从 Git 安装的模块，按仓库名分目录。版本切换和移除仅操作远程模块。 |
| `Packages/shit.modules/LocalModules/` | 存放本地维护的模块和模块组清单。核心算法和测试应能在另一项目独立使用。表结构、协议消息与语言包随对应模块维护。 |
| `<模块包>/runtime/main/_Gen/`、`<模块包>/runtime/hotfix/_Gen/` | Luban 表和 PB 协议的生成代码随所属模块存放，分别编入 `Game.Main` 和 `Game.HotFix`。 |
| `Plugins/YooAsset/runtime/hotfix/_Gen/` | 存放资源地址类 `AssetAddresses`。生成代码通过修改输入或生成器重新生成。 |
| `<模块包>/runtime/core/` | 核心扩展，通过具名 `Shit.Runtime.asmref` 编入框架程序集。 |
| `<模块包>/runtime/main/` | 主程序集代码，通过 `runtime/main/Game.Main.asmref` 编入 `Game.Main`。 |
| `<模块包>/runtime/hotfix/` | 热更程序集代码，包括玩法入口、规则、状态与手写 UI。可继承 `Packages/shit.modules/` 或三个项目模块组根目录下的 `Game.HotFix.asmref`，也可在此单独指定。 |
| `<模块包>/editor/` | 模块专用编辑器脚本。`Game.Editor.asmref` 的 `reference` 填写程序集名 `Game.Editor`。 |
| `<模块包>/test/` | 模块专属的 Edit Mode 测试。通用模块测试在内存中创建输入或测试契约，覆盖读取、边界或格式兼容行为。`Game.Test.asmref` 的 `reference` 填写程序集名 `Game.Test`。 |
| `<模块包>/module.json` | 一个模块一份清单，记录功能、依赖和资源收集规则。 |
| `<模块包>/assets/res/` | YooAsset `Res` 包加载的资源，例如预制体、材质和字体。 |
| `<模块包>/assets/raw/` | YooAsset `Raw` 包按原始文件加载的资源，例如配置表、语言 CSV 和热更 DLL 的 `.bytes` 文件。 |
| `<模块包>/assets/Resources/` | Unity 随 Player 内置的资源，使用 `Resources.Load` 等 Unity API 加载。 |
| 辅助代码 | 模块内部辅助代码放在所属模块的 `Util/`，跨项目独立功能归 `Packages/shit.modules/LocalModules/` 模块，框架通用的 Unity 扩展归 `Packages/shit.modules/LocalModules/UnityFramework/runtime/core/Util/`。场景的灯光、相机配置和专属数据跟随各自模块。 |
| `GamePlay/Scene/` | 场景模块组，每个场景独立维护模块清单、代码与资源。 |
| `GamePlay/Camera/` | GamePlay 组直属的共用相机模块。 |
| `GamePlay/UI/` | UI 模块组，包含 `FGUI/`、`UGUI/` 和 `TGUI/` 三个直属模块包。 |
| `Assets/ShareAssets/` | 共享资源先按包分为 `res/` 和 `raw/`，再按类型存放。 |
| `Packages/Shit/` | 框架核心，按 `Runtime/`、`Editor/` 和 `Test/` 组织。框架窗口、创建菜单和模板工具都归 `Editor/`。 |
| `Packages/Shit/Editor/GraphView/` | 框架图窗口和共用节点样式。`WorldGraph/` 展示运行中的 World 实例，`ModuleGraph/` 扫描模块清单、展示依赖并支持编辑资源后缀。两个页签都编入 `Shit.Editor`。`Plugins/YooAsset/editor/` 提供按 YooAsset 收集规则生成的资源预览。 |
| `Assets/Game/Assemblies/Game.Main/` | 保存 `Game.Main.asmdef`。 |
| `Packages/shit.modules/Assemblies/<程序集名>/` | 分别保存 `Game.HotFix`、`Game.Editor` 和 `Game.Test` 的 `.asmdef`。各代码根目录的 `Game.HotFix.asmref` 为普通脚本指定默认程序集。 |

### Main 与 HotFix 怎么选

脚本继承所在目录或最近祖先目录的 `.asmref` 或 `.asmdef`。`Game.HotFix` 引用 `Game.Main`，保持 Any Platform。Native 保留 Game.HotFix。Assembly 按目标平台的脚本后端分流。CoreCLR 使用 Unity 的 Player 编译接口导出热更 DLL，构建主包时过滤 Game.HotFix，运行时直接加载，不需要 HybridCLR 或 AOT 补充元数据。IL2CPP 热更使用 HybridCLR 生成 AOT 补充元数据和热更 DLL，并由其过滤器剔除 Game.HotFix。构建期间不修改 asmdef，不使用 Library/ScriptAssemblies 的编辑器 DLL 作为热更产物。Unity 回调组件（包括通过 `AddComponent<T>()` 挂载的组件）、场景和预制体引用的组件、`ScriptableObject` 资源类型放入 `Game.Main`。玩法状态与手写 UI 默认归 `Game.HotFix`。

多个玩法共用的独立功能可拆成单独模块。跨项目共享模块只能依赖通用模块，业务数据和具体配置由项目传入。

热更加载前必须运行的启动代码放在 Main 模块。启动界面若要在 YooAsset 初始化前通过 Unity `Resources` 加载，资源放入该模块的 `assets/Resources/`，并将对应的资源导出工具指向同一目录。模块收集器跳过 `assets/Resources/`，这些文件由 Unity 随 Player 内置。

### 创建 Module

在 Unity 的 Project 窗口、Visual Studio 的解决方案资源管理器或 Rider 的 Explorer 中，右键“创建模组”会在所选目录下按输入的名称创建新模块，遇到同名目录时停止。右键“补全模组”按最近的 `module.json` 识别模块包，在模块根目录补全整套模板，在 `runtime`、`assets`、`editor`、`test` 或其模板子目录只补齐所选子树。保留已有文件和程序集归属，模块组及非模板目录不能补全。Unity 菜单随 Shit 框架提供，支持 `Assets`、嵌入包和本地包。

| IDE | 安装方式 |
| --- | --- |
| Visual Studio 2022 17.14 或 2026（Windows x64） | 安装或更新 [UnityWork.ModuleMenu.vsix](Client/Tools/ModuleMenu/publish/UnityWork.ModuleMenu.vsix) 后重开 VS。创建后可立即在解决方案资源管理器中展开新模块。 |
| Rider 2024.3 及以上 | 打开 Settings → Plugins → 齿轮 → Install Plugin from Disk，选择 [UnityWork.ModuleMenu-Rider.zip](Client/Tools/ModuleMenu/publish/UnityWork.ModuleMenu-Rider.zip)。生成器使用 PATH 中的 `dotnet` 和 .NET 11 运行时。 |

新建时在选定目录下创建 `<模块名>/`，包含 `module.json` 和 `assets/res/`、`assets/raw/`、`assets/Resources/` 三个资源目录。模板在 `runtime/core/`、`runtime/main/`、`runtime/hotfix/`、`editor/`、`test/` 中分别放置指向 `Shit.Runtime`、`Game.Main`、`Game.HotFix`、`Game.Editor` 和 `Game.Test` 的具名 `.asmref`，在任意父目录下都能指定编译归属。`runtime/core/<模块名>Core.cs`、`runtime/main/<模块名>Main.cs` 和 `runtime/hotfix/<模块名>Module.cs` 各定义一个普通空类。`test/<模块名>Tests.cs` 包含一个空的 `[Test] public void Test()`，可在 Unity Test Runner 的 Edit Mode 页运行。

在 VS 和 Rider 的解决方案树中，展开 `GamePlay` 可浏览各模块的清单、手写代码、生成代码、资源和空目录。解决方案隐藏 `Game.Main`、`Game.Editor` 和 `Game.Test` 的独立节点。VS 在 `GamePlay` 中联合索引 Main、HotFix、Editor 和 Test 的脚本，使用 Unity 启用的包宏和对应程序集的依赖，支持跨模块查找引用。各程序集自己的 `AssemblyInfo.cs` 按原归属处理。Unity 2022 及以上使用传统工程生成器时，通过 `AssetPostprocessor` 处理 `.sln` 或 `.slnx`，`GamePlay.csproj` 仍输出 `Game.HotFix.dll`。Unity 7 启用 MSBuild 时，`Main.EntryPoint.csproj` 在生成解决方案后调用 `Packages/Shit/Editor/ProjectGeneration/GamePlay.targets`，仅为 IDE 生成 `GamePlay` 视图。由入口工程按原有四个程序集构建，保留 `.asmdef`、`.asmref` 和 DLL 名称。分别在 `Packages/shit.modules/`、`Assets/Game/GamePlay/`、`Assets/Game/Project/` 放置默认 `Game.HotFix.asmref`。包内四个程序集各自由对应的 .asmdef 划定边界。Shit.Editor 加载后检查入口工程，并监听该文件的创建、改写和重命名。仅在缺失时补入 `GamePlay.targets` 并请求重新编译。Unity 7 使用 MSBuild 时，从 Unity 打开 C# 脚本若发现本地工程文件缺失，先恢复 SDK 配置并调用 Unity 自带的 MSBuild 生成解决方案，必要时请求重新编译，等解决方案包含 `GamePlay.csproj` 后再打开最后一次请求的脚本。Unity 2022 至 6 沿用原有打开流程。提交生成规则，Unity 工程根目录的 `Main.EntryPoint.csproj`、`global.json`、`NuGet.config` 仅保留在本地，生成的工程文件与解决方案也不提交。

右键入口支持用点分隔模块名，生成 C# 类型名时将点替换成下划线。ModuleGraph 和 YooAsset 使用同一份模块目录索引。需要从登录菜单进入时，在模块中实现属于 `Game.HotFix` 的玩法 `Scene`。

同一工具目录内的入口可以共用实现。不同工具目录各自维护启动和运行代码，不依赖其他工具目录或 Tools 根目录的公共启动脚本。

通用模块工具目录以 `Module` 开头。Unity 菜单和生成器位于 Shit 的 [Editor/ModuleTemplate](Client/Client/Packages/Shit/Editor/ModuleTemplate)，由 `Shit.Editor` 编译。各入口共用的模板原件位于 [Client/Tools/ModuleMenu/ModuleTemplate](Client/Tools/ModuleMenu/ModuleTemplate)。Unity、VS 和 Rider 创建或补全时从目标目录向上查找最近的 `Repository.config`，读取其中的 `Tools`，再定位 `ModuleMenu/ModuleTemplate/`，每次从磁盘读取模板。找不到目录时，VS 和 Rider 使用 DLL 内嵌模板，Unity 使用当前工程对应的模板目录。已有模板目录缺少所需文件时会报错。

Shit 的 Runtime 目录直接按功能组织，Game.cs 和公共入口放在根目录。模块的 runtime/core 仍用于通过具名 asmref 扩展 Shit.Runtime。核心初始化、事件、计时器、对象管理和帧更新入口由 `Packages/Shit/Runtime/Game.cs` 的 `partial Game` 直接提供。核心工具和测试不依赖具体场景实例。

模块需要扩展框架核心时使用 `runtime/core/`，用具名 `Shit.Runtime.asmref` 编入 `Shit.Runtime`。模板默认生成该目录，无需扩展核心时可删除。核心扩展可通过 `partial Game` 提供入口，框架主文件不直接引用可选模块类型。生命周期复用框架的 `[Event]` 静态事件处理方法，顺序值越小越先执行。`runtime/core/` 在 GamePlay 工程树中作为浏览项显示，在 Shit.Runtime 工程树中隐藏，编译仍由 Shit.Runtime 负责。

配置文件已定义的默认值，代码和脚本直接读取，不再硬编码一份作为兜底。

仓库根的 `Repository.config` 保存通用配置。使用 UTF-8 无 BOM，每行一个唯一的 `Key=Value`，等号两侧不留空格，注释行以 `#` 开头。工具从脚本、工程或操作目标目录向上查找最近的 `Repository.config`，以文件所在目录为配置根目录，不要求存在 `.git` 或 `.svn`。通用读取类放在 `Packages/Shit/Editor/Util/RepositoryConfig.cs`，普通值用 `RepositoryConfig.Read`，目录用 `GetPath`。ExcelToDB.csproj 和 ModuleMenu/Project/ModuleTemplate.props 各自向上查找最近的 Repository.config，编译时无需 .git 或 .svn。单独复制工具目录时，可用 -p:RepoClient=绝对路径 指定含所需源码的 Unity 工程。Client、Tools、Excel、PB 相对仓库根，路径统一用正斜杠。模块目录不写入仓库配置。外部导出工具在 Client 的 Assets 和 Packages 下按目录名和 module.json 定位 Luban、Protobuf、Localization、Serialization，按 `Repository.config` 的 `ModuleScanExclude` 跳过 Assets 下指定的一级目录（目录名用英文逗号分隔，逗号两侧不加空格，留空或省略则全部扫描，Packages 不受影响），缺失或重名时停止。语言包导出脚本通过 ExportLanguage 启动导出。ExcelToDB 使用同一份模块清单定位源码和 assets/raw 输出目录。ModuleMenu 编译时按 Packages 下 package.json 的 name 定位 com.shit.game。跨目录工具通过配置定位，移动目录时同步调整对应键。

IDE 扩展工程位于 [ModuleMenu/Project](Client/Tools/ModuleMenu/Project)，用 [Build.ps1](Client/Tools/ModuleMenu/Build.ps1) 打包。`bin/` 存放 Git 忽略的本地构建产物，`publish/` 存放随仓库提交的安装包。调整 VS 菜单时同步递增 `ProvideMenuResource` 菜单修订号和 VSIX 版本。

终端通过 [.template.config/template.json](Client/Tools/ModuleMenu/ModuleTemplate/.template.config/template.json) 识别模板。它声明 `dotnet new` 的命令名，并指定将文件名和代码里的 `ModuleSeed` 替换为输入的模块名。从仓库根目录安装后，可在任意目标目录执行创建命令。

```sh
dotnet new install "./Client/Tools/ModuleMenu/ModuleTemplate"
cd Client/Client/Assets/Game/GamePlay
dotnet new unity-module -n Fishing
```

之前从旧目录安装过命令行模板的用户，重新执行上面的安装命令即可使用新路径。

### 模块来源与检查

模块包的 `version` 使用三段数字，新建默认 `1.0.0`。组不需要版本。直接依赖写入 `dependencies`，仓库内容通过正常 Git 提交维护，无需额外发布或远程索引。

首次使用 ModuleGraph 时，点击左侧“安装 Modules”创建嵌入包、模块组、配置及 Game 程序集。已有包缺少文件时使用“补全 Modules”。旧版 `Modules/` 目录会按安装记录迁移，保留 .meta 和已有配置，遇到目标冲突时停止。文件齐全但 Unity 尚未注册时，可点击“重新注册 Modules”。仅浏览或保存 Git 来源不会触发包安装。

模块版本采用 `x.y.z`，每个模块独立递增。功能重构递增 `x`，修改或删除已有接口递增 `y`，新增接口或修复 Bug 递增 `z`。同一次发布涉及多类变更时，只递增最高级别一次，低位归零。Shit 框架独立使用相同的版本递增规则。用户要求 AI 提交并推送时，除非明确跳过发布，否则自动核对暂存范围与各自上次标签以来的变更，为有实质变更的框架和模块分别发布版本，无需另行要求。首次发布以清单版本为基准。同步框架 package.json 和模块 module.json，仅提交授权内容与对应版本更新，原子推送分支及 Shit/vx.y.z 和 `<模块名>/vx.y.z` 标签并核验远端。仅改文档、无变更或已删除的模块不发新版。不得覆盖已有标签。

本地可写模块使用 `<模块名>/v<主版本.次版本.修订号>` 标签独立发布，例如 `Socket/v1.0.1`。手动发布时，先在 Git 工具中提交并推送，再从模块详情选择“发布版本”，输入版本号并确认标签。要求模块工作目录干净、HEAD 与 origin 同名分支一致。发布前同步模块清单的 version 与目标版本。发布工具在版本不一致时经确认仅提交该模块的 module.json，原子推送分支与标签，保留其他暂存文件。版本一致时只推送标签，不覆盖已有标签。刷新 Git 来源后只列出该模块的版本标签，安装旧标签时同步下载副本的清单版本。安装记录保存标签版本和实际提交号，其他依赖不会继承该版本号。

在 `Shit/GraphView → ModuleGraph` 左侧的“模块来源”面板管理多个 Git 仓库，可拖动调宽或收起。非空地址默认参与扫描，可指定分支和仓库内目录，本地安装包、依赖包和 Git 目录中未安装的模块共用一棵树，同名已安装项优先展示本地记录。已配置来源时默认收起 Git 列表。点击“Git 仓库 · 展开”，可直接编辑地址，在地址标题右侧单独刷新或确认移除来源。移除来源保留已安装模块。本地模块放在 LocalModules，Git 下载的模块放在 RemoteModules/<仓库名>/，同一仓库的不同子目录共用仓库文件夹。仅按安装记录匹配来源，不用同名模块推断。刷新后在模块详情选择分支、标签或输入完整提交号，确认后安装或切换同目录受管模块。切换会备份原目录和 .meta 到 Library/ModuleManager/Changes，保留安装身份和已有依赖版本，补齐缺失依赖。刷新只更新选中的仓库，其他仓库继续使用缓存。打开窗口和刷新画布只读取本地清单及 `Library/ModuleManager/Repositories/` 内按完整地址隔离的目录缓存，拉取失败继续使用上次缓存。安装时按需下载选定版本的文件。展开、收起和复制结果位于更多菜单。模块按组层级缩进，同层模块名称对齐，未安装的模块保留空白图标位。组内数量包含子组的模块。左侧列表和画布共用模块与模块组选择。选中本地条目后联动高亮，右侧集中显示详情、包操作和根目录定位。左侧显示模块标识。勾选表示安装包，分支表示依赖包，未安装的模块不显示图标。右侧“依赖”列出所需模块，“被依赖”列出本地使用它的模块。画布缩放时自动调整模块与组的标题字号。模块归入最近的上级组，普通目录不单独显示。参照 NuGet 的配置分工，`Packages/shit.modules/package.json` 只描述 Unity 包。Git 来源保存在 `Packages/shit.modules/Modules.config` 的 `configuration/moduleSources` 下，每个 `add` 节点使用 `url`。每个仓库只填一个地址，如 `https://github.com/huangjunxiang1/UnityWork.git?path=/Client/Client/Packages/shit.modules#main`。`?path=/目录` 和 `#分支` 均可省略，旧配置的 `root`、`branch` 在读取时合并。编辑后按回车或移开焦点保存，来源的增删随项目提交。框架不写死仓库地址，不使用 EditorPrefs 保存来源，地址中不要包含凭据。分支留空读取 HEAD。本地绝对路径直接读取已有 Git 对象，HTTPS、SSH 和本地 file URL 使用 `Library/ModuleManager/Repositories/` 的裸仓库缓存。远端需要支持 Git 协议 v2 的部分克隆，否则停止扫描。扫描只获取最新提交、目录树和匹配的清单内容，不检出工作树。

- **下载安装** 按扫描时的提交下载选定模块和缺失依赖，保留源码和资源的 .meta。同名依赖优先选同一仓库，无法唯一确定时先单独安装。确认前请核对代码来源，Unity 会编译导入的编辑器脚本。
- **安装包** 由用户直接保留，已有通用模块没有安装记录时也按安装包保护。**依赖包** 可设为安装包。“移除”前的分支图标表示仍有本地引用。移除直接安装记录后，其他安装包、项目或外部包仍需要的模块会转为依赖包。
- **移除** 仅适用于 Packages/shit.modules/Modules 中不再需要的模块，并列出连带移出的依赖。确认后移到 Library/ModuleManager/Changes，删除 Library 也会删除这些备份。项目和外部包中的同名模块不会被覆盖。
- 安装记录位于 Modules.config 的 configuration/modules 下。add 节点的 id 是模块标识，direct 表示是否直接安装，下载时另存来源、提交和清单路径。只修改启用状态不会重新下载。

Git 来源目录留空时自动查找仓库中 Unity 工程的 `Packages/<包名>/` 和 `Assets/`，兼容旧版 Core 目录和仓库顶层的 Core、GamePlay。填写仓库相对目录时只递归扫描指定范围。多仓库同名模块列出各自来源。扫描只读已提交的清单，不安装模块。

通过 `Tools/Module/检查模块清单` 校验本地清单、程序集归属和资源收集配置。

[模块来源面板](Client/Client/Packages/Shit/Editor/GraphView/ModuleGraph/ModuleSourcesPanel.cs) 和 [Git 扫描](Client/Client/Packages/Shit/Editor/GraphView/ModuleGraph/ModuleGit.cs) 归 Shit.Editor。建议使用 Git 2.45 或更高版本。

### 模块清单

模块职责、功能和直接依赖统一维护在 `module.json`。模块 `README.md` 可选，只写接入步骤、用法、生命周期与注意事项。根 `README.md` 介绍整体架构和工具入口，`SKILL.md` 记录 AI 开发时须遵守的通用框架规则。修改模块前先读清单与已有文档，避免重复维护模块描述。

模块包和模块组默认 name 为空，标识取文件夹名。避免使用 Unity 特殊目录后缀（如 .framework），需要保留原标识时使用安全的目录名并显式设置 name。迁移时保留 .meta，核对 Unity 实际收录的源码及程序集归属。

模块发现使用 Unity 资源索引，覆盖 `Assets/` 和 UPM 已注册包中的 `module.json`，包括嵌入包、外部本地包及 `Library/PackageCache/` 中当前注册的 Git 和 Registry 包。忽略未注册的旧缓存。路径标识统一使用 `Assets/...` 或 `Packages/<包名>/...`，文件读写按包的 `resolvedPath` 解析。只读包可查看、引用和收集资源，不能直接修改清单或向包内生成文件。清单或包变化后缓存失效，重复模块标识会列出冲突路径。普通目录仅用于组织文件，不阻断对子目录的发现。同一模块的不同程序集共用此目录、清单和资源。

| 字段 | 内容 |
| --- | --- |
| `schemaVersion` | 当前格式版本为 `2`。 |
| `version` | 模块版本，如 `1.0.0`。 |
| `name` | 模块包和模块组默认使用 `"name": ""`。缺失、为 null 或仅含空白时使用所在文件夹名，否则使用去掉首尾空白的 `name`。目录改名时默认保持 `name` 为空，同步更新依赖、资源地址和生成工具路径。 |
| `type` | 省略或填 `"module"` 表示模块包，填 `"group"` 表示模块组。组通过目录层级组织下级组和包。 |
| `displayName`、`description` | 界面显示的名称和一句话用途说明。 |
| `features`、`dependencies` | 可选。功能说明列表、直接依赖的模块标识列表。 |
| `collect` | 可选。分包后缀，如 `{"res":[".prefab"],"raw":[".bytes"]}`。留空或省略时没有直接寻址资源。 |

模块包标识全局唯一，供依赖和资源地址使用。模块归入最近一层带组清单的祖先目录，也可以独立于任何组。组可嵌套，成员由目录结构决定。不同路径的组可以同名，资源地址只包含模块包名和文件名。组只用 `schemaVersion`、`type`、`displayName` 和 `description` 即可。现有玩法归入 [GamePlay 模块组](Client/Client/Assets/Game/GamePlay/module.json)。

打开 `Shit/GraphView → ModuleGraph` 查看组及其成员。每个组用外框围住所属模块包和子组。拖动标题可移动模块包或整个模块组，子组和成员随组移动。拖动结束时按模块路径将手动偏移保存到 Unity 工程的 `Library/ModuleGraphLayout.json`，重开窗口或 Unity 后自动恢复。点击“重置布局”清除本工程保存的偏移并恢复自动排列。可平移、缩放画布，点选组或模块包查看详情。连线从提供方模块标题右侧出发，接到使用方模块标题左侧。同组模块直接相连。同一模块在所属组同侧的多条跨组依赖共用一条主线，在组框两侧的端口附近分叉或汇合。端口按组内对应模块的标题高度水平对齐，拥挤时上下错开。悬停主线高亮整束依赖，悬停分支高亮单条路线。跨组依赖逐层经过提供方各级组框的右侧出口，再逐层经过使用方各级组框的左侧入口。两端共有的祖先组内无需绕行。每个组端口单占一行，标出“提供方 → 使用方”。悬停连线或组端口行可追踪整条依赖及两端模块。点击独立线段或端口行锁定两端模块之间的完整路径，点击共用主线可从菜单选择具体依赖。再次点击同一路线或按 Esc 解除。点击详情中的关系名称可跳到对应节点。“模块详情”可收起侧栏，给画布留出空间。项目目录按 `runtime` 展示 `main`、`hotfix`，按 `assets` 展示 `res`、`raw`、`Resources`。点击子目录可定位实际文件夹。

组标题用紫色底框显示组名和描述，组框内部透明。节点和详情面板分包显示已选后缀。点击旁边的“选择引用资源”可按后缀勾选或取消引用。展开“引用资源”后，每个资源包的每种后缀各用一个边框，框内显示文件数和该类型实际收集的文件。展开文件名可查看所属包、地址、项目路径和 Unity 直接依赖。点击路径或依赖文件名可在 Project 窗口定位。节点会按内容增高或收起。

在“收集目录”中可多选子目录，选择“全部目录”清除限制。后缀下拉框按所选范围分别扫描模块的 `assets/res/` 和 `assets/raw/`，勾选后写回清单并刷新资源列表。已选但不再存在的后缀仍可取消。YooAsset 忽略的文件类型在下拉框中标出。运行 `Tools/Module/检查模块清单` 核对清单、依赖、包枚举及收集器绑定。

### 模块、资源与 UI

- 未指定场景地址时，`Game.InScene<T>` 通过 `SceneManager.CreateScene` 创建并激活运行时场景，卸载原活动场景。需要加载场景资源时使用 `[Scene(资源地址)]`。登录菜单枚举 HotFix 中的具体玩法 `Scene` 子类。场景类可通过 `[DisplayName]` 提供选关页名称，通过 `[Description]` 提供操作提示。Esc 由登录导航统一处理，先关闭顶层弹窗，再按当前场景决定返回图鉴或在登录页确认退出。切场景期间忽略 Esc，退出时解绑并释放输入。在 `OnEnter()` 中通过代码创建或实例化场景内容，挂到模块的 `root` 下。退出时解除订阅、释放自建资源并调用 `base.Dispose()`。
- 模块私有资源放入该模块的 `assets/`，按加载方式创建子目录。纯代码模块可省略 `assets/`。资源由负责加载或生成它的模块管理；其他模块使用时声明依赖。图集随所属模块寻址。
- 公共界面的手写脚本放在对应界面包的 `runtime/hotfix/`，玩法专属界面随玩法模块维护。FGUI 和 UGUI 生成器直接输出控件字段，界面逻辑通过控件自身的 API 更新属性。生成器优先复用热更程序集中同名的手写脚本，缺少实现时在目标包创建。UGUI 预制体在所属包勾选 `.prefab` 收集，绑定使用 YooAsset 的实际地址。手写 `partial class` 的文件名须与 UI 类名一致，移动时保留 `.meta`。

### 模块说明

- 通用模块 [Serialization](Client/Client/Packages/shit.modules/LocalModules/Serialization/README.md)、[Unity.Framework](Client/Client/Packages/shit.modules/LocalModules/UnityFramework/README.md)、[Socket](Client/Client/Packages/shit.modules/LocalModules/Socket/README.md)、[UI.Core](Client/Client/Packages/shit.modules/LocalModules/UI.Core/README.md)、[Movement](Client/Client/Packages/shit.modules/LocalModules/Movement/README.md)、[Pathfinding](Client/Client/Packages/shit.modules/LocalModules/Pathfinding/README.md)

- 项目模块 [BuildTools](Client/Client/Assets/Game/Project/BuildTools/README.md)、[GameStart](Client/Client/Assets/Game/Project/GameStart/README.md)、[Localization](Client/Client/Packages/shit.modules/LocalModules/Localization/README.md)、[YooAsset](Client/Client/Packages/shit.modules/LocalModules/Plugins/YooAsset/README.md)、[TGUI](Client/Client/Assets/Game/GamePlay/UI/TGUI/README.md)、[FGUI](Client/Client/Assets/Game/GamePlay/UI/FGUI/README.md)、[UGUI](Client/Client/Assets/Game/GamePlay/UI/UGUI/README.md)

### 资源与异步约定

Shader、Compute Shader 和 HLSL 源文件按功能放进所属模块的 `assets/res/`。跨模块使用 HLSL 时，引用方在清单中声明对提供方的依赖。只通过 `#include` 或 Shader Graph 自定义函数引用的源文件由 Unity 在导入时解析，无需为它们配置直接寻址。

- 可选的 `collectFolders` 按包限制收集目录，例如 `{"res":["UI/Icons","Models"],"raw":["Tables"]}`。路径相对各包根目录，使用正斜杠，包含子目录。未设置或数组为空时匹配全部目录，仍须满足对应包的后缀规则。
- `collect.res` 和 `collect.raw` 分别递归作用于对应目录，可独立勾选同一后缀。后缀带点、忽略大小写，每种只填写一次。旧版清单仍可读取，编辑后缀时会写回分包后缀配置。
- 模块按目录选择资源包。`assets/res/` 中匹配 `collect` 的文件归 YooAsset `Res`，`assets/raw/` 中匹配的文件归 `Raw`。迁移现有资源时，按原 YooAsset 收集目录保留包归属，并同步发布工具和加载代码。同一后缀可在两个包中使用。Unity 会将 `Resources/` 目录中的文件随 Player 内置，模块收集器在两棵目录树中也会跳过嵌套的 `Resources/`。各包的 YooAsset 忽略规则仍生效。预制体引用的材质、纹理等随依赖打包。共享资源沿用各自的收集器。
- 模块资源地址格式为 `Module_<模块名>_<文件名>`，文件名去掉最后一个扩展名。同一包、同一模块内的可寻址文件名须唯一，范围包括该模块的所有资源子目录。改清单或移动资源后运行 `Tools/YooAsset Location Generator`，更新生成的 `AssetAddresses` 和调用方。发布新地址时，以同一版本构建资源清单和引用这些地址的热更代码。
- 模块编辑器脚本用 `GameModuleCatalog.GetModuleDirectory()` 获取调用脚本所属模块的 Unity 相对目录，资源包目录直接传入 `ResourcePackageName`，按枚举名转小写定位。代码、测试、编辑器和内置资源目录使用 `ModuleFolder`，保留 Unity 的 `Resources` 大小写。跨模块生成时由调用方传入目标模块的 `DirectoryPath`，避免重复拼接工程根目录。
- 处理内置模块时同时检查 Unity 版本和独立包版本。Mathematics、Burst、Collections 分别从 Unity 6.5、6.6、6.7 起内置。旧版可选包使用 `.asmdef` 的 `versionDefines` 检测，引用、类型和调用点保持一致。新建程序集不再为已内置的功能添加独立包引用。
- `Packages/shit.modules/LocalModules/` 和 `Packages/shit.modules/RemoteModules/<仓库名>/` 可存放各模块的源码、测试、生成代码、配置和资源。仓库来源和模块安装记录统一保存在 `Packages/shit.modules/Modules.config`。安装意图与模块声明的依赖分开维护，不能为卸载而改写其他模块的依赖。`Game.Main.asmdef` 保存在 `Assets/Game/Assemblies/Game.Main/`，确保 Unity 能识别项目中的序列化脚本。其他三个程序集定义保存在 `Packages/shit.modules/Assemblies/`。程序集特性单独放在 `Packages/shit.modules/AssemblyInfo/main/` 和 `AssemblyInfo/hotfix/`，前者用具名 `Game.Main.asmref`，后者继承包根的 HotFix 引用。保持程序集定义目录无 C# 源码，避免 Unity 7 的包根和子目录通配路径重复收录。默认 `Game.HotFix.asmref` 放在 `Packages/shit.modules/` 包根，与 `Assemblies/` 一起保留在两个模块目录之外。模型依赖和图集源图随所属模块放在 `assets/res/`，移动时保留文件及被引用目录的 .meta。
- 业务逻辑不加 `#if TGUI`，界面框架的条件编译由适配层处理。
- `STask` 和 `STask<T>` 的 `IsCompleted` 表示任务已结束，成功用 `IsSucceeded` 判断。`await` 传播原异常，取消会唤醒等待者并抛出 `OperationCanceledException`。仅成功时执行的回调用 `AddEvent`，主动放弃等待但需要记录失败时用 `Forget()`。取消等待不会自动终止底层操作。

## 工具与验证

连续修改期间，先完成当前改动，只做能快速完成的检查，例如核对路径、引用和清单格式。Unity 冷导入、完整构建和全量测试等耗时校验集中到最后。用户确认这轮修改完成后，统一验证所有累积改动。

| 改动 | 相关入口与验证 |
| --- | --- |
| 增加或移动可加载资源 | 在 [YooAsset 收集设置](Client/Client/Packages/shit.modules/LocalModules/Plugins/YooAsset/editor/AssetBundleCollectorSetting.asset) 核对收集路径、目录 GUID、分组和寻址规则。移动时保留 `.meta` 和已使用的资源地址。运行 `Tools/YooAsset Location Generator`，使用生成的 `AssetAddresses` 加载。 |
| 修改 UI 包或预制体 | 公共绑定生成工具在 `UI.Core/editor/`。使用 `Tools/生成FGUI代码` 或 `Tools/生成UGUI代码` 将绑定写入对应 UI 模块的 `runtime/hotfix/_Gen/`。再次生成时，确认手写逻辑完好且只有一份。 |
| 服务地址 | 根目录 `Repository.config` 设置 `LanIP`、`ReleasePort`、`DownloadPort` 和 `FtpPort`。工作台使用 `https://{LanIP}:{ReleasePort}`，首次访问请核对自签名证书。构建机主动连接工作台，不再监听任务端口。上传凭据由工作台加密保存，请限制配置文件写入权限。 |
| 上传日志 | 运行包上传完成后显示 APK 或 ZIP 下载链接，Raw 和 Res 显示版本号。downloadUrl 对应 远端根目录 的 HTTP 根地址。日志支持打开和复制 HTTP(S) 链接，能查看任务日志的账号均可看到这些链接。 |
| 构建服务子任务进度 | Web 在每个执行目标下显示已完成步骤、当前阶段和耗时。构建服务方法可用 `args.ReportProgress(0.5, "处理文件")` 上报阶段进度，范围 0 到 1。传入 null 显示不定进度。主线程仅更新当前值，后台每 200 毫秒合并发送。 |
| 构建服务资源版本 | Web 每批次生成一个带时区的本地时间字符串（如 `2026-12-23T15:56:31+08:00`），Server 原样转发，构建服务底层为查询和执行填入 `BuildArgs.BatchTime`，业务按需读取。环境变量 vs 通过 downloadUrl 读取HTTP(S) 启动配置中的 versions 对应包版本。重建时空版本生成 `远端主版本号.yyMMdd.HHmmss`，未配置地址、文件不存在或旧格式时首段用 1，时间取 Web 本地时间，手填数字段保持不变，x 或 X 按所在位置自动补齐，例如 1.x.x 固定主版本、x.5.x 固定中间段。仅首段自动生成时请求远端版本。已有版本目录禁止覆盖。复用、单独上传及 App 版本不使用此默认值。 |
| 构建服务编辑器 | 优先复用已打开的 Unity。工程未打开时，首次请求启动后台 Unity，后续查询、构建、上传复用该进程，步骤间等待资源导入和脚本重载。停止对应 Server 后后台 Unity 自动退出。要手动打开同一工程，可先停止 Server 释放工程锁。 |
| 构建服务参数 | 任务参数面板缺少当前执行目标的定义时，首次在线自动从 Unity 查询一次。切换任务和重新展开复用本页结果，后续更新或失败重试需点击「刷新」或「刷新全部」。枚举选项和数值范围只从 Unity 获取，不写入配置。未同步时不能执行任务。构建服务参数支持嵌套 `[Serializable]` 自定义类和结构体。Web 按对象分组，按完整字段路径存取叶子值和游客权限，同名子字段可在不同组复用。未初始化的嵌套类需有无参构造函数，禁止循环嵌套。发布工作台支持多个项目。新项目自动创建测试配置（Raw）、测试资源（Res）、测试运行包和正式发布配置四个固定任务，不单独增删任务。每个项目独立设置 FTP/SFTP 连接，只有本项目的上传和发布任务共享。admin 管理账号、项目、任务、构建机和传输设置。内置游客和所有新增账号均按游客权限运行。管理员按账号分配项目可见范围及各项目下可见、可执行的打包任务。项目可见即可查看其发布配置，写入目标环境须单独授予对应任务的发布保存权限。新账号默认无项目权限。同一任务的所有非管理员共用游客字段权限，隐藏、只读、可看可改三种状态。可改必须可看。游客只能临时修改获准的打包字段，不能保存工作台设置。Unity 只提供参数定义，Web 负责权限校验。新字段默认隐藏，项目传输设置和任务后台字段分别加密保存在 Release/Data/Web/projects/<项目ID>.dat 和 Release/Data/Web/tasks/<任务ID>.dat。按固定 ID 原子替换文件，配置、执行目标和加密内容共同参与并发校验。 `publicInLinks` 指定可在下载链接中展示的字段。 |
| 设备授权 | 每个工程启动一个 Server，它从所在仓库的 Repository.config 读取 Client，使用 Unity productName 注册。管理员在构建机列表核对实例指纹并审批，再按机器勾选一个或多个工程并保存任务。旧机器配置需重新绑定。游客可只读查看已授权构建机和完整工程路径。Web 不下发工程路径。每个仓库分别启动 server.bat 或 server.command，其他仓库需配置同一工作台地址及 UNITY_RELEASE_WEB_PIN。拒绝或撤销会阻止该身份接收任务。设备私钥与工作台授权记录保存在当前用户本地应用数据目录，勿提交或跨设备复制。 |
| macOS 构建服务 | 使用 .NET 11 SDK。通过可信渠道核对工作台控制台的公钥指纹并设置环境变量 `UNITY_RELEASE_WEB_PIN`，运行 `Client/Tools/Release/server.command`。服务与 Unity 使用同一用户。 |
| 服务更新 | 拉取源码后重新启动对应入口即可。发布工作台 和 Server 均使用 .NET 11 SDK。每次启动都增量构建并发布到各自的 bin 目录，编译失败时停止启动。下载服务先检查 Node.js 脚本语法再运行源码。双击已在托盘中的服务只恢复窗口，更新时先停止再启动。 |
| Windows 服务窗口 | 双击 `Release/server.bat`、`Release/web.bat` 或 `WebDownload/Start.bat`。悬停托盘图标可查看服务名称和 PID。右键可重启或停止。Ctrl+B 隐藏，双击同一入口或托盘图标恢复。Ctrl+C 或托盘菜单停止服务。更新时在对应 BAT 后加 `--restart`，编译或语法检查通过后通知旧实例退出，再启动新版本。请避开构建和上传。旧版启动器或直接启动的进程需先手动停止一次。 |
| 构建服务数据 | `Release/Data/config.json` 保存共享任务配置，纳入 Git。Data 下其他文件均忽略。任务的执行目标、设备标识、实例名称和实例方法选择保存在本机 `Release/Data/Web/task-instances.json`，按组和任务 ID 关联。Web 保存本机账号、授权、证书及加密参数，Server 按工程路径分隔构建机身份。新环境需单独配置授权和后台参数。 |
| 本地发布测试 | 在装有 Node.js 的构建机运行 `Client/Tools/WebDownload/Start.bat`。在工程组传输设置中选择 `FTP`，服务器地址填 `ftp://{LanIP}:{FtpPort}`，默认账号 `unity`、密码 `local`，可通过环境变量 `LOCAL_FTP_USER`、`LOCAL_FTP_PASS` 覆盖。远端根目录 留空时在 `http://{LanIP}:{DownloadPort}` 下载，若指定子目录，downloadUrl 要带上该目录。HTTP 在指定局域网地址提供匿名下载，所有能访问该端口的客户端均可尝试 FTP 登录，跨机使用前请更改默认口令。FTP 只支持构建工具使用的被动上传命令。发布文件存放于 WebDownload/Data，已忽略。Raw、Res 启用 Cleanup 后才会清理上传成功的本地版本目录，保留 OutputCache、Simulate 和其他版本。需留存或复用请先备份。 |
| 发布目录 | 构建服务只配置上传与下载根目录。安装包和资源存入 `cdn/player/<平台>/`、`cdn/Raw/`、`cdn/Res/<平台>/`。启动器独立放在 `cdn/updater/`。构建只更新 `origin/test/` 下的 bootstrap.json（含各平台签名清单及 versions 中按 ResourcePackageName 命名的包版本）。构建顺序固定为拉取代码、打包、上传、清理。管理员可选拉取、上传、清理，支持单步重试。Unity 仅提供固定构建入口、参数描述和环境查询，不注册可远程调用的任意函数。GitOrSvnPull 在 Unity 构建前更新源码，Upload 在构建后上传，Cleanup 仅清理已成功上传且未变更的资源包目录。Server 按任务在 Library/BuildHost 保存产物记录，单独重试上传无需重新构建。Unity 只返回产物描述，不接收传输凭据。FTP/SFTP 的方式、地址、用户名、密码、私钥路径及远端根目录统一在工程组的「传输设置」中由管理员维护，本机加密保存。构建任务与配置发布共用，私钥路径须在实际执行端可用。资源上传成功后更新 versions.Raw 或 versions.Res，远端不再使用独立 .version 文件。联网启动与版本查询读取对应环境的 bootstrap.json。游戏日志由 debug 控制。发布工作台通过项目 FTP/SFTP 列出 origin 下各环境，有发布保存权限的账号可按字段选择不同来源，预览确认后写入目标环境。各平台的 Data 和 Signature 必须一起同步，保留未选字段和原始排版。CDN 仅缓存 cdn/，origin/ 必须直连源站并禁用缓存。 |
| 远程构建客户端 | 在发布工作台选择 `PlayerBuilder → 打包`。按配置依次拉取代码、打包和上传。选择执行时只运行所选步骤，单独打包使用构建机现有源码。按构建机 Unity 当前平台打包，不自动切换平台。构建服务的 `PlayerBuilder.mode` 使用 `[BuildFlags]` 在网页多选运行时枚举，默认勾选 Test 和 Publish，无 All 成员。枚举成员使用独立二进制位，构建端按选项各生成一个 APK，每个客户端的 `GameStart.Mode` 只允许单个 `GameMode`。Windows 只构建一份，启动器用 `--game-mode` 覆盖默认的 Publish，游戏根据环境和自身主备下载根地址定位启动配置。只有 Test 跳过维护检查并派发模块测试，日志由启动配置独立控制。选择 Publish 构建不会发布正式配置。使用启用的构建场景，使用启动场景副本设置 Debug、运行方式与主备地址。打包时自动临时关闭当前平台的全局 DebugEnable，等待重编译后核对结果，结束时还原。异常中断可用 Tools/恢复中断构建的编译宏。运行包仅用 `rawVersion` 和 `resVersion` 指定内置版本。各自留空则不内置，联机启动时从 Web 获取。填写完整版本号时从 downloadUrl 对应的 CDN 目录下载该版清单和文件，校验后临时内置，失败则停止构建。离线模式必须填写两项。运行包任务不构建或上传 Raw、Res。构建服务单独构建 Raw 时自动按当前平台和编译宏编译 Game.HotFix.dll 并写入 code.bytes。手动执行 Tools/Code_Copy 同样先编译再复制。仅上传已有版本不重新编译。applicationIdentifier（如 `com.company.game`）和应用版本留空、Android 版本号为 0 时沿用项目值。包名只覆盖本次构建的当前平台。输出到构建机工程的 `Builds/<平台>/<应用版本>/<Web 批次本地时间>/`，时间格式为 `yyyyMMdd-HHmmss`，Windows 需保留整个目录。`Upload` 通过 SFTP 或 FTP 上传该任务最近成功构建的产物，构建文件以 Player Settings 的 Product Name 命名，上传时按产物记录读取客户端，平铺到 `远端根目录/cdn/player/<平台>/<应用版本>_<Web 批次本地时间>.zip` 或同目录下的 `<应用版本>_<Web 批次本地时间>_test.apk`、`<应用版本>_<Web 批次本地时间>_publish.apk`。保留历史包，Windows 在 PlayerBuilder 勾选仅后台参数 `signingKey` 并填写有效私钥路径（如 `{Tools}/Updater/Keys/private.xml`）时，先上传 ZIP 再更新 origin/test/bootstrap.json 的平台签名记录。未勾选或留空仅上传 ZIP，保留原清单。无效路径或不可用的私钥会使上传报错。不上传时取消勾选「构建后上传」。重传只选 Upload，使用该任务上次构建的环境。 |
| 修改场景生命周期 | 从 Init 进入模块，切出后再进入，检查相机、UI、事件订阅和资源释放。所有平台共用 [RenderPipeline.asset](Client/Client/Assets/URP/RenderPipeline.asset) 和 Ultra 画质。管线引用同目录的 `Renderer.asset` 和 `PipelineVolumeProfile.asset`，统一使用无平台前缀的名称。 |
| 修改 PB 协议 | 运行 `PB/pb_cs.bat`，将 `PB/main/` 和 `PB/hot/` 中的协议分别生成到 `Plugins/Protobuf/runtime/main/_Gen/pb.cs` 和 `Plugins/Protobuf/runtime/hotfix/_Gen/pb.cs`。通用序列化和兼容性测试在模块的 `test/` 中。 |
| 修改配置表 | Unity 使用 `Tools/生成表数据` 导出，运行中可用 `Tools/热重载配置表` 读回。客户端导表时按原配置读取 `Excel/l10n/text.csv` 的 `key` 列校验本地化引用。命令行导表入口是 `Excel/Client_luban.bat`。`Plugins/Luban/` 统一维护表读取、绑定、导出、热重载及通用内存测试。托管表代码生成到模块的 `runtime/hotfix/_Gen/Luban.cs`，原生表代码生成到 `runtime/main/_Gen/Luban.cs`，二进制表写入模块的 `assets/raw/`。`Native_` 和 `Bytes_` 文件名前缀分别标识原生和托管格式，使同一张表能在 Raw 包中独立寻址。 |
| 修改语言包 | 运行中通过 `Tools/热重载语言包` 单独刷新当前语言。语言包使用 `Excel/l10n/` 的 `.bat` 或 `.command`，按需发布并运行 `Client/Tools/ExcelToDB/bin/ExcelToDB.dll`（.NET 11），输出到 `Packages/shit.modules/LocalModules/Localization/assets/raw/`。语言包由 Raw 包的 Module 组收集。Git 忽略本地发布产物。语言 CSV 使用 UTF-8，允许 BOM。 |

项目约定只记录跨模块适用的规则。新增或修改约定时，在同一次变更中同步更新本 README 和 [unitywork-module skill](.agents/skills/unitywork-module/SKILL.md)。
