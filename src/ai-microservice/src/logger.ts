/**
 * Structured logging via pino. Writes to stdout (for ProcessManager capture)
 * and to a rolling-ish log file under ./logs/. MVP uses a single file
 * destination with size rotation handled by the OS/log tooling later.
 */
import { createWriteStream } from "node:fs";
import { mkdirSync } from "node:fs";
import { dirname } from "node:path";
import pino from "pino";
import { config } from "./config.js";

mkdirSync(dirname("logs/microservice.log"), { recursive: true });

const fileDestination = createWriteStream("logs/microservice.log", { flags: "a" });

export const logger = pino(
  { level: config.logLevel, name: "ai-microservice" },
  pino.multistream([
    { level: config.logLevel, stream: process.stdout },
    { level: config.logLevel, stream: fileDestination },
  ])
);
