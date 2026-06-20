/**
 * Smoke 1.5 — streaming via query() with includePartialMessages (maps to sdk.stream()).
 * Prints each text delta as it arrives (typewriter), measures first-delta latency
 * to validate the <1s first-byte requirement.
 *
 * Run: npm run smoke:stream
 */
import "dotenv/config";
import { query } from "@anthropic-ai/claude-agent-sdk";
import { baseOptions, requireApiKey } from "./shared";

requireApiKey();

const conversation = query({
  prompt: "写一首四行小诗，主题是「深夜陪我写代码的桌面小猫」。",
  options: baseOptions({ includePartialMessages: true }),
});

const startedAt = Date.now();
let firstDeltaAt = 0;
let chars = 0;

process.stdout.write("\n========== STREAM ==========\n");

for await (const msg of conversation) {
  if (msg.type === "stream_event") {
    const e = msg.event as {
      type: string;
      delta?: { type: string; text?: string };
    };
    if (
      e.type === "content_block_delta" &&
      e.delta?.type === "text_delta" &&
      e.delta.text
    ) {
      if (!firstDeltaAt) firstDeltaAt = Date.now();
      process.stdout.write(e.delta.text);
      chars += e.delta.text.length;
    }
  } else if (msg.type === "result") {
    const r = msg as unknown as {
      ttft_ms?: number | null;
      duration_ms: number;
      total_cost_usd: number;
      session_id: string;
    };
    process.stdout.write("\n\n========== DONE ==========\n");
    console.log(
      `ttft (sdk reported) : ${r.ttft_ms != null ? `${r.ttft_ms}ms` : "n/a"}`
    );
    console.log(
      `ttft (measured)     : ${firstDeltaAt ? `${firstDeltaAt - startedAt}ms` : "n/a"}`
    );
    console.log(`streamed chars      : ${chars}`);
    console.log(
      `duration            : ${r.duration_ms}ms | cost: $${r.total_cost_usd.toFixed(6)} | session: ${r.session_id}`
    );
  }
}
