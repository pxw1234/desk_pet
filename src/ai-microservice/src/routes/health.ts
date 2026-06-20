/**
 * GET /api/health — ProcessManager heartbeat target.
 */
import { Router } from "express";

const startedAt = Date.now();

export const healthRouter = Router();

healthRouter.get("/health", (_req, res) => {
  res.json({
    status: "ok",
    uptime: Date.now() - startedAt,
    pid: process.pid,
  });
});
