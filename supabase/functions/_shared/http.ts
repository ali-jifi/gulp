import { corsHeaders } from "./cors.ts";

export class HttpError extends Error {
  constructor(
    public status: number,
    public code: string,
    message: string,
    public details?: Record<string, unknown>,
  ) {
    super(message);
  }
}

export function json(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { ...corsHeaders, "Content-Type": "application/json" },
  });
}

function errorResponse(e: HttpError): Response {
  return json({ error: { code: e.code, message: e.message, ...(e.details ? { details: e.details } : {}) } }, e.status);
}

export function serve(method: "GET" | "POST", handler: (req: Request) => Promise<Response>): void {
  Deno.serve(async (req) => {
    if (req.method === "OPTIONS") return new Response("ok", { headers: corsHeaders });
    if (req.method !== method) return errorResponse(new HttpError(405, "method_not_allowed", `Use ${method}`));
    try {
      return await handler(req);
    } catch (e) {
      if (e instanceof HttpError) return errorResponse(e);
      console.error(e);
      return errorResponse(new HttpError(500, "internal", "Unexpected server error"));
    }
  });
}

// Maps Postgres/PostgREST errors (including the TQxxx codes raised by our SQL functions).
export function dbError(error: { code?: string; message: string }): HttpError {
  switch (error.code) {
    case "TQ400":
      return new HttpError(400, "invalid_request", error.message);
    case "TQ404":
      return new HttpError(404, "not_found", error.message);
    case "TQ409":
      return new HttpError(409, "conflict", error.message);
    case "23505":
      return new HttpError(409, "conflict", error.message);
    case "23514":
    case "22P02":
      return new HttpError(400, "invalid_request", error.message);
    default:
      console.error(error);
      return new HttpError(500, "internal", "Database error");
  }
}

// Unwraps a supabase-js result, throwing a mapped HttpError on failure.
export function must<T>(result: { data: T; error: { code?: string; message: string } | null }): T {
  if (result.error) throw dbError(result.error);
  return result.data;
}

export async function readBody(req: Request): Promise<Record<string, unknown>> {
  try {
    const body = await req.json();
    if (body && typeof body === "object" && !Array.isArray(body)) return body;
  } catch {
    // fall through
  }
  throw new HttpError(400, "invalid_request", "Body must be a JSON object");
}

const UUID_RE = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export function uuidField(body: Record<string, unknown>, key: string, optional: true): string | undefined;
export function uuidField(body: Record<string, unknown>, key: string, optional?: false): string;
export function uuidField(body: Record<string, unknown>, key: string, optional = false): string | undefined {
  const v = body[key];
  if ((v === undefined || v === null) && optional) return undefined;
  if (typeof v !== "string" || !UUID_RE.test(v)) throw new HttpError(400, "invalid_request", `${key} must be a UUID`);
  return v;
}

export function boolField(body: Record<string, unknown>, key: string, fallback: boolean): boolean {
  const v = body[key];
  if (v === undefined || v === null) return fallback;
  if (typeof v !== "boolean") throw new HttpError(400, "invalid_request", `${key} must be a boolean`);
  return v;
}

export function stringField(body: Record<string, unknown>, key: string, min: number, max: number): string {
  const v = body[key];
  if (typeof v !== "string" || v.trim().length < min || v.trim().length > max) {
    throw new HttpError(400, "invalid_request", `${key} must be a string of ${min}-${max} characters`);
  }
  return v.trim();
}
