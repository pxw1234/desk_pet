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
