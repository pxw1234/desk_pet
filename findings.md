# AI 桌宠 — 发现与研究（findings）

> 技术调研结论、关键配置、风险与待验证项。每次调研/实测后更新。

## 1. SDK 包选型【2026-06-20 实测确认】
- **官方 SDK**：`@anthropic-ai/claude-agent-sdk`（v0.3.183，入口 `sdk.mjs`/`sdk.d.ts`）。**这是本项目唯一使用包**。
  - 导入：`import { query, type Options, type SDKMessage, type PermissionResult } from "@anthropic-ai/claude-agent-sdk"`
  - 它内部通过 `optionalDependencies`（如 `@anthropic-ai/claude-agent-sdk-win32-x64`）捆绑平台原生二进制，无需单独安装 CLI。
- `@anthropic-ai/claude-code`（v2.1.183）：只是 CLI 本体（`bin/claude.exe`），**不直接作为 SDK 导入**，不要依赖。
- **弃用**：`@lasercat/claude-code-sdk-ts`（原需求点名）——非官方、8 个月未更新。
- 参考：https://www.npmjs.com/package/@anthropic-ai/claude-agent-sdk

## 2. DeepSeek 接入（关键技术路径）
- DeepSeek **Anthropic 兼容端点**：`https://api.deepseek.com/anthropic`，原生兼容 Claude Code SDK，无需改协议层。
- 注入方式：通过 SDK 的 `options.env` 设置 `ANTHROPIC_BASE_URL` / `ANTHROPIC_API_KEY`（**注意 `env` 会整体替换子进程环境，必须先 `...process.env`**）。
- 模型：`deepseek-v4-flash`。
- ⚠️ **双模型 gotcha**：Claude Code 内部除主模型外还会用「小/快模型」做辅助任务（标题生成等）。接入 DeepSeek 时**必须同时映射** `ANTHROPIC_MODEL` 与 `ANTHROPIC_SMALL_FAST_MODEL`，否则会回退到 `claude-haiku` 在 DeepSeek 端点上失败。

## 3. 官方 SDK 实测 API（Q1 已解决）
### 核心调用
```ts
query({ prompt: string, options?: Options }): Query   // Query 是 AsyncIterable<SDKMessage>
for await (const msg of conversation) { /* 按 msg.type 分发 */ }
```
- 非流式：不设 `includePartialMessages`，消费 `type:'assistant'` 的完整消息取文本。
- 流式：`includePartialMessages: true`，消费 `type:'stream_event'`，其 `event` 为 Anthropic 原生流事件（`content_block_delta` + `text_delta` 即逐字 token）。
- **首字延迟**：流式 `stream_event` 上带 `ttft_ms`，`result` 消息也带 `ttft_ms`/`ttft_stream_ms`，可直接量化 <1s 目标。

### 关键 Options 字段（阶段二 ClaudeCodeAdapter 依据）
| 字段 | 用途 |
|---|---|
| `model: string` | 模型 id（deepseek-v4-flash） |
| `systemPrompt: string \| string[] \| {...}` | **角色设定注入点**（桌宠性格/背景） |
| `permissionMode: PermissionMode` | 权限模式（见下表） |
| `env: { ...process.env, ANTHROPIC_* }` | DeepSeek 端点/Key 注入 |
| `canUseTool: CanUseTool` | **manual 批准钩子**——返回 `{behavior:'allow'\|'deny',...}`。生产中此处挂 WS `tool_request`↔`tool_approval` |
| `tools: string[] \| {preset:'claude_code'}` | 限制可用工具集 |
| `allowedTools: string[]` | 自动放行（不弹批准）的工具 |
| `includePartialMessages: boolean` | 开启逐 token 流式 |
| `pathToClaudeCodeExecutable` | 一般无需设置（自动定位捆绑二进制） |

### PermissionMode 实际取值（修正设计文档）
SDK 真实值：`'default' | 'acceptEdits' | 'bypassPermissions' | 'plan' | 'dontAsk' | 'auto'`。
- 设计中的 **"manual" → 映射为 `'default'`**（逐个询问）。
- "bypass" → `'bypassPermissions'`；"plan" → `'plan'`；"auto" → `'auto'`。
- API 暴露的 `POST /api/config/permission` 入参需做这层映射。

### 消息结构
- `SDKAssistantMessage`（`type:'assistant'`）：`message.content[]` 内含 `{type:'text',text}` 与 `{type:'tool_use',name,input}` 块。
- `SDKResultMessage`（`type:'result'`，subtype `success|error`）：含 `result`(最终文本)、`usage`、`total_cost_usd`、`session_id`、`num_turns`、`duration_ms`、`ttft_ms`、`permission_denials`。
- 工具结果以 `type:'user'` 消息的 `tool_result` 块回流。

## 4. 阶段一 smoke 验证结果【2026-06-20 实测，全部通过（含 caveat）】
- [x] **smoke:send（非流式）✅** — `query()` 调通 DeepSeek，返回完整中文回复，`subtype=success`，有 `session_id`。
- [x] **smoke:stream（流式）✅** — `includePartialMessages:true` 逐 token 正常，打字机效果 OK。**首字延迟 ttft≈1667ms（SDK 上报）/ 2416ms（实测含 spawn）**，**超过 <1s 目标**（冷启动 spawn 占大头；微服务常驻子进程后可改善，列为阶段五优化项）。
- [x] **smoke:tool（工具调用 + manual 批准）✅ 机制可用 / ⚠️ WebSearch 不可用**：
  - `canUseTool` 钩子**实测触发 18 次**，对 `WebSearch({query})` 每次正确返回 `allow` —— **manual 批准机制完全可用**（决定 WS `tool_request`↔`tool_approval` 协议可行）。
  - 但 WebSearch **执行**时报 `ZodError`（9 次）、`denials=6`：Claude Code 的服务端搜索工具经 DeepSeek 路由不可用。**设计需补 caveat**：「全能力」中服务端工具（WebSearch/WebFetch）可能不可用，建议改用 MCP 客户端搜索工具替代。
- [x] DeepSeek 端点**对模型名极宽容**：curl 实测 `deepseek-chat`/`deepseek-v4-flash`/`deepseek-coder` 甚至 `claude-3-5-haiku-*` 都被接受并映射到 `deepseek-v4-flash`。因此阶段一早期的"模型不存在"错误**并非模型名问题**，而是环境路由问题（见 §10）。

## 10. 关键运营要点：环境路由隔离【阶段一最大坑】
**现象**：smoke 一律报 `[1211][模型不存在]`，错误格式实为 GLM/智谱格式（非 DeepSeek 的 JSON error）。

**根因**：本机 Claude Code 经 GLM/智谱运行，`~/.claude/settings.json` 的 `env` 块强制：
```
ANTHROPIC_AUTH_TOKEN=<GLM 令牌>  ANTHROPIC_BASE_URL=https://open.bigmodel.cn/api/anthropic  ANTHROPIC_MODEL=glm-5.2 ...
```
Claude Code 启动子进程时**叠加该 settings env，覆盖 `options.env`**；且 dotenv **不覆盖已存在的 `process.env`**。二者叠加导致 SDK 实际打智谱、用 GLM 令牌，于是 `deepseek-*`"模型不存在"。

**解法（已写入 `smoke/shared.ts`，阶段二微服务必须沿用）**：
1. `Options.settingSources = []`（SDK 隔离模式，不读任何文件系统 settings）。
2. base URL/Key 用**独立变量名** `DEEPSEEK_BASE_URL`/`DEEPSEEK_API_KEY`，**不要读 `ANTHROPIC_BASE_URL`**。
3. 构建 `options.env` 时先 `delete` 继承的 `ANTHROPIC_AUTH_TOKEN`/`ANTHROPIC_BASE_URL`/`ANTHROPIC_API_KEY`/`ANTHROPIC_MODEL`，再注入 DeepSeek 值，并覆盖全部模型槽位（`ANTHROPIC_MODEL`/`SMALL_FAST`/`DEFAULT_HAIKU/SONNET/OPUS`）。

> ⚠️ 阶段二 `ClaudeCodeAdapter` 必须复刻 `smoke/shared.ts` 的 `baseOptions()` 逻辑，否则在用户机器上会再次被 GLM 会话劫持。

## 5. 进程通信与端口
- 双进程仅 `127.0.0.1` 通信，不暴露外网。
- Node 端口动态分配（高位），WPF 启动子进程时环境变量注入并协商。
- 流式用 WebSocket（`ws`），非流式/配置/会话/工具用 HTTP。

## 6. 安全要点
- DeepSeek API Key：WPF 用 Windows **DPAPI**（`ProtectedData`）加密存储，per-user；启动 Node 时以环境变量注入。
- Agent 含 Bash/文件读写：默认 `manual`（=SDK `default`），危险操作经 `canUseTool` 弹窗批准 + 全量日志。
- 本地服务绑定 `127.0.0.1`。

## 7. 视觉/动画
- 序列帧动画（状态→PNG 序列→定时器切换）；MVP 占位帧（Q2）。

## 8. 非功能基线
内存 WPF<150MB / Node<100MB｜CPU 空闲<5%｜非流式<3s｜首字<1s｜启动<5s｜超时30s｜崩溃自动重启。
兼容：Win10(1809+) / Win11，.NET 8 Desktop Runtime，Node 18+（实测环境 Node v22.21.1）。

## 9. 参考资料
- 设计文档：`docs/plans/2026-06-20-desk-pet-design.md`
- DeepSeek 接入 Claude Code：https://api-docs.deepseek.com/quick_start/agent_integrations/claude_code
- MCP 协议：https://modelcontextprotocol.io
- VPet（设计参考，不复用代码）：https://github.com/LorisYounger/VPet
