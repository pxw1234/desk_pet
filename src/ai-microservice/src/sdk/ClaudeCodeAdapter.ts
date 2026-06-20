/**
 * ClaudeCodeAdapter — the one place that touches @anthropic-ai/claude-agent-sdk.
 * Encapsulates DeepSeek routing (via buildSdkOptions), multi-turn resume, and
 * message parsing. All other modules depend on this, never on the SDK directly,
 * so SDK upgrades only touch here (design risk: "SDK 版本更新" mitigation).
 */
import { query, type Options, type SDKMessage } from "@anthropic-ai/claude-agent-sdk";
import { logger } from "../logger.js";
import { buildSdkOptions, LOCAL_TOOLS } from "./options.js";
import type {
  ApproveTool,
  ChatResponse,
  PermissionMode,
  ToolCall,
  Usage,
} from "../types.js";

export interface AdapterCallParams {
  sessionId?: string;
  systemPrompt?: string;
  permissionMode?: PermissionMode;
  /** SDK session id to resume (multi-turn). */
  resumeSdkSessionId?: string;
  approveTool?: ApproveTool;
  /** Abort the underlying query. */
  signal?: AbortSignal;
}

/** Events emitted by stream(). WS handler maps these to the wire protocol. */
export type AdapterEvent =
  | { type: "token"; content: string }
  | { type: "tool_result"; tool: string; result: string; success: boolean }
  | { type: "done"; sdkSessionId: string; usage?: Usage }
  | { type: "error"; code: string; message: string };

interface ContentBlock {
  type: string;
  text?: string;
  name?: string;
  input?: Record<string, unknown>;
  content?: unknown;
  is_error?: boolean;
}

interface ResultLike {
  subtype?: string;
  session_id?: string;
  usage?: { input_tokens?: number; output_tokens?: number };
  result?: string;
  is_error?: boolean;
}

function usageFrom(r: ResultLike): Usage | undefined {
  if (!r.usage) return undefined;
  const inputTokens = r.usage.input_tokens ?? 0;
  const outputTokens = r.usage.output_tokens ?? 0;
  return { inputTokens, outputTokens, totalTokens: inputTokens + outputTokens };
}

function extractBlocks(msg: SDKMessage): ContentBlock[] {
  const message = (msg as { message?: { content?: ContentBlock[] } }).message;
  return message?.content ?? [];
}

export interface AdapterSendResult extends ChatResponse {
  /** SDK's internal session id — store it to resume multi-turn next call. */
  sdkSessionId: string;
}

export class ClaudeCodeAdapter {
  /** Non-streaming chat. Maps to design's sdk.send(). */
  async send(prompt: string, params: AdapterCallParams = {}): Promise<AdapterSendResult> {
    const options = this.buildOptions(params);
    const conversation = query({ prompt, options });

    let reply = "";
    const toolCalls: ToolCall[] = [];
    let usage: Usage | undefined;
    let sdkSessionId = params.resumeSdkSessionId ?? "";

    try {
      for await (const msg of conversation) {
        if (msg.type === "assistant") {
          for (const block of extractBlocks(msg)) {
            if (block.type === "text" && block.text) reply += block.text;
            if (block.type === "tool_use" && block.name) {
              toolCalls.push({ name: block.name, input: block.input ?? {} });
            }
          }
        } else if (msg.type === "result") {
          const r = msg as unknown as ResultLike;
          sdkSessionId = r.session_id ?? sdkSessionId;
          usage = usageFrom(r);
        }
      }
    } catch (err) {
      throw toAppError(err);
    }

    return {
      reply,
      sessionId: params.sessionId ?? sdkSessionId,
      sdkSessionId,
      usage,
      toolCalls,
    };
  }

  /** Streaming chat. Async generator of token/tool_result/done/error. */
  async *stream(prompt: string, params: AdapterCallParams = {}): AsyncGenerator<AdapterEvent> {
    const options = this.buildOptions({ ...params, includePartial: true });
    const conversation = query({ prompt, options });

    try {
      for await (const msg of conversation) {
        if (msg.type === "stream_event") {
          const e = msg.event as { type: string; delta?: { type: string; text?: string } };
          if (e.type === "content_block_delta" && e.delta?.type === "text_delta" && e.delta.text) {
            yield { type: "token", content: e.delta.text };
          }
        } else if (msg.type === "user") {
          // tool_result blocks come back on the user message
          for (const block of extractBlocks(msg)) {
            if (block.type === "tool_result") {
              yield {
                type: "tool_result",
                tool: "(tool)",
                result: stringifyResult(block.content),
                success: block.is_error !== true,
              };
            }
          }
        } else if (msg.type === "result") {
          const r = msg as unknown as ResultLike;
          yield { type: "done", sdkSessionId: r.session_id ?? "", usage: usageFrom(r) };
        }
      }
    } catch (err) {
      const e = toAppError(err);
      yield { type: "error", code: e.code, message: e.message };
    }
  }

  private buildOptions(params: AdapterCallParams & { includePartial?: boolean }): Options {
    const opts = buildSdkOptions({
      systemPrompt: params.systemPrompt,
      permissionMode: params.permissionMode,
      tools: LOCAL_TOOLS,
      approveTool: params.approveTool,
    });
    if (params.resumeSdkSessionId) (opts as Options & { resume?: string }).resume = params.resumeSdkSessionId;
    if (params.signal) opts.abortController = new AbortController(); // bound externally if needed
    if (params.includePartial) opts.includePartialMessages = true;
    return opts;
  }
}

function stringifyResult(content: unknown): string {
  if (typeof content === "string") return content.slice(0, 500);
  try {
    return JSON.stringify(content).slice(0, 500);
  } catch {
    return "(non-serializable tool result)";
  }
}

export class AppError extends Error {
  constructor(
    public code: string,
    message: string,
  ) {
    super(message);
    this.name = "AppError";
  }
}

function toAppError(err: unknown): AppError {
  const msg = err instanceof Error ? err.message : String(err);
  logger.error({ err: msg }, "SDK query failed");
  if (/401|令牌|auth/i.test(msg)) return new AppError("AUTH", msg);
  if (/429|rate/i.test(msg)) return new AppError("RATE_LIMIT", msg);
  if (/timeout|aborted/i.test(msg)) return new AppError("TIMEOUT", msg);
  return new AppError("SDK_ERROR", msg);
}

export const adapter = new ClaudeCodeAdapter();
