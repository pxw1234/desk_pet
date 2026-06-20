/**
 * AI microservice entry point. Creates an Express HTTP server, attaches the
 * WebSocket /stream handler, and listens on a configurable host:port (port 0 =
 * OS-assigned, so ProcessManager invents no port conflicts). All configuration
 * comes from src/config.ts (which reads DEEPSEEK_* env vars).
 */
import express from "express";
import { createServer } from "node:http";
import { WebSocketServer } from "ws";
import { config } from "./config.js";
import { logger } from "./logger.js";
import { healthRouter } from "./routes/health.js";
import { chatRouter } from "./routes/chat.js";
import { sessionRouter } from "./routes/session.js";
import { toolsRouter } from "./routes/tools.js";
import { configRouter } from "./routes/config.js";
import { handleStreamConnection } from "./ws/streamHandler.js";

const app = express();
app.use(express.json({ limit: "1mb" }));

// Mount REST routes under /api.
app.use("/api", healthRouter);
app.use("/api", chatRouter);
app.use("/api", sessionRouter);
app.use("/api", toolsRouter);
app.use("/api", configRouter);

// Top-level 404 catch-all.
app.use((_req, res) => { res.status(404).json({ error: "not found" }); });

// Global error handler (uncaught in middleware/routes).
app.use(
  (
    err: Error,
    _req: express.Request,
    res: express.Response,
    _next: express.NextFunction,
  ) => {
    logger.error({ err: err.message }, "unhandled express error");
    res.status(500).json({ error: "internal server error" });
  },
);

const httpServer = createServer(app);

// WebSocket /stream
const wss = new WebSocketServer({ server: httpServer, path: "/api/stream" });
wss.on("connection", (ws) => {
  logger.info("ws client connected");
  handleStreamConnection(ws);
  ws.on("close", () => logger.info("ws client disconnected"));
});

// Shutdown
function onSignal(signal: string) {
  logger.info({ signal }, "received signal, shutting down");
  wss.close();
  httpServer.close();
  process.exit(0);
}
process.once("SIGINT", () => onSignal("SIGINT"));
process.once("SIGTERM", () => onSignal("SIGTERM"));

httpServer.listen(config.port, config.host, () => {
  const addr = httpServer.address();
  const port = typeof addr === "object" && addr ? addr.port : config.port;
  logger.info({ host: config.host, port, model: config.deepseek.model }, "ai-microservice started");
  // Print the resolved port to stdout so ProcessManager can discover it.
  // eslint-disable-next-line no-console
  console.log(`[microservice] listening on http://${config.host}:${port}`);
});
