# AI 桌宠（Desk Pet）设计文档

- **日期**：2026-06-20
- **状态**：已通过头脑风暴评审，待生成实现计划
- **来源需求**：`原始需求.txt`

---

## 1. 背景与目标

构建一个 Windows 桌面 AI 宠物：兼具陪伴（聊天、养成、动画）与 Agent 能力（可在本机调用工具）。采用「WPF 桌宠主进程 + Node.js AI 微服务子进程」的双进程架构，AI 能力由官方 Claude Code SDK 接入 DeepSeek 大模型（`deepseek-v4-flash`）提供。

**成功标准**
- 用户可通过桌宠进行多轮/流式对话，呈现打字机效果。
- 桌宠具备 Agent 能力（WebSearch、文件读写、Bash 等），默认 `manual` 权限，危险操作经用户批准。
- AI 回复经情感分析联动宠物心情值与动画。
- Node 子进程崩溃可自动重启；API 不可用时降级为本地预设回复。
- 满足非功能指标（见第 9 节）。

---

## 2. 关键决策

### 2.1 架构级决策（已与用户确认）
| 决策项 | 选择 | 说明 |
|---|---|---|
| 桌宠起点 | 从零自建 WPF + .NET 8 | 不复用 VPet 代码，无开源协议约束，架构干净 |
| AI 接入架构 | 保留 Node.js + Claude Code SDK 微服务层 | 复用 SDK 的多轮上下文/Token 追踪/上下文压缩/权限系统/MCP |
| 视觉/动画 | 序列帧动画 | 按状态切换帧序列，轻量、免费、完全可控 |
| Agent 能力 | 全能力，默认 `manual` 权限 | SDK 全部工具可用，改动类操作先弹窗批准 |
| SDK 包 | 官方 `@anthropic-ai/claude-code-sdk` | 持续维护；原需求点名的 `@lasercat/claude-code-sdk-ts` 为非官方且已停滞（8 个月未更新），弃用 |

### 2.2 默认决策（已与用户确认，无更改）
| # | 决策点 | 默认值 | 理由 |
|---|---|---|---|
| 1 | 流式传输协议 | WebSocket 长连接 | 需求要求"优先 WS""首字延迟<1s"，低延迟双向 |
| 2 | API Key 来源与存储 | 用户自备 DeepSeek Key；DPAPI 加密存本地；启动 Node 时以环境变量注入 | 安全；需求风险栏已要求支持自备 Key |
| 3 | 情感分析方式 | WPF 端轻量关键词/Emoji 启发式（不额外调模型）→ 改心情值 | 零成本/零延迟，后续可升级为模型结构化输出 |
| 4 | 会话存储 | 内存 `Map` + 可选落盘 JSON | 单用户桌面，无需 Redis/DB |
| 5 | HTTP 框架 | Express | 尊重原需求 |
| 6 | 日志 | WPF 用 Serilog，Node 用 pino，均滚动文件 | 双端各自记录 |
| 7 | 默认端口 | Node 监听 `127.0.0.1:<动态高位端口>`，启动时协商 | 仅本机通信，动态端口避免冲突 |
| 8 | 降级回复 | API 不可用时 WPF 用本地预设回复列表随机返回 | 需求明确要求 |

---

## 3. 系统架构总览

双进程模型：WPF 桌宠（主进程）+ Node.js AI 微服务（子进程）。

```
┌─────────────────────────────────────────────────────────┐
│  WPF 桌宠主进程 (.NET 8)                                 │
│  ┌──────────┐  ┌──────────────┐  ┌──────────────────┐    │
│  │ 序列帧    │  │ AiServiceClient│ │ ProcessManager   │    │
│  │ 动画引擎  │  │ (HTTP+WS)     │  │ (拉起/守护/关闭)  │    │
│  ├──────────┤  ├──────────────┤  ├──────────────────┤    │
│  │ 养成系统  │  │ 聊天气泡 UI    │  │ 设置/角色/Key存储 │    │
│  │(心情/饥饿)│  │ 输入框/快捷键 │  │ (DPAPI)          │    │
│  └──────────┘  └──────┬───────┘  └────────┬─────────┘    │
│                       │ HTTP(REST)         │ 进程控制     │
│                       │ WebSocket(流式)     │ spawn/kill  │
└───────────────────────┼─────────────────────┼────────────┘
                        ▼                     ▼
┌─────────────────────────────────────────────────────────┐
│  Node.js AI 微服务子进程 (Express + TS)                  │
│  ┌────────────┐ ┌───────────┐ ┌──────────────────────┐   │
│  │ 路由层      │ │ 会话存储   │ │ SDK 适配层            │   │
│  │/api/chat    │ │(内存Map+  │ │ @anthropic-ai/        │   │
│  │/api/session │ │ 落盘JSON) │ │ claude-code-sdk       │   │
│  │/api/tools   │ │           │ │ → DeepSeek 兼容端点    │   │
│  │/api/config  │ │           │ │ (manual 权限模式)      │   │
│  └────────────┘ └───────────┘ └──────────────────────┘   │
└────────────────────────────┬────────────────────────────┘
                             ▼
                  DeepSeek API (Anthropic 兼容端点)
                  https://api.deepseek.com/anthropic
                  model: deepseek-v4-flash
```

**核心约束**：WPF 是父进程，对 Node 子进程有完全生命周期控制；子进程崩溃由父进程守护重启；二者仅通过 `localhost` 通信（不暴露外网）。

---

## 4. 组件设计

### 4.1 WPF 端
- **`ProcessManager`**：启动 Node 子进程（注入端口、API Key 等环境变量）、`/api/health` 心跳、崩溃自动重启（指数退避）、应用退出时优雅 kill。
- **`AiServiceClient`**：封装 HTTP（非流式 + 配置/会话/工具）与 WebSocket（流式）。方法：`ChatAsync / ChatStreamAsync / CreateSession / GetHistory / ClearSession / ExecuteTool / SetModel / SetPermission`。
- **`SpriteAnimator`（序列帧引擎）**：按「状态」加载帧序列（空闲/开心/思考/说话/睡觉…），定时切换帧；状态切换由养成系统/对话事件触发。
- **`PetState`（养成系统）**：心情值、饥饿值等属性 + 衰减/恢复定时器；AI 回复经情感分析后改写心情值并触发动画。
- **`MoodEngine`**：对回复文本做启发式情感打分（emoji + 关键词），输出情绪标签。
- **`ChatViewModel` + 聊天 UI**：输入框、流式打字机气泡、快捷键（双击宠物唤起）、设置面板（System Prompt、模型、权限、API Key）。
- **`SecretStore`**：用 Windows DPAPI 加密存储 DeepSeek API Key（per-user）。

### 4.2 Node.js 端
- **Express HTTP 服务 + ws WebSocket 服务**。
- **`ClaudeCodeAdapter`**：封装官方 SDK 的 `send()`/`stream()`，注入 DeepSeek 兼容配置（baseURL、apiKey、model 映射、默认 `manual` 权限）。
- **`SessionStore`**：内存 `Map<sessionId, {history, config}>`，可选定时落盘 JSON 以恢复历史。
- **`ToolGateway`**：代理 SDK 的工具调用结果；列出可用工具、手动触发工具（manual 模式下仍走权限校验）。
- **`Logger`**：pino 结构化日志 + 滚动文件。

---

## 5. 微服务 API 契约

所有端点仅监听 `127.0.0.1:<动态端口>`，请求/响应均为 JSON。

### 5.1 对话
**`POST /api/chat`**（非流式，映射 `sdk.send()`）
```jsonc
// 请求
{ "prompt": "你好", "sessionId": "abc123",          // 可选
  "systemPrompt": "你是一只傲娇猫娘",                // 可选
  "permissionMode": "manual" }                      // 可选,默认 manual
// 响应
{ "reply": "喵～你好呀",
  "sessionId": "abc123",
  "usage": { "inputTokens": 120, "outputTokens": 35, "totalTokens": 155 },
  "toolCalls": [ /* 若触发工具 */ ] }
```

**WebSocket `/stream`**（流式，映射 `sdk.stream()`）
```jsonc
// 客户端发
{ "type": "chat", "prompt": "...", "sessionId": "...", "systemPrompt": "...", "permissionMode": "manual" }
{ "type": "tool_approval", "callId": "...", "approved": true }   // manual 模式批准工具
// 服务端推
{ "type": "token", "content": "喵" }                              // 逐字
{ "type": "tool_request", "callId":"...", "tool":"Bash", "args":{...} }  // 请求批准
{ "type": "tool_result", "callId":"...", "result":"..." }
{ "type": "done", "sessionId":"...", "usage":{...} }
{ "type": "error", "code":"TIMEOUT", "message":"..." }
```

### 5.2 会话管理
| 方法 | 路径 | 请求 | 响应 |
|---|---|---|---|
| POST | `/api/session` | `{systemPrompt?}` | `{sessionId}` |
| GET | `/api/session/{id}/history` | — | `{messages:[{role,content,timestamp}]}` |
| DELETE | `/api/session/{id}` | — | `{success:true}` |

### 5.3 工具
| 方法 | 路径 | 说明 |
|---|---|---|
| GET | `/api/tools` | 返回 `{tools:[{name,description,category}]}` |
| POST | `/api/tool/execute` | `{tool,args}` → `{result,success}`；危险工具（Bash/Write）即便手动触发也记日志 |

### 5.4 配置
| 方法 | 路径 | 请求 |
|---|---|---|
| POST | `/api/config/model` | `{model:"deepseek-v4-flash"}` |
| POST | `/api/config/permission` | `{mode:"auto"\|"manual"\|"plan"\|"bypass"}` |

### 5.5 健康（守护用）
`GET /api/health` → `{status:"ok", uptime, pid}` —— `ProcessManager` 用它做心跳。

---

## 6. 关键数据流

- **A. 非流式聊天**：输入框 → `ChatAsync` → `POST /api/chat` → `sdk.send()` → 返回 → 气泡显示 + 情感启发式 → 改 `PetState.mood` → 切动画。
- **B. 流式聊天（WS，核心体验）**：`ChatStreamAsync` 建 WS → 发 `{type:"chat"}` → Node `sdk.stream()` 逐 token 推 `{type:"token"}` → WPF 打字机追加 → 遇 `{type:"tool_request"}` 暂停弹批准框 → 用户批准发 `{type:"tool_approval"}` → 续推 → `{type:"done"}` 收尾 + 情感联动。
- **C. 手动工具触发**：UI 点「搜网页」→ `ExecuteTool` → `POST /api/tool/execute` → 结果回填气泡。
- **D. 情感→心情→动画**：回复文本 → 启发式打分（emoji + 关键词）→ 情绪标签 `{happy/excited/sad/thinking/neutral}` → `mood += delta`（钳制 0~100）→ `SpriteAnimator.setState(对应状态帧序列)`。
- **E. 进程生命周期**：启动 spawn（注入 port+Key 环境变量）→ 轮询 `/api/health` 等就绪 → 心跳监控 → 崩溃则指数退避重启（1/2/4/8s，上限 5 次）→ 超限则降级（预设回复 + 「AI 离线」指示 + 手动重启按钮）→ 退出时 SIGTERM→等待→SIGKILL。

---

## 7. 错误处理与降级

| 故障 | 处理 |
|---|---|
| 请求超时（>30s） | 中止 → 提示「超时」+ 重试按钮 |
| Node 崩溃 | 指数退避自动重启，5 次后降级 |
| DeepSeek 429/5xx | Node 退避重试，失败则 WPF 用预设回复列表 |
| WS 中途断开 | 保留已收文本 + 提示重连/重试 |
| 工具执行失败 | 错误回填工具结果，模型继续 |
| manual 模式拒绝工具 | 跳过工具，告知模型，继续对话 |

---

## 8. 工程结构（Monorepo）
```
desk_pet/
├── docs/plans/2026-06-20-desk-pet-design.md   ← 本设计文档
├── 原始需求.txt
├── src/
│   ├── DeskPet/                    # WPF .NET 8
│   │   ├── MainWindow/  Animation/SpriteAnimator.cs  Pet/{PetState,MoodEngine}.cs
│   │   ├── Services/{ProcessManager,AiServiceClient,SecretStore}.cs
│   │   ├── Views/{ChatView,SettingsView}.xaml   Config/   Tests/
│   ├── ai-microservice/            # Node + TS
│   │   ├── src/{server.ts, routes/*, ws/streamHandler.ts,
│   │   │       sdk/ClaudeCodeAdapter.ts, sessions/SessionStore.ts, tools/, logger.ts}
│   │   └── tests/
│   └── shared/contracts.ts         # 共享类型(可选)
├── assets/sprites/                 # 序列帧
└── packaging/                      # 安装包脚本
```

---

## 9. 非功能需求

| 类别 | 指标 | 目标 |
|---|---|---|
| 性能-内存 | 空闲时 WPF | < 150MB |
| 性能-内存 | 空闲时 Node 微服务 | < 100MB |
| 性能-CPU | 空闲时 | < 5% |
| 性能-响应 | 非流式 | < 3 秒 |
| 性能-响应 | 流式首字延迟 | < 1 秒 |
| 启动 | 整体应用启动 | < 5 秒 |
| 可靠性 | 进程守护 | Node 崩溃后自动重启 |
| 超时 | 单次对话请求 | 30 秒 |
| 降级 | API 不可用 | 本地预设回复列表 |
| 兼容性 | 操作系统 | Windows 10 (1809+) / Windows 11 |
| 兼容性 | 运行时 | .NET 8 Desktop Runtime、Node.js 18+ |
| 可维护性 | 日志 | WPF(Serilog) 与 Node(pino) 分别记录 |
| 可维护性 | 配置 | 配置文件或 UI 修改 AI 相关配置 |

## 10. 测试策略
- **Node 微服务**：路由单元测试、SessionStore 单元、ClaudeCodeAdapter（mock SDK）单元、SDK+DeepSeek 集成冒烟。
- **WPF**：AiServiceClient（mock HTTP/WS）单元、MoodEngine 启发式单元、PetState 逻辑单元、ProcessManager 守护逻辑单元。
- **集成/E2E**：启动应用 → 对话 → 见回复与动画；manual 工具批准流；Node 崩溃→自动重启。

---

## 11. 开发里程碑

| 阶段 | 周期 | 核心任务 | 产出 |
|---|---|---|---|
| 一·技术验证 | 第1周 | 搭 Node 环境；官方 SDK + DeepSeek 兼容端点 smoke 测试；验证流式/非流式能通 | 可跑的 SDK 测试脚本 |
| 二·微服务 | 第2-3周 | Express + 路由 + 会话存储 + WS + 日志 + health；可独立运行 | AI 微服务 v1 |
| 三·WPF 集成 | 第4-5周 | ProcessManager + AiServiceClient + 透明置顶宠物窗 + 序列帧引擎 + 基础聊天 UI | 联通 AI 的桌宠原型 |
| 四·功能增强 | 第6-7周 | 流式打字机 + 角色设定 + 心情引擎/动画联动 + 工具调用与 manual 批准 UI | 功能完整版 |
| 五·测试发布 | 第8-9周 | 单元/集成/E2E 测试 + 性能调优 + 打包安装程序 | 可发布正式版 |

---

## 12. 风险与应对

| 风险 | 影响 | 应对 |
|---|---|---|
| Node 微服务启动失败 | AI 功能完全不可用 | 自动重试 + 手动重启入口 + 降级预设回复 |
| API 调用费用过高 | 长期运营成本 | 支持自备 API Key；使用量统计与限额设置 |
| claude-code-sdk 版本更新 | 接口不兼容 | 锁定 SDK 版本；`ClaudeCodeAdapter` 抽象层隔离变化 |
| 进程间通信延迟 | 对话体验卡顿 | WebSocket 长连接；优化消息序列化 |
| Bash 等危险工具误用 | 本机数据/安全风险 | 默认 `manual` 权限；危险操作弹窗批准 + 全量日志 |
| 序列帧美术资源缺失 | 表现力受限 | MVP 用占位帧起步；后续替换正式素材 |

---

## 13. 参考资源
- 官方 Claude Code/Agent SDK：https://www.npmjs.com/package/@anthropic-ai/claude-code-sdk
- DeepSeek 接入 Claude Code：https://api-docs.deepseek.com/quick_start/agent_integrations/claude_code
- DeepSeek Anthropic 兼容端点：`https://api.deepseek.com/anthropic`
- VPet 主仓库（设计参考，不复用代码）：https://github.com/LorisYounger/VPet
- MCP 协议文档：https://modelcontextprotocol.io
