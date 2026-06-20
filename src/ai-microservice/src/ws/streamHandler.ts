/**
 * WebSocket /stream handler. One streaming chat per connection at a time.
 *   C -> S  {type:"chat"|"tool_approval", ...}
 *   S -> C  {type:"token"|"tool_request"|"tool_result"|"done"|"error", ...}
 *
 * Manual tool approval: when canUseTool fires during streaming, we emit
 * tool_request and AWAIT the client's tool_approval — the query() iteration
 * is paused at the canUseTool gate until the client responds.
 */
import { WebSocket } from "ws";
import { adapter } from "../sdk/ClaudeCodeAdapter.js";
import { sessionStore } from "../sessions/SessionStore.js";
import { logger } from "../logger.js";
import { config } from "../config.js";
import type { ApprovalDecision, ClientMessage, PermissionMode, ServerEvent } from "../types.js";

interface PendingApproval {
  resolve: (decision: ApprovalDecision) => void;
  toolName: string;
  timer: NodeJS.Timeout;
}

// Per-connection state (WeakMap keyed on ws so cleanup is automatic on disconnect).
const streamingFlags = new WeakMap<WebSocket, boolean>();
const sdkSessionIds = new WeakMap<WebSocket, string>();
const pendingApprovals = new WeakMap<WebSocket, Map<string, PendingApproval>>();

function pendings(ws: WebSocket): Map<string, PendingApproval> {
  let m = pendingApprovals.get(ws);
  if (!m) { m = new Map(); pendingApprovals.set(ws, m); }
  return m;
}

export function handleStreamConnection(ws: WebSocket): void {
  streamingFlags.set(ws, false);
  sdkSessionIds.set(ws, "");

  ws.on("message", async (raw) => {
    let msg: ClientMessage;
    try {
      msg = JSON.parse(raw.toString("utf8")) as ClientMessage;
    } catch {
      send(ws, { type: "error", code: "PARSE", message: "invalid JSON" });
      return;
    }

    if (msg.type === "tool_approval") {
      resolvePending(ws, msg.callId, msg.approved);
      return;
    }

    if (msg.type !== "chat") {
      send(ws, { type: "error", code: "UNKNOWN_TYPE", message: `unexpected: ${(msg as { type: string }).type}` });
      return;
    }

    if (streamingFlags.get(ws)) {
      send(ws, { type: "error", code: "BUSY", message: "connection already streaming" });
      return;
    }

    await runStream(ws, msg);
  });

  ws.on("close", () => rejectAll(ws, "connection closed"));
  ws.on("error", (err) => { logger.error({ err: err.message }, "ws error"); rejectAll(ws, "ws error"); });
}

function resolvePending(ws: WebSocket, callId: string, approved: boolean): void {
  const entry = pendings(ws).get(callId);
  if (!entry) { logger.warn({ callId }, "unsolicited tool_approval"); return; }
  pendings(ws).delete(callId);
  clearTimeout(entry.timer);
  entry.resolve({ behavior: approved ? "allow" : "deny", message: approved ? "" : "user denied" });
}

function rejectAll(ws: WebSocket, reason: string): void {
  for (const [, entry] of pendings(ws)) {
    clearTimeout(entry.timer);
    entry.resolve({ behavior: "deny", message: reason });
  }
  pendings(ws).clear();
}

async function runStream(ws: WebSocket, msg: Extract<ClientMessage, { type: "chat" }>): Promise<void> {
  const session = sessionStore.getOrCreate(msg.sessionId, msg.systemPrompt, msg.permissionMode);
  streamingFlags.set(ws, true);

  let callCounter = 0;
  const toolCallIds = new Map<string, string>();

  const approveTool = async (
    toolName: string,
    input: Record<string, unknown>,
    _callId: string,
  ): Promise<ApprovalDecision> => {
    const callId = `${toolName}-${++callCounter}-${Date.now()}`;
    toolCallIds.set(toolName, callId);

    return new Promise<ApprovalDecision>((resolve) => {
      const timer = setTimeout(() => {
        pendings(ws).delete(callId);
        logger.warn({ callId, tool: toolName }, "tool approval timeout, denying");
        resolve({ behavior: "deny", message: "approval timeout" });
      }, config.toolApprovalTimeoutMs);

      pendings(ws).set(callId, { resolve, toolName, timer });
      send(ws, { type: "tool_request", callId, tool: toolName, input });
    });
  };

  try {
    for await (const event of adapter.stream(msg.prompt, {
      sessionId: session.sessionId,
      systemPrompt: session.systemPrompt,
      permissionMode: (session.permissionMode ?? "default") as PermissionMode,
      resumeSdkSessionId: session.sdkSessionId,
      approveTool,
    })) {
      if (event.type === "token") {
        send(ws, { type: "token", content: event.content });
      } else if (event.type === "tool_result") {
        const callId = toolCallIds.get(event.tool);
        send(ws, { type: "tool_result", callId: callId ?? "", result: event.result, success: event.success });
        toolCallIds.delete(event.tool);
      } else if (event.type === "done") {
        const sdkId = event.sdkSessionId;
        if (sdkId) { sdkSessionIds.set(ws, sdkId); sessionStore.setSdkSessionId(session.sessionId, sdkId); }
        sessionStore.recordTurn(session.sessionId);
        send(ws, { type: "done", sessionId: session.sessionId, usage: event.usage });
      } else if (event.type === "error") {
        send(ws, { type: "error", code: event.code, message: event.message });
      }
    }
  } catch (err) {
    const message = err instanceof Error ? err.message : String(err);
    logger.error({ err: message }, "stream failed");
    send(ws, { type: "error", code: "STREAM_ERROR", message });
  } finally {
    streamingFlags.set(ws, false);
    rejectAll(ws, "stream ended");
  }
}

function send(ws: WebSocket, event: ServerEvent): void {
  if (ws.readyState !== WebSocket.OPEN) return;
  try { ws.send(JSON.stringify(event)); } catch (err) {
    logger.error({ err: (err as Error).message }, "ws send failed");
  }
}
