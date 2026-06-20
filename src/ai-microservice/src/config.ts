/**
 * Microservice configuration. Loaded once from environment (with .env via
 * dotenv). See findings.md §10 for why we use DEEPSEEK_* vars and avoid
 * ANTHROPIC_BASE_URL (which is hijacked by the host's GLM session).
 */
import "dotenv/config";

function readPort(value: string | undefined, fallback = 0): number {
  const n = Number(value);
  return Number.isInteger(n) && n > 0 && n < 65536 ? n : fallback;
}

export interface AppConfig {
  /** 0 = let the OS assign a free high port (ProcessManager reads it from stdout). */
  port: number;
  host: string;
  deepseek: {
    apiKey: string;
    baseUrl: string;
    model: string;
  };
  /** Default permission mode passed to the SDK. UI "manual" -> SDK "default". */
  defaultPermissionMode: string;
  /** Per-request timeout (ms) for non-streaming chat. */
  requestTimeoutMs: number;
  /** How long to wait for a client's tool_approval (ms) before denying. */
  toolApprovalTimeoutMs: number;
  logLevel: string;
}

function failMissing(name: string): never {
  // eslint-disable-next-line no-console
  console.error(`[config] Missing required env var: ${name}`);
  process.exit(1);
}

const apiKey = process.env.DEEPSEEK_API_KEY ?? "";
if (!apiKey) failMissing("DEEPSEEK_API_KEY");

export const config: AppConfig = {
  port: readPort(process.env.PORT, 0),
  host: process.env.HOST ?? "127.0.0.1",
  deepseek: {
    apiKey,
    baseUrl: process.env.DEEPSEEK_BASE_URL ?? "https://api.deepseek.com/anthropic",
    model: process.env.DEEPSEEK_MODEL ?? "deepseek-v4-flash",
  },
  defaultPermissionMode: "default",
  requestTimeoutMs: readPort(process.env.REQUEST_TIMEOUT_MS, 30_000),
  toolApprovalTimeoutMs: readPort(process.env.TOOL_APPROVAL_TIMEOUT_MS, 60_000),
  logLevel: process.env.LOG_LEVEL ?? "info",
};
