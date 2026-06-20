/**
 * Smoke 1.6 / 1.8 — tool use + manual permission approval.
 * Asks the model to use WebSearch. The `canUseTool` callback is the manual-mode
 * approval hook — in production this is exactly where the WebSocket
 * tool_request <-> tool_approval round-trip happens (see design §5.1).
 *
 * Run: npm run smoke:tool
 */
import "dotenv/config";
import { query, type PermissionResult } from "@anthropic-ai/claude-agent-sdk";
import { baseOptions, requireApiKey } from "./shared";

requireApiKey();

// SMOKE policy: allow only read-only/network tools, auto-deny the rest.
// (Production routes every request through the WPF approval dialog.)
const READONLY_TOOLS = ["WebSearch", "WebFetch", "Read", "Glob", "Grep"];

const conversation = query({
  prompt:
    "请使用 WebSearch 工具搜索「桌面宠物 2026」，然后用一句话告诉我你搜到了什么。",
  options: baseOptions({
    canUseTool: async (toolName, input): Promise<PermissionResult> => {
      console.log(`\n[canUseTool] tool=${toolName}`);
      console.log(`[canUseTool] input=${JSON.stringify(input).slice(0, 160)}`);
      const allow = READONLY_TOOLS.includes(toolName);
      console.log(`[canUseTool] -> ${allow ? "allow" : "deny"} (smoke policy)`);
      return allow
        ? { behavior: "allow" }
        : { behavior: "deny", message: `smoke: ${toolName} not in allowlist` };
    },
  }),
});

for await (const msg of conversation) {
  if (msg.type === "assistant") {
    const content = (
      msg.message as { content?: Array<{ type: string; text?: string; name?: string; input?: unknown }> }
    ).content;
    for (const block of content ?? []) {
      if (block.type === "text" && block.text) console.log(`[text] ${block.text}`);
      if (block.type === "tool_use")
        console.log(`[tool_use] ${block.name}(${JSON.stringify(block.input).slice(0, 140)})`);
    }
  } else if (msg.type === "user") {
    const content = (
      msg as { message?: { content?: Array<{ type: string; content?: unknown }> } }
    ).message?.content;
    for (const block of content ?? []) {
      if (block.type === "tool_result")
        console.log(`[tool_result] ${JSON.stringify(block.content).slice(0, 220)}`);
    }
  } else if (msg.type === "result") {
    const r = msg as unknown as {
      subtype: string;
      num_turns: number;
      permission_denials: unknown[];
      result: string;
    };
    console.log(
      `\n[result] subtype=${r.subtype} turns=${r.num_turns} denials=${r.permission_denials?.length ?? 0}`
    );
    console.log(`[result] ${r.result}`);
  } else {
    console.log(`[${msg.type}]`);
  }
}
