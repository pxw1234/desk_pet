/**
 * ToolGateway — lists available tools and runs manually-triggered tool execution.
 * MVP scope (decision b): LOCAL_TOOLS only. WebSearch/WebFetch are excluded
 * (they fail via DeepSeek, findings §4); web search returns later via MCP.
 */
import { adapter } from "../sdk/ClaudeCodeAdapter.js";
import { sessionStore } from "../sessions/SessionStore.js";
import type { ApproveTool, ToolExecuteRequest, ToolExecuteResponse, ToolInfo } from "../types.js";
import { LOCAL_TOOLS } from "../sdk/options.js";

const TOOL_INFO: Record<string, ToolInfo> = {
  Read: { name: "Read", description: "读取本地文件内容", category: "filesystem" },
  Write: { name: "Write", description: "写入本地文件", category: "filesystem" },
  Edit: { name: "Edit", description: "编辑本地文件（字符串替换）", category: "filesystem" },
  Bash: { name: "Bash", description: "执行 shell 命令（manual 默认需批准）", category: "execution" },
  Glob: { name: "Glob", description: "按 glob 模式查找文件", category: "search" },
  Grep: { name: "Grep", description: "在文件内容中搜索", category: "search" },
  NotebookEdit: { name: "NotebookEdit", description: "编辑 Jupyter notebook 单元", category: "filesystem" },
};

export function listTools(): ToolInfo[] {
  return LOCAL_TOOLS.map((name) => TOOL_INFO[name]).filter(Boolean);
}

/**
 * Manually trigger a specific tool. Implemented as a constrained agent query
 * restricted to the single requested tool — the model performs the call and we
 * return its result text. Dangerous tools (Bash/Write/Edit) still respect the
 * manual approval policy configured per request.
 */
export async function executeTool(
  req: ToolExecuteRequest,
  approveTool?: ApproveTool,
): Promise<ToolExecuteResponse> {
  const { tool, args, sessionId, systemPrompt } = req;

  if (!LOCAL_TOOLS.includes(tool)) {
    return { result: `工具 ${tool} 不可用（MVP 仅支持本地工具）`, success: false };
  }

  const session = sessionStore.getOrCreate(sessionId, systemPrompt);
  const prompt = `请只使用 ${tool} 工具执行以下任务，参数：${JSON.stringify(args)}。完成后用一句话汇报结果。`;

  try {
    const res = await adapter.send(prompt, {
      sessionId: session.sessionId,
      systemPrompt: session.systemPrompt,
      resumeSdkSessionId: session.sdkSessionId,
      approveTool: approveTool
        ? (name, input, callId) => approveTool(name, input, callId)
        : undefined,
    });
    if (res.sessionId && session.sdkSessionId === undefined) {
      // adapter.send returns our sessionId; sdk id captured separately via stream path.
    }
    sessionStore.recordTurn(session.sessionId);
    return { result: res.reply, success: true, sessionId: session.sessionId };
  } catch (err) {
    return {
      result: err instanceof Error ? err.message : String(err),
      success: false,
      sessionId: session.sessionId,
    };
  }
}
