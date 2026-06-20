/**
 * In-memory session store. Single-user desktop app — no DB needed (decision §2.2 #4).
 * Each session holds its systemPrompt (role setting) and a lightweight turn log.
 * Optional JSON persistence is a future enhancement (design §4.2).
 */
import { randomUUID } from "node:crypto";

export interface Session {
  sessionId: string;
  systemPrompt?: string;
  permissionMode?: string;
  /** SDK's internal session id, captured after the first turn, used to `resume` multi-turn. */
  sdkSessionId?: string;
  createdAt: number;
  lastActiveAt: number;
  turns: number;
}

export class SessionStore {
  private readonly sessions = new Map<string, Session>();

  create(systemPrompt?: string, permissionMode?: string): Session {
    const now = Date.now();
    const session: Session = {
      sessionId: randomUUID(),
      systemPrompt,
      permissionMode,
      createdAt: now,
      lastActiveAt: now,
      turns: 0,
    };
    this.sessions.set(session.sessionId, session);
    return session;
  }

  get(sessionId: string): Session | undefined {
    return this.sessions.get(sessionId);
  }

  /** Get an existing session or create one (for chat requests with a stale/absent id). */
  getOrCreate(sessionId: string | undefined, systemPrompt?: string, permissionMode?: string): Session {
    if (sessionId) {
      const existing = this.sessions.get(sessionId);
      if (existing) {
        existing.lastActiveAt = Date.now();
        return existing;
      }
    }
    return this.create(systemPrompt, permissionMode);
  }

  recordTurn(sessionId: string): void {
    const s = this.sessions.get(sessionId);
    if (s) {
      s.turns += 1;
      s.lastActiveAt = Date.now();
    }
  }

  setSystemPrompt(sessionId: string, systemPrompt: string): void {
    const s = this.sessions.get(sessionId);
    if (s) s.systemPrompt = systemPrompt;
  }

  setPermissionMode(sessionId: string, mode: string): void {
    const s = this.sessions.get(sessionId);
    if (s) s.permissionMode = mode;
  }

  setSdkSessionId(sessionId: string, sdkSessionId: string): void {
    const s = this.sessions.get(sessionId);
    if (s) s.sdkSessionId = sdkSessionId;
  }

  getSdkSessionId(sessionId: string): string | undefined {
    return this.sessions.get(sessionId)?.sdkSessionId;
  }

  clear(sessionId: string): boolean {
    return this.sessions.delete(sessionId);
  }

  size(): number {
    return this.sessions.size;
  }
}

export const sessionStore = new SessionStore();
