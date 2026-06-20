/**
 * Shared smoke-test helpers.
 *
 * Resolves Q1 (real SDK API): official package is `@anthropic-ai/claude-agent-sdk`,
 * routed to DeepSeek via its Anthropic-compatible endpoint by overriding the
 * subprocess env (ANTHROPIC_BASE_URL / ANTHROPIC_API_KEY / model mapping).
 */
import type { Options, SDKMessage } from "@anthropic-ai/claude-agent-sdk";

export const DEEPSEEK_BASE_URL =
  process.env.ANTHROPIC_BASE_URL ?? "https://api.deepseek.com/anthropic";

export const DEEPSEEK_API_KEY =
  process.env.DEEPSEEK_API_KEY ?? process.env.ANTHROPIC_API_KEY ?? "";

export const MODEL = process.env.MODEL ?? "deepseek-v4-flash";

/** Exit with guidance if no API key is configured. */
export function requireApiKey(): string {
  if (!DEEPSEEK_API_KEY) {
    console.error(
      [
        "",
        "[!] Missing DEEPSEEK_API_KEY.",
        "    1. Get a key at https://platform.deepseek.com",
        "    2. Copy .env.example -> .env  (in src/ai-microservice/)",
        "    3. Paste the key into DEEPSEEK_API_KEY=",
        "",
      ].join("\n")
    );
    process.exit(1);
  }
  return DEEPSEEK_API_KEY;
}

/**
 * Build SDK Options routed to DeepSeek.
 *
 * Gotcha: `env` REPLACES the subprocess environment entirely, so we spread
 * process.env first. Claude Code also uses a small/fast model for side tasks
 * (title generation etc.) — we map BOTH the main and small model to DeepSeek,
 * otherwise it falls back to `claude-haiku` and fails on a DeepSeek endpoint.
 */
export function baseOptions(overrides: Partial<Options> = {}): Options {
  return {
    model: MODEL,
    permissionMode: "default", // our "manual" maps to SDK "default"
    env: {
      ...process.env,
      ANTHROPIC_BASE_URL: DEEPSEEK_BASE_URL,
      ANTHROPIC_API_KEY: DEEPSEEK_API_KEY,
      ANTHROPIC_MODEL: MODEL,
      ANTHROPIC_SMALL_FAST_MODEL: MODEL,
    },
    ...overrides,
  };
}

/** Concatenate text blocks from a complete assistant message. */
export function extractAssistantText(msg: SDKMessage): string {
  if (msg.type !== "assistant") return "";
  let text = "";
  const content = (msg.message as { content?: Array<{ type: string; text?: string }> })
    .content;
  for (const block of content ?? []) {
    if (block.type === "text" && block.text) text += block.text;
  }
  return text;
}
