import { getCaller } from "../_shared/auth.ts";
import { dbError, HttpError, json, must, readBody, serve } from "../_shared/http.ts";
import { equippedOf, type Slot, SLOTS } from "../_shared/rewards.ts";
import { admin } from "../_shared/supabase.ts";

function itemId(body: Record<string, unknown>): string {
  if (typeof body.item_id !== "string" || body.item_id.length === 0) {
    throw new HttpError(400, "invalid_request", "item_id must be a string");
  }
  return body.item_id;
}

serve("POST", async (req) => {
  const caller = await getCaller(req);
  const body = await readBody(req);

  if (body.action === "buy") {
    const { data, error } = await admin.rpc("buy_item", { p_user: caller.id, p_item: itemId(body) });
    if (error?.code === "TQ402") throw new HttpError(409, "insufficient_coins", error.message);
    if (error) throw dbError(error);
    return json({ ok: true, coins: data });
  }

  if (body.action === "equip") {
    const slot = body.slot as Slot;
    if (!SLOTS.includes(slot)) throw new HttpError(400, "invalid_request", `slot must be one of ${SLOTS.join(", ")}`);
    let id: string | null = null;
    if (body.item_id !== null && body.item_id !== undefined) {
      id = itemId(body);
      const item = must(await admin.from("cosmetic_items").select("slot").eq("id", id).maybeSingle());
      if (!item) throw new HttpError(404, "not_found", "Item not found");
      if (item.slot !== slot) throw new HttpError(400, "invalid_request", `This item goes in the ${item.slot} slot`);
      const owned = must(
        await admin.from("user_cosmetics").select("item_id").eq("user_id", caller.id).eq("item_id", id).maybeSingle(),
      );
      if (!owned) throw new HttpError(409, "conflict", "You don't own this item");
    }
    const row = must(
      await admin.from("profiles").update({ [`equipped_${slot}`]: id }).eq("id", caller.id)
        .select("equipped_frame,equipped_banner,equipped_badge,equipped_title").single(),
    );
    return json({ ok: true, equipped: equippedOf(row) });
  }

  throw new HttpError(400, "invalid_request", "action must be buy or equip");
});
