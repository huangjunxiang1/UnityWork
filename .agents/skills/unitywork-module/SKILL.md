---
name: unitywork-module
description: 在 UnityWork 中新增、修改或迁移模块、Demo、UI 和模块资源时使用。按 Main 与 HotFix 的程序集边界安排代码，沿用项目的空场景、UI 生成器和 YooAsset 收集规则。
---

# UnityWork 模块开发

Unity 工程在 `Client/Client/`。公共模块分为本地维护的 `Packages/shit.modules/LocalModules/` 和 Git 下载的 `Packages/shit.modules/RemoteModules/<仓库名>/`。同一仓库的不同子目录共用仓库文件夹。按安装记录匹配完整 Git 来源，不按同名推断。项目的 `GamePlay/` 和 `Project/` 相对 `Assets/Game/`。GamePlay 和 Project 是项目组，Plugins 和 Localization 位于 Packages/shit.modules/LocalModules 下，组根有 module.json。共享资源独立放在 `Assets/ShareAssets/`。Main 和 HotFix 指程序集。

模块职责、功能和直接依赖统一维护在 `module.json`。模块 `README.md` 可选，只写接入步骤、用法、生命周期与注意事项。根 `README.md` 介绍整体架构和工具入口，`SKILL.md` 记录 AI 开发时须遵守的通用框架规则。修改模块前先读清单与已有文档，避免重复维护模块描述。

## 模块边界

模块包和模块组默认 name 为空，标识取文件夹名。避免使用 Unity 特殊目录后缀（如 .framework），需要保留原标识时使用安全的目录名并显式设置 name。迁移时保留 .meta，核对 Unity 实际收录的源码及程序集归属。

模块包的 `version` 使用三段数字，新建默认 `1.0.0`。组不需要版本。直接依赖写入 `dependencies`，仓库内容通过正常 Git 提交维护，无需额外发布或远程索引。
- 模块发现使用 Unity 资源索引，覆盖 `Assets/` 和 UPM 已注册包中的 `module.json`，包括嵌入包、外部本地包及 `Library/PackageCache/` 中当前注册的 Git 和 Registry 包。忽略未注册的旧缓存。路径标识统一使用 `Assets/...` 或 `Packages/<包名>/...`，文件读写按包的 `resolvedPath` 解析。只读包可查看、引用和收集资源，不能直接修改清单或向包内生成文件。清单或包变化后缓存失效，重复模块标识会列出冲突路径。每个模块独占一个目录，在其中维护一份清单。普通目录不阻断对子目录的发现。`schemaVersion` 为 `2`。模块包和模块组默认使用 `"name": ""`。缺失、为 null 或仅含空白时使用所在文件夹名，否则使用去掉首尾空白的 `name`。目录改名时默认保持 `name` 为空，同步更新依赖、资源地址和生成工具路径。`displayName` 和 `description` 用于展示。按需填写功能列表 `features` 和直接依赖的模块标识列表 `dependencies`。编辑器按约定发现模块的 `runtime/`、`editor/`、`assets/` 和 `test/`，清单省略文件列表。省略 `type` 或填写 `"module"` 表示模块包，模块包标识全局唯一。填写 `"group"` 表示模块组。组按路径识别，成员归入最近的祖先组，支持嵌套组和独立包。
- 本地模块放在 Packages/shit.modules/LocalModules/，通用测试使用独立数据。
- 模块版本采用 `x.y.z`，每个模块独立递增。功能重构递增 `x`，修改或删除已有接口递增 `y`，新增接口或修复 Bug 递增 `z`。同一次发布涉及多类变更时，只递增最高级别一次，低位归零。Shit 框架独立使用相同的版本递增规则。用户要求 AI 提交并推送时，除非明确跳过发布，否则自动核对暂存范围与各自上次标签以来的变更，为有实质变更的框架和模块分别发布版本，无需另行要求。首次发布以清单版本为基准。同步框架 package.json 和模块 module.json，仅提交授权内容与对应版本更新，原子推送分支及 Shit/vx.y.z 和 `<模块名>/vx.y.z` 标签并核验远端。仅改文档、无变更或已删除的模块不发新版。不得覆盖已有标签。
- 本地可写模块使用 `<模块名>/v<主版本.次版本.修订号>` 标签独立发布，例如 `Socket/v1.0.1`。手动发布时，先在 Git 工具中提交并推送，再从模块详情选择“发布版本”，输入版本号并确认标签。要求模块工作目录干净、HEAD 与 origin 同名分支一致。发布前同步模块清单的 version 与目标版本。发布工具在版本不一致时经确认仅提交该模块的 module.json，原子推送分支与标签，保留其他暂存文件。版本一致时只推送标签，不覆盖已有标签。刷新 Git 来源后只列出该模块的版本标签，安装旧标签时同步下载副本的清单版本。安装记录保存标签版本和实际提交号，其他依赖不会继承该版本号。
- Modules 包通过 ModuleGraph 显式安装，安装和补全新增缺失文件，旧版 Modules 目录按安装记录迁移并保留 .meta，保留现有配置、程序集和模块。仅浏览或保存 Git 来源不安装包。
- 处理内置模块时同时检查 Unity 版本和独立包版本。Mathematics、Burst、Collections 分别从 Unity 6.5、6.6、6.7 起内置。旧版可选包使用 `.asmdef` 的 `versionDefines` 检测，引用、类型和调用点保持一致。新建程序集不再为已内置的功能添加独立包引用。
- `Packages/shit.modules/LocalModules/` 和 `Packages/shit.modules/RemoteModules/<仓库名>/` 可存放各模块的源码、测试、生成代码、配置和资源。仓库来源和模块安装记录统一保存在 `Packages/shit.modules/Modules.config`。每个 Git 来源只保存 `url`，地址采用 `仓库.git?path=/目录#分支`，目录和分支均可省略，兼容读取旧的 `root` 和 `branch`。Git 模块目录按完整来源地址缓存在 `Library/ModuleManager/Repositories/`。浏览、筛选和画布刷新只读本地数据，仅显式刷新 Git 时更新目录，失败保留旧缓存。安装按需获取文件。安装意图与模块声明的依赖分开维护，不能为卸载而改写其他模块的依赖。`Game.Main.asmdef` 保存在 `Assets/Game/Assemblies/Game.Main/`，确保 Unity 能识别项目中的序列化脚本。其他三个程序集定义保存在 `Packages/shit.modules/Assemblies/`。程序集特性单独放在 `Packages/shit.modules/AssemblyInfo/main/` 和 `AssemblyInfo/hotfix/`，前者用具名 `Game.Main.asmref`，后者继承包根的 HotFix 引用。保持程序集定义目录无 C# 源码，避免 Unity 7 的包根和子目录通配路径重复收录。默认 `Game.HotFix.asmref` 放在 `Packages/shit.modules/` 包根，与 `Assemblies/` 一起保留在两个模块目录之外。模型依赖和图集源图随所属模块放在 `assets/res/`，移动时保留文件及被引用目录的 .meta。

## 代码与程序集

- 模板各子目录均可选。只补全选定范围，移除空目录时一并处理目录 .meta。移动代码或资源要保留原 .meta。
- `Packages/shit.modules/Assemblies/<程序集名>/` 保存 `Game.HotFix`、`Game.Editor` 和 `Game.Test` 的 `.asmdef`。各代码根目录的 `Game.HotFix.asmref` 使脚本默认编入热更程序集，更近的 `.asmref` 决定局部归属。模块的 `runtime/main/` 通过同目录的 `Game.Main.asmref` 编入 `Game.Main`。`runtime/hotfix/` 可继承 `Packages/shit.modules/` 或项目模块组根目录下的 `Game.HotFix.asmref`。在其他程序集边界下创建热更代码时，在 `runtime/hotfix/` 中放置具名 `Game.HotFix.asmref`。`Game.HotFix` 引用 `Game.Main`，保持 Any Platform。Native 保留 Game.HotFix。Assembly 按目标平台的脚本后端分流。CoreCLR 使用 Unity 的 Player 编译接口导出热更 DLL，构建主包时过滤 Game.HotFix，运行时直接加载，不需要 HybridCLR 或 AOT 补充元数据。IL2CPP 热更使用 HybridCLR 生成 AOT 补充元数据和热更 DLL，并由其过滤器剔除 Game.HotFix。构建服务单独构建 Raw 时自动按当前平台和编译宏编译 Game.HotFix.dll 并写入 code.bytes。手动执行 Tools/Code_Copy 同样先编译再复制。仅上传已有版本不重新编译。主包与热更 DLL 的 DebugEnable 可以不同，复用 Raw 时仍校验清单哈希与脚本后端。构建期间不修改 asmdef，不使用 Library/ScriptAssemblies 的编辑器 DLL 作为热更产物。所有 Unity 回调组件（包括代码用 `AddComponent<T>()` 挂载的 `MonoBehaviour`）以及 `ScriptableObject` 资源类型放 Main。专属 HUD 在本模块的 Main 接收 Unity 回调，HotFix 绑定绘制方法并管理状态。框架的 `Scene`、`SComponent` 和手写 UI 逻辑都可放在 HotFix。热更加载前必须运行的启动逻辑归 Main 模块。需要在 YooAsset 初始化前从 Unity Resources 加载的模块资源放入 `assets/Resources/`，迁移时同步导出路径。模块收集器跳过 `assets/Resources/`，这些文件由 Unity 随 Player 内置。
- 模块专属编辑器脚本放在所属模块的 `editor/`。目录内的 `Game.Editor.asmref` 使用 `{"reference":"Game.Editor"}`。模块专属测试放在所属模块的 `test/`，`Game.Test.asmref` 使用 `{"reference":"Game.Test"}`，测试在 Unity Test Runner 的 Edit Mode 页运行。
- runtime/core 使用具名 Shit.Runtime.asmref 扩展框架，可通过 partial Game 提供入口。核心不直接引用可选模块。生命周期使用 [Event] 静态处理方法，顺序值越小越先执行。
- GamePlay 是 IDE 合并视图。编译归属以 Unity 为准，检查生成工程时不要手改生成文件。
- 模块生成代码按程序集归属写入 runtime/main/_Gen 或 runtime/hotfix/_Gen。修改输入或生成器，避免直接编辑生成文件。

## 场景、界面与资源

- 场景的灯光、相机、初始化和专属数据由所属模块管理。模块内部辅助代码放在所属模块的 Util 目录，跨项目共用的独立功能可建成通用模块。简单操作直接调用 Unity API。
- 未指定场景地址时，`Game.InScene<T>` 通过 `SceneManager.CreateScene` 创建并激活运行时场景，卸载原活动场景。需要加载场景资源时使用 `[Scene(资源地址)]`。界面业务不加 #if TGUI，框架差异由适配层处理。模块私有界面及资源随模块维护。
- 可选的 `collectFolders` 按包限制收集目录，例如 `{"res":["UI/Icons","Models"],"raw":["Tables"]}`。路径相对各包根目录，使用正斜杠，包含子目录。未设置或数组为空时匹配全部目录，仍须满足对应包的后缀规则。
- assets/res、assets/raw 分别归 Res、Raw 包，collect.res、collect.raw 分开声明后缀。assets/Resources 只走 Unity 内置加载。共享资源按包和类型分目录。
- 模块编辑器脚本用 `GameModuleCatalog.GetModuleDirectory()` 获取调用脚本所属模块的 Unity 相对目录，资源包目录直接传入 `ResourcePackageName`，按枚举名转小写定位。代码、测试、编辑器和内置资源目录使用 `ModuleFolder`，保留 Unity 的 `Resources` 大小写。跨模块生成时由调用方传入目标模块的 `DirectoryPath`，避免重复拼接工程根目录。
- 模块资源地址格式为 `Module_<模块名>_<文件名>`，文件名去掉最后一个扩展名。同一包、同一模块内的可寻址文件名须唯一，范围包括该模块的所有资源子目录。移动资源时保留 `.meta`。修改清单或移动资源后运行 `Tools/YooAsset Location Generator`，核对两个包的收集结果并更新 `AssetAddresses` 调用方。发布新地址时，以同一版本构建资源清单和引用这些地址的热更代码。

## 工具和验证

- 构建服务参数支持嵌套 `[Serializable]` 自定义类和结构体。Web 按对象分组，按完整字段路径存取叶子值和游客权限，同名子字段可在不同组复用。未初始化的嵌套类需有无参构造函数，禁止循环嵌套。
- 发布工作台支持多个项目。新项目自动创建测试配置（Raw）、测试资源（Res）、测试运行包和正式发布配置四个固定任务，不单独增删任务。每个项目独立设置 FTP/SFTP 连接，只有本项目的上传和发布任务共享。admin 管理账号、项目、任务、构建机和传输设置。内置游客和所有新增账号均按游客权限运行。管理员按账号分配项目可见范围及各项目下可见、可执行的打包任务。项目可见即可查看其发布配置，写入目标环境须单独授予对应任务的发布保存权限。新账号默认无项目权限。参数面板按任务和执行目标首次在线自动查询一次字段定义，后续更新或失败重试由用户手动刷新。同一任务的所有非管理员共用游客字段权限，隐藏、只读、可看可改三种状态。可改必须可看。游客只能临时修改获准的打包字段，不能保存工作台设置。Unity 只提供参数定义，Web 负责权限校验。新字段默认隐藏，项目传输设置和任务后台字段分别加密保存在 Release/Data/Web/projects/<项目ID>.dat 和 Release/Data/Web/tasks/<任务ID>.dat。按固定 ID 原子替换文件，配置、执行目标和加密内容共同参与并发校验。
- 构建服务的 Data 目录仅将 Release/Data/config.json 纳入 Git。任务执行目标仅存放在 Release/Data/Web/task-instances.json，按组和任务 ID 关联，不将 instances 写回共享配置。账号、授权、证书、私钥和加密参数等本机数据保持忽略。

- Windows 服务启动器按工具目录和服务名区分实例，通过命名事件唤醒或请求重启。重复启动只恢复窗口，显式传入 `--restart` 时先验证更新，再通知原实例退出。不要扫描系统进程或按端口接管服务。 后台启动同样使用对应的 ServiceWindow.ps1 和隐藏的独立控制台，保留系统托盘入口。

- 各工具工程独立维护环境检测和安装脚本，只在同一工程内复用。第三方工具的检测脚本放在调用方目录，避免更新时被覆盖。

- 配置文件已定义的默认值，代码和脚本直接读取，不再硬编码一份作为兜底。
- 工具从脚本、工程或操作目标目录向上查找最近的 Repository.config，以文件所在目录解析相对路径，不依赖 Git 或 SVN 元数据。ExcelToDB 和 ModuleMenu 编译时各自在工程内向上查找最近的 Repository.config，无需版本控制目录，也可通过 -p:RepoClient 指定 Unity 源码工程的绝对路径。模块位置通过清单解析，外部导出工具在 Client 的 Assets 和 Packages 中按目录名和 module.json 查找唯一匹配，按 `Repository.config` 的 `ModuleScanExclude` 跳过 Assets 下指定的一级目录（目录名用英文逗号分隔，逗号两侧不加空格，留空或省略则全部扫描，Packages 不受影响）。
- Shit 的 Runtime 目录直接按功能组织，Game.cs 和公共入口放在根目录。模块的 runtime/core 仍用于通过具名 asmref 扩展 Shit.Runtime。
- 同一工具目录内的入口可以共用实现。不同工具目录各自维护启动和运行代码，不依赖其他工具目录或 Tools 根目录的公共启动脚本。
- Shit 是框架核心，按 `Packages/Shit/Runtime/`、`Editor/`、`Test/` 组织。框架编辑器工具直接归入 `Editor/` 并继承 `Shit.Editor` 程序集，无需套用玩法模块的清单和目录布局。通用模块工具目录以 `Module` 开头。创建菜单和生成器放在 `Packages/Shit/Editor/ModuleTemplate/`，模板原件放在`Client/Tools/ModuleMenu/ModuleTemplate/`，其中的 `.template.config/template.json` 供 `dotnet new` 识别命令和替换模块名。IDE 扩展在 `Client/Tools/ModuleMenu/Project/` 中维护，打包时嵌入同一份模板。Unity、VS 和 Rider 创建或补全时从目标目录向上查找最近的 `Repository.config`，读取其中的 `Tools`，再定位 `ModuleMenu/ModuleTemplate/`，每次从磁盘读取模板。找不到目录时，VS 和 Rider 使用 DLL 内嵌模板，Unity 使用当前工程对应的模板目录。已有模板目录缺少所需文件时会报错。工具的 `bin/` 存放 Git 忽略的本地构建产物，同级 `publish/` 存放随仓库提交的安装包。调整 VS 菜单时同步递增 `ProvideMenuResource` 的菜单修订号和 VSIX 版本，并重新打包。

连续修改期间，先完成当前改动，只做能快速完成的检查，例如核对路径、引用和清单格式。Unity 冷导入、完整构建和全量测试等耗时校验集中到最后。用户确认这轮修改完成后，统一验证所有累积改动。

项目约定只记录跨模块适用的规则。新增或修改约定时，在同一次变更中同步更新本 skill 和[项目 README](../../../README.md)。

- 构建服务的 `PlayerBuilder.mode` 使用 `[BuildFlags]` 在网页多选运行时枚举，默认勾选 Test 和 Publish，无 All 成员。枚举成员使用独立二进制位，构建端按选项各生成一个 APK，每个客户端的 `GameStart.Mode` 只允许单个 `GameMode`。Windows 只构建一份，启动器用 `--game-mode` 覆盖默认的 Publish，游戏根据环境和自身主备下载根地址定位启动配置。只有 Test 跳过维护检查并派发模块测试，日志由启动配置独立控制。选择 Publish 构建不会发布正式配置。
- 运行包仅用 `rawVersion` 和 `resVersion` 指定内置版本。各自留空则不内置，联机启动时从 Web 获取。填写完整版本号时从 downloadUrl 对应的 CDN 目录下载该版清单和文件，校验后临时内置，失败则停止构建。离线模式必须填写两项。运行包任务不构建或上传 Raw、Res。
- 构建服务仅配置上传和下载根目录。安装包和资源使用 cdn/player/<平台>/、cdn/Raw/、cdn/Res/<平台>/。启动器单独分发到 cdn/updater/。所有构建只写 origin/test/ 下的 bootstrap.json（含各平台签名清单及 versions 中按 ResourcePackageName 命名的包版本），保留维护字段和平台签名记录。构建顺序固定为拉取代码、打包、上传、清理。管理员可选拉取、上传、清理，支持单步重试。Unity 仅提供固定构建入口、参数描述和环境查询，不注册可远程调用的任意函数。GitOrSvnPull 在 Unity 构建前更新源码，Upload 在构建后上传，Cleanup 仅清理已成功上传且未变更的资源包目录。Server 按任务在 Library/BuildHost 保存产物记录，单独重试上传无需重新构建。Unity 只返回产物描述，不接收传输凭据。FTP/SFTP 的方式、地址、用户名、密码、私钥路径及远端根目录统一在工程组的「传输设置」中由管理员维护，本机加密保存。构建任务与配置发布共用，私钥路径须在实际执行端可用。资源上传成功后更新 versions.Raw 或 versions.Res，远端不再使用独立 .version 文件。联网启动与版本查询读取对应环境的 bootstrap.json。游戏日志由 debug 控制。发布工作台通过项目 FTP/SFTP 列出 origin 下各环境，有发布保存权限的账号可按字段选择不同来源，预览确认后写入目标环境。各平台的 Data 和 Signature 必须一起同步，保留未选字段和原始排版。origin/ 禁用缓存并绕过 CDN，更新器和游戏必须读取同一环境。
