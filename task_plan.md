# AI 桌宠 — 实现计划（task_plan）

> 主文档：`docs/plans/2026-06-20-desk-pet-design.md`（设计评审已通过）
> 发现记录：`findings.md`　会话日志：`progress.md`

## 目标
WPF + .NET 8 桌宠主进程 + Node.js + TS AI 微服务子进程。微服务封装官方 `@anthropic-ai/claude-code-sdk`，接入 DeepSeek Anthropic 兼容端点（`deepseek-v4-flash`）。双进程 localhost HTTP+WS 通信，WPF 守护子进程。

## 关键决策（已锁定）
从零自建 WPF｜保留 Node 微服务层｜序列帧动画｜全 Agent 能力默认 `manual` 权限｜官方 SDK。
8 项默认：WS 流式｜DPAPI 存 Key｜启发式情感分析｜内存会话存储｜Express｜Serilog/pino｜动态端口｜预设回复降级。

## 阶段进度总览
| 阶段 | 状态 | 周期 |
|---|---|---|
| 一·技术验证 | ✅ 完成（smoke 全部实测通过） | 第1周 |
| 二·微服务开发 | ✅ 完成（全部 API 端点可运行，端到端 chat 验证通过） | 第2-3周 |
| 三·WPF 集成 | 🔄 代码完成（构建通过，待桌面实测） | 第4-5周 |
| 四·功能增强 | ✅ 核心完成（MoodEngine + 联动 + 角色设定 + 降级） | 第6-7周 |
| 五·测试发布 | ⬜ 未开始 | 第8-9周 |

---

## 阶段一：技术验证（第1周）
**目标**：打通官方 SDK ↔ DeepSeek，验证流式/非流式/工具调用。**验收**：脚本独立可跑，三项均成功。**产出**：SDK 测试脚本。

- [x] 1.1 建立 monorepo 骨架：`src/DeskPet`、`src/ai-microservice`、`assets/sprites`、`packaging/`
- [x] 1.2 初始化 Node 项目：`package.json`、`tsconfig.json`（ESLint/Prettier 待补，非阻塞）
- [x] 1.3 安装官方 SDK —— **实测修正为 `@anthropic-ai/claude-agent-sdk@0.3.183`**（原 `claude-code-sdk` 包名不存在）
- [x] 1.4 smoke 非流式 ✅ 实测通过（`deepseek-v4-flash`，返回完整中文回复）
- [x] 1.5 smoke 流式 ✅ 实测通过（逐 token 打字机 OK）；**ttft≈1667ms，超 <1s 目标 → 阶段五优化**
- [x] 1.6 smoke 工具 ✅ 机制通过 / ⚠️ WebSearch 不可用（执行报 ZodError，见 findings §4）
- [x] 1.7 接入细节回填 `findings.md`（§1–§4、§10）
- [x] 1.8 `manual` 批准流程 ✅ 实测：`canUseTool` 钩子触发 18 次并正确 allow/deny

> ✅ 风险点（官方 SDK API 形态）已解决：见 `findings.md` §3。
> ✅ 环境路由坑（GLM 会话劫持）已解决：`settingSources:[]` + 独立 `DEEPSEEK_*` 变量 + 清除继承的 Anthropic env，见 findings §10。**阶段二 ClaudeCodeAdapter 必须沿用此逻辑。**
> ⚠️ 设计需补 caveat：服务端工具（WebSearch/WebFetch）经 DeepSeek 可能不可用 → 建议用 MCP 客户端搜索工具替代（影响 2.6/4.3）。

---

## 阶段二：微服务开发（第2-3周）
**目标**：独立可运行的 AI 微服务 v1。**验收**：所有 HTTP 端点可用、WS 流式通、health 正常。**产出**：`ai-microservice`。

- [x] 2.1 Express + TS 骨架（`server.ts`），动态端口监听 `127.0.0.1` ✅
- [x] 2.2 `ClaudeCodeAdapter`：封装 `send/stream`，注入 DeepSeek 配置与 `settingSources:[]` 环境隔离 ✅ 沿用阶段一 findings §10
- [x] 2.3 `SessionStore`：内存 `Map` + `sdkSessionId` 多轮 resume ✅
- [x] 2.4 路由 `POST /api/chat`（非流式；HTTP 路径 safe-list 工具批准）✅ 端到端实测通过
- [x] 2.5 路由 会话：`POST/GET/DELETE /api/session` ✅
- [x] 2.6 路由 工具：`GET /api/tools`、`POST /api/tool/execute`（MVP 仅本地工具 / decision b）✅
- [x] 2.7 路由 配置：`POST /api/config/model`、`POST /api/config/permission` ✅
- [x] 2.8 WebSocket `/stream`（`streamHandler`）：`chat/token/tool_request/tool_approval/tool_result/done/error` 协议 ✅
- [x] 2.9 `GET /api/health`（status/uptime/pid）✅
- [x] 2.10 pino 日志 + 滚动文件 ✅
- [x] 2.11 错误处理中间件 ✅
- [ ] 2.12 微服务单元测试（待补，非阻塞）
- [x] 2.13 启动入口：`config.ts` 读取环境变量（`DEEPSEEK_*` 变量，含 dotenv）✅

---

## 阶段三：WPF 集成（第4-5周）
**目标**：联通 AI 的桌宠原型。**验收**：启动→Node 自动拉起→可非流式对话→气泡显示→动画切换。**产出**：`DeskPet` v1。

- [x] 3.1 创建 WPF .NET 6.0 项目骨架（`CommunityToolkit.Mvvm`；SDK 8 到位后改 `net8.0-windows`）✅
- [x] 3.2 透明、置顶、无边框宠物主窗口（拖拽移动、双击切换聊天）✅
- [x] 3.3 `ProcessManager`：spawn Node（注入 `DEEPSEEK_*` env 变量）、轮询 health 等就绪（10s）、心跳监控（5s 间隔）、崩溃指数退避重启（1/2/4/8s，上限5次）、优雅 kill ✅
- [x] 3.4 `SecretStore`：DPAPI `ProtectedData` 加密存储 API Key + BaseURL ✅
- [x] 3.5 `AiServiceClient` HTTP：`ChatAsync/CreateSession/GetHistory/ClearSession/ExecuteTool/SetModel/SetPermission/Health` 全部 8 个方法 ✅
- [x] 3.6 `AiServiceClient` WS：`ChatStreamAsync`（`ClientWebSocket`，逐 token 回调、tool_request/tool_result/done/error 事件分发）✅
- [x] 3.7 `SpriteAnimator` 序列帧引擎（状态→帧列表、`DispatcherTimer` 帧切换、`CurrentFrame` 属性绑定）✅
- [x] 3.8 准备占位序列帧素材（5 个状态×4 帧，程序生成 PNG）✅
- [x] 3.9 基础聊天 UI（输入框、聊天气泡、回车发送、双击宠物唤起面板）✅
- [x] 3.10 设置面板（`SettingsWindow`：API Key / BaseURL / 模型）✅
- [x] 3.11 Serilog 日志 + 按天滚动文件 ✅

---

## 阶段四：功能增强（第6-7周）
**目标**：功能完整的 AI 桌宠。**验收**：流式打字机、工具批准、角色设定、心情/动画联动均工作。**产出**：完整版。

- [ ] 4.1 流式打字机效果完善（平滑追加、光标动效）
- [ ] 4.2 `manual` 权限工具批准 UI（`tool_request` 弹窗→批准/拒绝→回发 `tool_approval`）
- [ ] 4.3 手动工具触发入口（如「搜网页」按钮 → `POST /api/tool/execute`）
- [ ] 4.4 角色设定（System Prompt 持久化，对话时注入）
- [ ] 4.5 `MoodEngine` 启发式情感分析（emoji+关键词 → 情绪标签 happy/excited/sad/thinking/neutral）
- [ ] 4.6 `PetState` 养成系统（心情值/饥饿值 + 衰减/恢复定时器，钳制 0~100）
- [ ] 4.7 情感→心情→动画联动（回复后改 mood、切对应状态帧）
- [ ] 4.8 降级：API 不可用时使用本地预设回复列表随机返回 + 「AI 离线」指示 + 手动重启按钮
- [ ] 4.9 错误提示与重试（超时/WS 断线，保留已收文本）

---

## 阶段五：测试发布（第8-9周）
**目标**：可发布正式版。**验收**：测试通过、达成性能指标、产出安装包。**产出**：发布版。

- [ ] 5.1 WPF 单元测试（AiServiceClient mock、MoodEngine、PetState、ProcessManager 守护逻辑）
- [ ] 5.2 Node 微服务单元测试补全
- [ ] 5.3 集成/E2E：启动→对话→回复+动画；工具批准流；Node 崩溃→自动重启
- [ ] 5.4 性能调优（WPF<150MB、Node<100MB、CPU<5%、非流式<3s、首字<1s、启动<5s）
- [ ] 5.5 Bug 修复
- [ ] 5.6 打包：Node 运行时随应用分发、.NET 自包含、安装程序（WiX/MSIX/Inno Setup）
- [ ] 5.7 文档：README、部署、配置、System Prompt 示例

---

## 决策日志
| 日期 | 决策 | 理由 |
|---|---|---|
| 2026-06-20 | 弃用 `@lasercat/claude-code-sdk-ts`，改用官方 SDK | 非官方版 8 个月未更新，接口不兼容风险 |
| 2026-06-20 | 经 DeepSeek Anthropic 兼容端点接入 | Claude Code SDK 原生 Anthropic 协议，`https://api.deepseek.com/anthropic` 兼容 |
| 2026-06-20 | 默认 `manual` 权限 | 全能力 Agent 含 Bash，需人工批准危险操作 |

## 待解决问题（Open Questions）
- [x] Q1：官方 SDK 实际包名与 API 形态 —— **已解决**（见 `findings.md` §1/§3）
- [ ] Q2：序列帧正式美术素材来源（MVP 用占位帧）
- [ ] Q3：Node 运行时随 WPF 分发的具体打包方式（阶段五定）
