/**
 * POST /api/chat — non-streaming chat.
 *
 * HTTP non-streaming path can't be interactive, so tool approval uses a
 * server-side safe-list policy: read-only local tools auto-allowed, mutating
 * tools (Bash/Write/Edit) auto-denied (logged). Interactive approval is on
 * the WebSocket /stream path (see ws/streamHandler.ts).
 */
import { Router } from "express";
import { adapter } from "../sdk/ClaudeCodeAdapter.js";
import { sessionStore } from "../sessions/SessionStore.js";
import { logger } from "../logger.js";
import type { ChatRequest } from "../types.js";

export const chatRouter = Router();

const READONLY = new Set(["Read", "Glob", "Grep"]);

function httpApproval(toolName: string, input: Record<string, unknown>) {
  const allow = READONLY.has(toolName);
  logger.warn({ tool: toolName, allow, input: JSON.stringify(input).slice(0, 120) }, "HTTP tool auto-policy");
  return Promise.resolve(
    allow
      ? ({ behavior: "allow" as const })
      : ({ behavior: "deny" as const, message: `HTTP path auto-denies ${toolName}; use streaming for interactive approval` }),
  );
}

chatRouter.post("/chat", async (req, res) => {
  const body = req.body as ChatRequest;
  if (!body?.prompt || typeof body.prompt !== "string") {
    return res.status(400).json({ error: "prompt is required (string)" });
  }

  const session = sessionStore.getOrCreate(body.sessionId, body.systemPrompt, body.permissionMode);

  try {
    const result = await adapter.send(body.prompt, {
      sessionId: session.sessionId,
      systemPrompt: session.systemPrompt,
      permissionMode: session.permissionMode as never,
      resumeSdkSessionId: session.sdkSessionId,
      approveTool: httpApproval,
    });

    // Persist SDK session id so the next turn can resume multi-turn conversation.
    if (result.sdkSessionId) sessionStore.setSdkSessionId(session.sessionId, result.sdkSessionId);
    sessionStore.recordTurn(session.sessionId);

    res.json({
      reply: result.reply,
      sessionId: session.sessionId,
      usage: result.usage,
      toolCalls: result.toolCalls,
    });
  } catch (err) {
    const message = err instanceof Error ? err.message : String(err);
    const code = (err as { code?: string }).code ?? "CHAT_ERROR";
    logger.error({ code, message }, "chat failed");
    res.status(502).json({ error: message, code });
  }
});
