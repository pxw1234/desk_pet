# AI 桌宠 — 会话日志（progress）

## 2026-06-20 · 规划启动会话
**完成**
- 读取并解码 `原始需求.txt`（GBK→UTF-8）。
- 头脑风暴：完成 5 项架构级决策 + 8 项默认决策的澄清与确认。
- 技术核查：弃用停滞的非官方 `@lasercat/claude-code-sdk-ts`，改用官方 SDK；确认经 DeepSeek Anthropic 兼容端点接入可行。
- 编写设计文档 `docs/plans/2026-06-20-desk-pet-design.md`（13 节，含架构图/API/数据流/里程碑/风险）。
- 初始化 Git 仓库，初始提交 `bc90313`（原始需求 + 设计文档）。
- 创建规划三件套：`task_plan.md`、`findings.md`、`progress.md`。
- 按 5 个里程碑把实现任务拆解为可跟踪的勾选项写入 `task_plan.md`。

**当前状态**
- 阶段一～五均 ⬜ 未开始。
- 设计与计划已就绪，待进入阶段一（技术验证）。

**下一步建议**
- 阶段一·技术验证：搭建 Node 环境，跑通官方 SDK ↔ DeepSeek 的流式/非流式/工具调用 smoke 测试，并把 SDK 实际签名回填 `findings.md`（解决 Q1）。

**待解决**
- Q1 官方 SDK 实际 API 形态（阶段一实测）
- Q2 序列帧正式美术素材来源
- Q3 Node 运行时随应用分发的打包方式（阶段五）

---

## 2026-06-20 · 阶段一实现会话
**完成**
- 环境：Node v22.21.1 / npm 10.9.4 / git 2.40.1，工具链就绪。
- 1.1 monorepo 骨架：`src/{DeskPet,ai-microservice/...}`、`assets/sprites`、`packaging/`。
- 1.2 初始化 Node 项目：`package.json`、`tsconfig.json`（ESM + Bundler 解析）。
- 1.3 装官方 SDK —— **重大修正**：`@anthropic-ai/claude-code-sdk` 在 npm 不存在（404），真正包是 `@anthropic-ai/claude-agent-sdk@0.3.183`（`@anthropic-ai/claude-code` 只是 CLI 本体）。
- **Q1 解决**：通读 `sdk.d.ts` 确认真实 API —— `query({prompt,options})` 返回 `AsyncIterable<SDKMessage>`；关键 Options：`model`/`systemPrompt`/`permissionMode`/`env`/`canUseTool`/`tools`/`includePartialMessages`。PermissionMode 实际值 `default|acceptEdits|bypassPermissions|plan|dontAsk|auto`（"manual"→`default`）。发现双模型映射 gotcha。
- 1.4/1.5/1.6/1.8：写 `smoke/smoke-send.ts`（非流式）、`smoke-stream.ts`（流式+ttft 测量）、`smoke-tool.ts`（WebSearch+canUseTool 批准钩子）、`smoke/shared.ts`（DeepSeek 注入配置）+ `.env.example` + `.gitignore`。
- `npx tsc --noEmit` 通过（代码与真实 SDK 类型吻合）。
- 回填 `findings.md`（§1–§3），更新 `task_plan.md` 勾选项与 Open Questions（Q1 已解决）。

**当前状态**
- 阶段一 🔄：脚本全部就绪且 typecheck 通过；**仅差用户提供 `DEEPSEEK_API_KEY` 实跑三个 smoke** 即可验收。
- 阶段二 ClaudeCodeAdapter 设计已被 Q1 结论校正（systemPrompt 注入点、canUseTool=WS 批准钩子、PermissionMode 映射）。

**下一步**
- 用户：在 `src/ai-microservice/.env` 填入 `DEEPSEEK_API_KEY`，依次跑 `npm run smoke:send` / `smoke:stream` / `smoke:tool`。
- 我（拿到实跑结果后）：把首字延迟、工具兼容性等实测值回填 findings §4，关闭阶段一，进入阶段二。

---

## 2026-06-20 · 阶段一 smoke 实测会话（关键）
**完成**
- 用用户提供的 DeepSeek Key 实跑三个 smoke，排除了**两个重大坑**才跑通：
  1. 坑 A：`shared.ts` 误读全局 `ANTHROPIC_BASE_URL`（本机=智谱），且 dotenv 不覆盖已存在 env → 改用独立 `DEEPSEEK_*` 变量。
  2. 坑 B（最大）：`~/.claude/settings.json` 的 env 块强制 GLM/智谱路由，叠加进子进程覆盖 `options.env` → 加 `Options.settingSources=[]`（SDK 隔离模式）解决。
- 写 `smoke/debug-proxy.ts` 捕获实际请求，定位到 SDK 打的是 `open.bigmodel.cn`（智谱）而非 DeepSeek。
- 实测结论（全部回填 findings §4/§10）：
  - 非流式 ✅、流式 ✅（ttft≈1667ms，超 1s 目标）。
  - canUseTool 钩子 ✅ 触发 18 次（manual 批准机制可用）。
  - WebSearch ⚠️ 执行报 ZodError（服务端工具经 DeepSeek 不可用）→ 设计需补 caveat，建议 MCP 客户端搜索替代。
  - DeepSeek 端点对模型名极宽容（多别名 + claude-* 均映射到 deepseek-v4-flash）。
- 阶段一标记 ✅ 完成。

**安全提醒**
- 用户提供 Key 曾在对话暴露 + 写入 `.env`（gitignored）。**验证后请在 DeepSeek 后台轮换该 Key**。

**下一步**
- 进入阶段二·微服务开发；`ClaudeCodeAdapter` 必须复刻 `smoke/shared.ts` 的环境隔离逻辑（settingSources:[] + 清继承 env + 覆盖模型槽位）。
- 阶段二设计微调：WebSearch 不可用 → 工具接口（2.6）/ 手动搜索（4.3）改用 MCP 客户端工具，或降级为"无网搜索"说明。

---

## 2026-06-20 · 阶段二微服务开发
**完成**
- 新增依赖：express、ws、pino + 对应类型包。
- 模型更新：从 `deepseek-v4-flash` → `deepseek-v4-pro`（.env/.env.example/config.ts 同步更新）。
- 决策 (b)：MVP 仅本地工具，联网搜索后续 MCP 补回。
- 实现全部微服务模块（15 个源文件，tsc --noEmit 通过，端到端 REST+chat 实测通过）：

| 层 | 文件 | 说明 |
|---|---|---|
| 配置 | `src/config.ts` | DEEPSEEK_* env 加载 + dotenv，默认端口 0（动态），模型 deepseek-v4-pro |
| 日志 | `src/logger.ts` | pino → stdout + 文件 logs/microservice.log |
| 类型 | `src/types.ts` | 共享请求/响应/事件类型（ChatRequest、SessionMessage、ServerEvent 等） |
| SDK 适配 | `src/sdk/options.ts` | 复刻阶段一 smoke 的 DeepSeek 路由隔离逻辑（settingSources:[], 清 ANTHROPIC_AUTH_TOKEN, 覆盖全部模型槽位）+ MVP 本地工具列表 |
| SDK 适配 | `src/sdk/ClaudeCodeAdapter.ts` | 封装 send(非流式)/stream(流式)，多轮 resume(sdkSessionId)，文本/工具块解析，错误转换 |
| 会话 | `src/sessions/SessionStore.ts` | 内存 Map + sdkSessionId 多轮支持，create/getOrCreate/recordTurn/setSdkSessionId |
| 工具 | `src/tools/ToolGateway.ts` | listTools(7 个本地工具)、executeTool(受限 query) |
| HTTP 路由 | `src/routes/chat.ts` | POST /api/chat（safe-list 自动批准只读工具，拒绝 Bash/Write/Edit） |
| HTTP 路由 | `src/routes/session.ts` | POST/GET/DELETE /api/session/:id |
| HTTP 路由 | `src/routes/tools.ts` | GET /api/tools、POST /api/tool/execute |
| HTTP 路由 | `src/routes/config.ts` | POST /api/config/model、/api/config/permission（含合法值校验） |
| HTTP 路由 | `src/routes/health.ts` | GET /api/health（status/uptime/pid，供 ProcessManager 心跳） |
| WS | `src/ws/streamHandler.ts` | /api/stream WebSocket，chat/token/tool_request/tool_approval/tool_result/done/error 消息协议，交互式 tool 批准（pending promise + 超时 60s） |
| 入口 | `src/server.ts` | Express + WebSocketServer 合并在同一 HTTP server，动态端口，SIGTERM 优雅关闭 |

- 实测：启动服务（端口 9995），health/session/tools 端点正常，POST /api/chat 端到端通过（deepseek-v4-pro 返回猫桌宠角色回复）。
- 阶段二标记 ✅ 完成（仅单元测试 2.12 待补，非阻塞）。

**当前状态**
- 阶段一 ✅ | 阶段二 ✅ | 阶段三 ⬜
- 微服务可独立运行，接受 HTTP/WS 请求，正确路由到 DeepSeek-v4-pro。

**下一步**
- 阶段三·WPF 集成（ProcessManager + AiServiceClient + 宠物窗 + 序列帧 + 基础聊天 UI）。需新建 .NET 8 WPF 项目。
