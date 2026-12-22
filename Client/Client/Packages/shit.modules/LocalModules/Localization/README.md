# Localization

在 EC_GamePrepare 时注册 Raw 语言包读取函数。

- 本地化使用 `Localization.Current` 读取语言、`Localization.ChangeLanguage(SystemLanguage)` 切换语言。语言包热重载调用 `Localization.ApplyLanguagePack`，与配置表重载分开。

加载或重载语言包后派发 `EC_LanguageChanged`，界面收到事件后刷新文本。

运行中通过 `Tools/热重载语言包` 单独刷新当前语言。语言包使用 `Excel/l10n/` 的 `.bat` 或 `.command`，按需发布并运行 `Client/Tools/ExcelToDB/bin/ExcelToDB.dll`（.NET 8），输出到 `Packages/shit.modules/LocalModules/Localization/assets/raw/`。语言包由 Raw 包的 Module 组收集。Git 忽略本地发布产物。语言 CSV 使用 UTF-8，允许 BOM。
