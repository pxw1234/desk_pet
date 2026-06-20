/**
 * Build SDK Options routed to DeepSeek. Canonical version of the logic proven
 * in smoke/shared.ts — see findings.md §10 for the full rationale.
 *
 * Three things must hold or the host's GLM/Zhipu session hijacks us:
 *   1. settingSources: []   — don't load ~/.claude/settings.json
 *   2. strip inherited ANTHROPIC_AUTH_TOKEN / BASE_URL / API_KEY / MODEL
 *   3. override every model slot to a DeepSeek-accepted name
 */
import type { Options, PermissionMode } from "@anthropic-ai/claude-agent-sdk";
import { config } from "../config.js";
import type { ApproveTool, PermissionMode as AppPermissionMode } from "../types.js";

export interface BuildOptionsInput {
  systemPrompt?: string;
  permissionMode?: AppPermissionMode;
  /** Restrict the built-in tool set. MVP: local tools only (no WebSearch/WebFetch). */
  tools?: string[];
  /** If provided, becomes the SDK canUseTool callback (manual approval hook). */
  approveTool?: ApproveTool;
  /** Extra abort signal / turn cap hooks. */
  maxTurns?: number;
}

const MODEL = config.deepseek.model;

export function buildSdkOptions(input: BuildOptionsInput = {}): Options {
  // Start from inherited env, then strip the host's Anthropic/GTK session vars.
  const env: Record<string, string | undefined> = { ...process.env };
  delete env.ANTHROPIC_AUTH_TOKEN;
  delete env.ANTHROPIC_BASE_URL;
  delete env.ANTHROPIC_API_KEY;
  delete env.ANTHROPIC_MODEL;
  delete env.ANTHROPIC_SMALL_FAST_MODEL;

  const options: Options = {
    model: MODEL,
    // SDK isolation mode — do not read filesystem settings (GLM hijack guard).
    settingSources: [],
    env: {
      ...env,
      ANTHROPIC_BASE_URL: config.deepseek.baseUrl,
      ANTHROPIC_API_KEY: config.deepseek.apiKey,
      ANTHROPIC_MODEL: MODEL,
      ANTHROPIC_SMALL_FAST_MODEL: MODEL,
      ANTHROPIC_DEFAULT_HAIKU_MODEL: MODEL,
      ANTHROPIC_DEFAULT_SONNET_MODEL: MODEL,
      ANTHROPIC_DEFAULT_OPUS_MODEL: MODEL,
    },
    permissionMode: (input.permissionMode ?? "default") as PermissionMode,
  };

  if (input.systemPrompt) options.systemPrompt = input.systemPrompt;
  if (input.tools) options.tools = input.tools;
  if (typeof input.maxTurns === "number") options.maxTurns = input.maxTurns;

  if (input.approveTool) {
    const approve = input.approveTool;
    options.canUseTool = async (toolName, toolInput) => {
      const callId = `${toolName}-${Date.now()}-${Math.floor(Math.random() * 1e6)}`;
      const decision = await approve(toolName, toolInput, callId);
      return decision.behavior === "allow"
        ? { behavior: "allow" as const }
        : { behavior: "deny" as const, message: decision.message };
    };
  }

  return options;
}

/**
 * MVP local-only tool set. Server-side tools (WebSearch/WebFetch) are excluded
 * because they fail with ZodError when routed through DeepSeek (findings §4).
 * Decision (b): web search deferred to a future MCP client tool.
 */
export const LOCAL_TOOLS = [
  "Read",
  "Write",
  "Edit",
  "Bash",
  "Glob",
  "Grep",
  "NotebookEdit",
];
