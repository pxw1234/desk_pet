/**
 * Config routes matching contract §5.4. Model and permission-mode changes are
 * scoped to the current service process (non-persistent for now).
 */
import { Router } from "express";
import { config } from "../config.js";
import type { SetModelRequest, SetPermissionRequest } from "../types.js";

export const configRouter = Router();

let currentModel = config.deepseek.model;
let currentPermissionMode = config.defaultPermissionMode;

// POST /api/config/model
configRouter.post("/config/model", (req, res) => {
  const body = req.body as SetModelRequest;
  if (!body?.model) return res.status(400).json({ error: "model is required" });
  const prev = currentModel;
  currentModel = body.model;
  config.deepseek.model = body.model; // in-process update
  res.json({ previous: prev, current: currentModel });
});

// POST /api/config/permission
configRouter.post("/config/permission", (req, res) => {
  const body = req.body as SetPermissionRequest;
  if (!body?.mode) return res.status(400).json({ error: "mode is required" });
  const valid = ["default","acceptEdits","bypassPermissions","plan","dontAsk","auto"];
  if (!valid.includes(body.mode)) return res.status(400).json({ error: `invalid mode; valid: ${valid.join(",")}` });
  const prev = currentPermissionMode;
  currentPermissionMode = body.mode;
  config.defaultPermissionMode = body.mode;
  res.json({ previous: prev, current: currentPermissionMode });
});
