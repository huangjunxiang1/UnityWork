# Serialization

使用 DBuffer 的模块在 dependencies 中声明 Serialization。源码位于 runtime/main，由 Game.Main 编译，依赖 Unity.Mathematics。

ExcelToDB 直接编译同一份 DBuffer.cs。调整读写格式时同步检查工具端和运行时的兼容性，读写字段的顺序和类型必须一致。
