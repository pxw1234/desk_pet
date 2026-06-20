# AI 桌宠 — 发现与研究（findings）

> 技术调研结论、关键配置、风险与待验证项。每次调研/实测后更新。

## 1. SDK 包选型
- **官方**：`@anthropic-ai/claude-code-sdk`（现称 Claude Agent SDK），持续维护、文档齐全。**已选定为唯一使用包**。
- **弃用**：`@lasercat/claude-code-sdk-ts`（原需求点名）——非官方社区移植版，最新 v0.3.5 已 8 个月未更新，接口不兼容风险高。
- 参考：
  - https://www.npmjs.com/package/@anthropic-ai/claude-code-sdk
  - https://code.claude.com/docs/en/agent-sdk/typescript

## 2. DeepSeek 接入（关键技术路径）
- DeepSeek 提供 **Anthropic 兼容端点**：`https://api.deepseek.com/anthropic`
- 因此 Claude Code SDK（原生 Anthropic 协议）可直接接入，**无需改协议层**。
- 模型：`deepseek-v4-flash`（需求指定，确认存在）。
- 鉴权：用户自备 DeepSeek API Key，HTTP 头 `Authorization: Bearer <key>`（或 `x-api-key`，按端点要求）。
- 注意：DeepSeek 另有 OpenAI 兼容端点，**不要混用**；本项目用 Anthropic 兼容端点。
- 参考：https://api-docs.deepseek.com/quick_start/agent_integrations/claude_code

## 3. 待实测确认（阶段一）
- [ ] 官方 SDK `send()` / `stream()` 的实际 TypeScript 签名与返回结构。
- [ ] 工具调用事件在流式输出中如何暴露（用于 WS `tool_request` 消息）。
- [ ] `manual` 权限模式下，工具执行前的「批准钩子」如何接入（决定 2.8 协议与 4.2 UI 设计）。
- [ ] 是否需要本地安装 Claude Code 原生二进制（部分官方 SDK 依赖 native binary），影响打包（→ Q3）。
- [ ] 首字延迟实测（目标 <1s）。

## 4. 进程通信与端口
- 双进程仅 `127.0.0.1` 通信，不暴露外网。
- Node 端口动态分配（高位），WPF 启动子进程时通过环境变量注入并协商。
- 流式用 WebSocket（`ws` 库），非流式/配置/会话/工具用 HTTP。

## 5. 安全要点
- DeepSeek API Key：WPF 用 Windows **DPAPI**（`ProtectedData`）加密存储，per-user；启动 Node 时以环境变量注入，不落明文。
- Agent 含 Bash/文件读写：默认 `manual` 权限，危险操作弹窗批准 + 全量日志。
- 本地 HTTP/WS 服务绑定 `127.0.0.1`，避免被局域网访问。

## 6. 视觉/动画
- 方案：**序列帧动画**（状态→PNG 序列→定时器切换）。
- MVP 用占位帧；正式素材待定（Q2）。
- WPF 渲染：`Image` + 帧源切换 / `WriteableBitmap`，视性能选。

## 7. 非功能基线（验收用）
内存 WPF<150MB / Node<100MB｜CPU 空闲<5%｜非流式<3s｜首字<1s｜启动<5s｜超时30s｜崩溃自动重启。
兼容：Windows 10(1809+) / Win11，.NET 8 Desktop Runtime，Node 18+。

## 8. 参考资料
- 设计文档：`docs/plans/2026-06-20-desk-pet-design.md`
- MCP 协议：https://modelcontextprotocol.io
- VPet（设计参考，不复用代码）：https://github.com/LorisYounger/VPet
