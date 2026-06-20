/**
 * Shared request/response and event types for the microservice API.
 * Mirrors the contract in docs/plans/2026-06-20-desk-pet-design.md §5.
 */

export type PermissionMode = "default" | "acceptEdits" | "bypassPermissions" | "plan" | "dontAsk" | "auto";

// ---------- Chat ----------
export interface ChatRequest {
  prompt: string;
  sessionId?: string;
  systemPrompt?: string;
  permissionMode?: PermissionMode;
}

export interface Usage {
  inputTokens?: number;
  outputTokens?: number;
  totalTokens?: number;
}

export interface ToolCall {
  name: string;
  input: Record<string, unknown>;
}

export interface ChatResponse {
  reply: string;
  sessionId: string;
  usage?: Usage;
  toolCalls?: ToolCall[];
}

// ---------- Session ----------
export interface SessionMessage {
  role: string;
  content: string;
  timestamp: number;
}

// ---------- Tools ----------
export interface ToolInfo {
  name: string;
  description: string;
  category: string;
}

export interface ToolExecuteRequest {
  tool: string;
  args: Record<string, unknown>;
  sessionId?: string;
  systemPrompt?: string;
}

export interface ToolExecuteResponse {
  result: string;
  success: boolean;
  sessionId?: string;
}

// ---------- Config ----------
export interface SetModelRequest {
  model: string;
}

export interface SetPermissionRequest {
  mode: PermissionMode;
}

// ---------- Health ----------
export interface HealthResponse {
  status: string;
  uptime: number;
  pid: number;
}

// ---------- WebSocket streaming events ----------
// Server -> client
export type ServerEvent =
  | { type: "token"; content: string }
  | { type: "tool_request"; callId: string; tool: string; input: Record<string, unknown> }
  | { type: "tool_result"; callId: string; result: string; success: boolean }
  | { type: "done"; sessionId: string; usage?: Usage }
  | { type: "error"; code: string; message: string };

// Client -> server
export type ClientMessage =
  | { type: "chat"; prompt: string; sessionId?: string; systemPrompt?: string; permissionMode?: PermissionMode }
  | { type: "tool_approval"; callId: string; approved: boolean };

/** Adapter-level approval decision (maps to SDK PermissionResult). */
export type ApprovalDecision =
  | { behavior: "allow" }
  | { behavior: "deny"; message: string };

/** A function the adapter calls to ask whether a tool may run. */
export type ApproveTool = (
  toolName: string,
  input: Record<string, unknown>,
  callId: string
) => Promise<ApprovalDecision>;
