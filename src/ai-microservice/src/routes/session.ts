/**
 * Session management routes matching contract §5.2.
 */
import { Router } from "express";
import { sessionStore } from "../sessions/SessionStore.js";

export const sessionRouter = Router();

// POST /api/session — create a new session
sessionRouter.post("/session", (req, res) => {
  const body = req.body as { systemPrompt?: string; permissionMode?: string } | undefined;
  const session = sessionStore.create(body?.systemPrompt, body?.permissionMode);
  res.json({ sessionId: session.sessionId });
});

// GET /api/session/:sessionId/history — lightweight session info
sessionRouter.get("/session/:sessionId/history", (req, res) => {
  const session = sessionStore.get(req.params.sessionId);
  if (!session) return res.status(404).json({ error: "session not found" });
  res.json({
    sessionId: session.sessionId,
    systemPrompt: session.systemPrompt,
    permissionMode: session.permissionMode,
    turns: session.turns,
    createdAt: session.createdAt,
    lastActiveAt: session.lastActiveAt,
  });
});

// DELETE /api/session/:sessionId — clear a session
sessionRouter.delete("/session/:sessionId", (req, res) => {
  const deleted = sessionStore.clear(req.params.sessionId);
  res.json({ success: deleted });
});
