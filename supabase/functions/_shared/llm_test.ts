import { assert, assertEquals, assertRejects } from "jsr:@std/assert@1";
import { CEREBRAS_URL, createCerebrasChat, LlmError } from "./llm.ts";

const format = { name: "t", schema: { type: "object", properties: {}, additionalProperties: false } };
const ok = (content: string, model = "m-served") =>
  new Response(
    JSON.stringify({ model, choices: [{ message: { role: "assistant", content }, finish_reason: "stop" }] }),
    {
      status: 200,
    },
  );

function mockFetch(responses: (() => Response | Promise<Response>)[]) {
  const calls: { url: string; init: RequestInit }[] = [];
  const fetchFn = ((url: string, init: RequestInit) => {
    calls.push({ url, init });
    return Promise.resolve(responses[calls.length - 1]());
  }) as unknown as typeof fetch;
  return { fetchFn, calls };
}

const opts = { apiKey: "k", model: "m", reasoningEffort: "medium", retryDelayMs: 0 };

Deno.test("sends an OpenAI-compatible strict json_schema request", async () => {
  const m = mockFetch([() => ok('{"a":1}')]);
  const r = await createCerebrasChat({ ...opts, fetchFn: m.fetchFn })([{ role: "user", content: "hi" }], format);
  assertEquals(r, { content: '{"a":1}', model: "m-served" });
  assertEquals(m.calls[0].url, CEREBRAS_URL);
  assertEquals((m.calls[0].init.headers as Record<string, string>)["Authorization"], "Bearer k");
  const body = JSON.parse(m.calls[0].init.body as string);
  assertEquals(body.model, "m");
  assertEquals(body.reasoning_effort, "medium");
  assertEquals(body.response_format, {
    type: "json_schema",
    json_schema: { name: "t", strict: true, schema: format.schema },
  });
  assertEquals(body.messages, [{ role: "user", content: "hi" }]);
});

Deno.test("retries once on 429 and 5xx", async () => {
  const m = mockFetch([() => new Response("busy", { status: 429 }), () => ok("{}")]);
  assertEquals((await createCerebrasChat({ ...opts, fetchFn: m.fetchFn })([], format)).content, "{}");
  assertEquals(m.calls.length, 2);

  const m2 = mockFetch([() => new Response("x", { status: 503 }), () => new Response("x", { status: 500 })]);
  const e = await assertRejects(() => createCerebrasChat({ ...opts, fetchFn: m2.fetchFn })([], format), LlmError);
  assertEquals(e.code, "llm_unavailable");
  assertEquals(m2.calls.length, 2);
});

Deno.test("does not retry other client errors", async () => {
  const m = mockFetch([() => new Response("bad", { status: 400 })]);
  const e = await assertRejects(() => createCerebrasChat({ ...opts, fetchFn: m.fetchFn })([], format), LlmError);
  assertEquals([e.code, e.details?.status, m.calls.length], ["llm_unavailable", 400, 1]);
});

Deno.test("missing API key is llm_unavailable without a request", async () => {
  const m = mockFetch([]);
  const e = await assertRejects(
    () => createCerebrasChat({ ...opts, apiKey: "", fetchFn: m.fetchFn })([], format),
    LlmError,
  );
  assertEquals(e.code, "llm_unavailable");
  assertEquals(m.calls.length, 0);
});

Deno.test("times out as llm_unavailable", async () => {
  const fetchFn =
    ((_url: string, init: RequestInit) =>
      new Promise((_, reject) =>
        init.signal!.addEventListener("abort", () => reject(init.signal!.reason))
      )) as typeof fetch;
  const e = await assertRejects(() => createCerebrasChat({ ...opts, fetchFn, timeoutMs: 20 })([], format), LlmError);
  assertEquals(e.code, "llm_unavailable");
  assert(e.message.includes("timed out"));
});

Deno.test("missing content becomes an empty string for the parser to reject", async () => {
  const m = mockFetch([() => new Response(JSON.stringify({ choices: [] }), { status: 200 })]);
  assertEquals((await createCerebrasChat({ ...opts, fetchFn: m.fetchFn })([], format)).content, "");
});
