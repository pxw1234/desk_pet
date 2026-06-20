/**
 * Shared smoke-test helpers.
 *
 * Resolves Q1 (real SDK API): official package is `@anthropic-ai/claude-agent-sdk`,
 * routed to DeepSeek via its Anthropic-compatible endpoint by overriding the
 * subprocess env (ANTHROPIC_BASE_URL / ANTHROPIC_API_KEY / model mapping).
 */
import type { Options, SDKMessage } from "@anthropic-ai/claude-agent-sdk";

// NOTE: read from dedicated vars (DEEPSEEK_*) — do NOT read ANTHROPIC_BASE_URL,
// because that one is often set globally (e.g. to a GLM/Zhipu endpoint) and
// dotenv does not override existing process.env values, so it would hijack us.
export const DEEPSEEK_BASE_URL =
  process.env.DEEPSEEK_BASE_URL ?? "https://api.deepseek.com/anthropic";

export const DEEPSEEK_API_KEY =
  process.env.DEEPSEEK_API_KEY ?? process.env.ANTHROPIC_API_KEY ?? "";

export const MODEL = process.env.DEEPSEEK_MODEL ?? process.env.MODEL ?? "deepseek-v4-flash";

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
 * Gotcha 1: `env` REPLACES the subprocess environment entirely, so we spread
 * process.env first — then STRIP any inherited Anthropic creds/URL that belong
 * to the host machine's own Claude/GLM session (ANTHROPIC_AUTH_TOKEN, the global
 * ANTHROPIC_BASE_URL pointing elsewhere), otherwise they hijack our DeepSeek
 * routing and auth.
 *
 * Gotcha 2 (validated by smoke): Claude Code uses SEVERAL model slots internally
 * (main + small/fast "haiku" + sonnet/opus slots for side tasks). Its defaults
 * are `claude-3-5-haiku-*` etc., which DeepSeek rejects with "模型不存在".
 * DeepSeek's /anthropic endpoint is lenient and maps many aliases to one model,
 * so we override EVERY model slot to a DeepSeek-accepted name.
 */
export function baseOptions(overrides: Partial<Options> = {}): Options {
  const env: Record<string, string | undefined> = { ...process.env };
  // Strip inherited host-session Anthropic config that would override us.
  delete env.ANTHROPIC_AUTH_TOKEN;
  delete env.ANTHROPIC_BASE_URL;
  delete env.ANTHROPIC_API_KEY;
  delete env.ANTHROPIC_MODEL;
  delete env.ANTHROPIC_SMALL_FAST_MODEL;

  return {
    model: MODEL,
    permissionMode: "default", // our "manual" maps to SDK "default"
    // Isolation mode: do NOT load ~/.claude/settings.json (which on this machine
    // forces a GLM/Zhipu endpoint+token+model that would override our DeepSeek env).
    settingSources: [],
    env: {
      ...env,
      ANTHROPIC_BASE_URL: DEEPSEEK_BASE_URL,
      ANTHROPIC_API_KEY: DEEPSEEK_API_KEY,
      // Cover every model slot Claude Code may read.
      ANTHROPIC_MODEL: MODEL,
      ANTHROPIC_SMALL_FAST_MODEL: MODEL,
      ANTHROPIC_DEFAULT_HAIKU_MODEL: MODEL,
      ANTHROPIC_DEFAULT_SONNET_MODEL: MODEL,
      ANTHROPIC_DEFAULT_OPUS_MODEL: MODEL,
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
