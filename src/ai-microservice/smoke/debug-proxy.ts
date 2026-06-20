/**
 * Debug proxy: logs every SDK request (method, path, model field) then forwards
 * to DeepSeek's Anthropic endpoint and streams the response back. Used to find
 * which model name the SDK sends on the failing auxiliary call.
 *
 * Run:   npx tsx smoke/debug-proxy.ts
 * Then:  ANTHROPIC_BASE_URL=http://127.0.0.1:8899 npm run smoke:send
 */
import http from "node:http";
import { DEEPSEEK_API_KEY, DEEPSEEK_BASE_URL } from "./shared";

const PORT = Number(process.env.PROXY_PORT ?? 8899);
const UPSTREAM = DEEPSEEK_BASE_URL.replace(/\/$/, "");

const HOP_BY_HOP = new Set([
  "host", "connection", "content-length", "transfer-encoding",
  "keep-alive", "upgrade", "proxy-connection",
]);

const server = http.createServer(async (req, res) => {
  const chunks: Buffer[] = [];
  for await (const c of req) chunks.push(c as Buffer);
  const body = Buffer.concat(chunks);

  let modelInfo = "—";
  let bodyPreview = "";
  try {
    const j = JSON.parse(body.toString("utf8"));
    modelInfo = JSON.stringify(j.model) ?? "—";
    bodyPreview = JSON.stringify({ stream: j.stream, max_tokens: j.max_tokens, system_len: JSON.stringify(j.system ?? "").length, msg0: j.messages?.[0] }).slice(0, 200);
  } catch {
    bodyPreview = `(non-json, ${body.length} bytes)`;
  }
  console.log(`\n[proxy] ${req.method} ${req.url}`);
  console.log(`[proxy]   model=${modelInfo}  ${bodyPreview}`);

  // Forward, passing through SDK headers (already include x-api-key).
  const headers: Record<string, string> = {};
  for (const [k, v] of Object.entries(req.headers)) {
    if (v != null && !HOP_BY_HOP.has(k.toLowerCase())) headers[k] = Array.isArray(v) ? v.join(",") : v;
  }

  let upstream: Response;
  try {
    upstream = await fetch(UPSTREAM + req.url, {
      method: req.method,
      headers,
      body: req.method === "GET" || req.method === "HEAD" ? undefined : body,
    });
  } catch (err) {
    console.log(`[proxy]   UPSTREAM ERROR: ${(err as Error).message}`);
    res.statusCode = 502;
    res.end(JSON.stringify({ error: "proxy upstream error", detail: (err as Error).message }));
    return;
  }

  res.statusCode = upstream.status;
  const ct = upstream.headers.get("content-type");
  if (ct) res.setHeader("content-type", ct);
  console.log(`[proxy]   <- upstream ${upstream.status} ${ct}`);

  if (upstream.body) {
    const reader = upstream.body.getReader();
    let firstChunk = true;
    while (true) {
      const { done, value } = await reader.read();
      if (done) break;
      if (firstChunk) {
        console.log(`[proxy]   first-bytes: ${Buffer.from(value).toString("utf8").slice(0, 160)}`);
        firstChunk = false;
      }
      res.write(value);
    }
  }
  res.end();
});

server.listen(PORT, "127.0.0.1", () =>
  console.log(`[proxy] forwarding http://127.0.0.1:${PORT} -> ${UPSTREAM}`)
);
