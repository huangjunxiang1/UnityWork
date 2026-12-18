# Socket

通过 `Game.Socket` 访问网络会话。项目协议、界面提示和调试日志由各自模块维护，直接使用网络消息或事件的模块声明 `Socket` 依赖。启动事件注册消息类型，World 释放后关闭会话。

## 连接与协议

- 在游戏主线程创建 `STCP` 或 `SUDP`，等待 `Connect()` 成功后调用 `Game.Socket.SetSession(session)` 和 `session.Work()`。每个传输对象只服务一次连接，重连时创建新对象。
- 默认 `CommandFormat.Int32` 使用小端 25 字节固定头，依次写入长度（不含长度字段的 2 字节）、校验和（1）、命令号（4）、RPC ID（8）、actor ID（8）和错误文本字节数（2），随后是 UTF-8 错误文本及由 Message.Write 和 Message.Read 处理的消息体（消息类型需有公开无参构造函数）。两端需约定相同格式。旧版 23 字节包头使用 `CommandFormat.LegacyInt16`，仅支持有符号 16 位命令号，不能截断生成的长命令号。
- `SendAsync` 按响应类型匹配，同类型并发请求使用 `SendRpcAsync`，对端需原样返回 RPC ID。等待默认 30 秒，使用 `RequestTimeout` 调整。断线、替换会话和释放时取消未完成请求。`EC_MessageQueued` 表示消息已进入发送队列，无法据此判断对端是否收到。`EC_MessageReceived` 在收到消息并写入 Game.Data 后派发。
