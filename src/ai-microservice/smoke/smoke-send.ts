/**
 * Smoke 1.4 — non-streaming chat via query() (maps to sdk.send() in design).
 * Streams SDKMessages internally, accumulates assistant text, prints result+usage.
 *
 * Run: npm run smoke:send   (after putting DEEPSEEK_API_KEY in .env)
 */
import "dotenv/config";
import { query } from "@anthropic-ai/claude-agent-sdk";
import { baseOptions, extractAssistantText, requireApiKey } from "./shared";

requireApiKey();

const conversation = query({
  prompt:
    "你是一只住在用户桌面上的小桌宠。请用一句话做个可爱的自我介绍，并提到你现在由 DeepSeek 驱动。",
  options: baseOptions(),
});

let reply = "";
for await (const msg of conversation) {
  switch (msg.type) {
    case "assistant":
      reply += extractAssistantText(msg);
      console.log(`[assistant] +${extractAssistantText(msg).length} chars`);
      break;
    case "result": {
      const r = msg as unknown as {
        subtype: string;
        num_turns: number;
        total_cost_usd: number;
        usage: unknown;
        session_id: string;
        result: string;
      };
      console.log(
        `\n[result] subtype=${r.subtype} turns=${r.num_turns} cost=$${r.total_cost_usd.toFixed(6)}`
      );
      console.log(`[result] usage=${JSON.stringify(r.usage)}`);
      console.log(`[result] session_id=${r.session_id}`);
      break;
    }
    default:
      console.log(`[${msg.type}]`);
  }
}

console.log("\n========== FINAL REPLY ==========\n");
console.log(reply || "(no text)");
