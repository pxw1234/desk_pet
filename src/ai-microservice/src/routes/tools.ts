/**
 * Tool routes matching contract §5.3. MVP: local tools only (decision b).
 */
import { Router } from "express";
import { listTools, executeTool } from "../tools/ToolGateway.js";
import type { ToolExecuteRequest } from "../types.js";

export const toolsRouter = Router();

// GET /api/tools — list available tools
toolsRouter.get("/tools", (_req, res) => {
  res.json({ tools: listTools() });
});

// POST /api/tool/execute — manually trigger a tool
toolsRouter.post("/tool/execute", async (req, res) => {
  const body = req.body as ToolExecuteRequest;
  if (!body?.tool) return res.status(400).json({ error: "tool is required" });
  const result = await executeTool(body /* approval via safe-list for MVP */);
  res.json(result);
});
