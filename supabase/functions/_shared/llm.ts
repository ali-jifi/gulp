// Minimal Cerebras Inference client (OpenAI-compatible Chat Completions with strict JSON-schema output).

export const CEREBRAS_URL = "https://api.cerebras.ai/v1/chat/completions";
export const DEFAULT_MODEL = "qwen-3.8-27b";
export const DEFAULT_REASONING_EFFORT = "medium";
export const DEFAULT_TIMEOUT_MS = 45_000;

export class LlmError extends Error {
  constructor(
    public code: "llm_unavailable" | "llm_invalid_output",
    message: string,
    public details?: Record<string, unknown>,
  ) {
    super(message);
  }
}

export interface ChatMessage {
  role: "system" | "user" | "assistant";
  content: string;
}

export interface JsonSchemaFormat {
  name: string;
  schema: Record<string, unknown>;
}

export type ChatFn = (messages: ChatMessage[], format: JsonSchemaFormat) => Promise<{ content: string; model: string }>;

export interface CerebrasOptions {
  apiKey?: string;
  model?: string;
  reasoningEffort?: string;
  fetchFn?: typeof fetch;
  timeoutMs?: number;
  retryDelayMs?: number;
  maxCompletionTokens?: number;
}

const env = (key: string) => Deno.env.get(key) || undefined;

export function createCerebrasChat(opts: CerebrasOptions = {}): ChatFn {
  const apiKey = opts.apiKey ?? env("CEREBRAS_API_KEY");
  const model = opts.model ?? env("CEREBRAS_MODEL") ?? DEFAULT_MODEL;
  const effort = opts.reasoningEffort ?? env("CEREBRAS_REASONING_EFFORT") ?? DEFAULT_REASONING_EFFORT;
  const fetchFn = opts.fetchFn ?? fetch;
  const timeoutMs = opts.timeoutMs ?? DEFAULT_TIMEOUT_MS;
  const retryDelayMs = opts.retryDelayMs ?? 1000;

  return async (messages, format) => {
    if (!apiKey) {
      throw new LlmError("llm_unavailable", "Schedule generation is not configured (CEREBRAS_API_KEY missing)");
    }
    const body = JSON.stringify({
      model,
      messages,
      response_format: { type: "json_schema", json_schema: { name: format.name, strict: true, schema: format.schema } },
      max_completion_tokens: opts.maxCompletionTokens ?? 16_000,
      ...(effort ? { reasoning_effort: effort } : {}),
    });

    for (let attempt = 0;; attempt++) {
      let res: Response;
      try {
        res = await fetchFn(CEREBRAS_URL, {
          method: "POST",
          headers: { "Authorization": `Bearer ${apiKey}`, "Content-Type": "application/json" },
          body,
          signal: AbortSignal.timeout(timeoutMs),
        });
      } catch (e) {
        if (e instanceof DOMException && (e.name === "TimeoutError" || e.name === "AbortError")) {
          throw new LlmError("llm_unavailable", "The schedule assistant timed out");
        }
        if (attempt === 0) {
          await sleep(retryDelayMs);
          continue;
        }
        throw new LlmError("llm_unavailable", "The schedule assistant is unreachable");
      }

      if ((res.status === 429 || res.status >= 500) && attempt === 0) {
        await res.body?.cancel();
        const retryAfter = Number(res.headers.get("retry-after"));
        await sleep(Number.isFinite(retryAfter) && retryAfter > 0 ? Math.min(retryAfter * 1000, 5000) : retryDelayMs);
        continue;
      }
      if (!res.ok) {
        console.error(`Cerebras ${res.status}: ${(await res.text()).slice(0, 500)}`);
        throw new LlmError(
          "llm_unavailable",
          res.status === 429 ? "The schedule assistant is busy, try again later" : "The schedule assistant failed",
          { status: res.status },
        );
      }

      const data = await res.json().catch(() => null);
      const content = data?.choices?.[0]?.message?.content;
      return { content: typeof content === "string" ? content : "", model: data?.model ?? model };
    }
  };
}

function sleep(ms: number) {
  return new Promise((r) => setTimeout(r, ms));
}
