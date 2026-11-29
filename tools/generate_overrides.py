#!/usr/bin/env python3
"""Build overrides.json for the LiveTraderAssorts mod by diffing pristine
SPT 4.1.6 assorts against the generated live assorts in ../../assorts_live.

Differences may be:
- price / loyalty-level changes on existing offers (barter_scheme +
  loyal_level_items only),
- whole offers removed (their item subtree, scheme and loyalty entry),
- whole offers added (a cloned item subtree plus scheme and loyalty entry),
  used for the reviewed offers that live sells at a trader who has no such
  offer in SPT 4.1.6.

Anything else aborts the build. The result is self-checked by simulating
the mod's operations on the pristine assorts and comparing with
../../assorts_live exactly.
"""
import json, os, sys, copy

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))  # svm_eft13/
ORIG_DIR = os.path.join(ROOT, "data", "spt416_traders")
LIVE_DIR = os.path.join(ROOT, "assorts_live")
OUT = os.path.join(ROOT, "live_assorts_mod", "src", "LiveTraderAssorts", "overrides.json")

TRADERS = {
    "54cb50c76803fa8b248b4571": "Prapor",
    "54cb57776803fa99248b456e": "Therapist",
    "58330581ace78e27b8b10cee": "Skier",
    "5935c25fb3acc3127c3d8cd9": "Peacekeeper",
    "5a7c2eca46aef81a7ca2145d": "Mechanic",
    "5ac3b934156ae10c4430e83c": "Ragman",
    "5c0647fdd443bc2504c2d371": "Jaeger",
    "6617beeaa9cfa777ca915b7c": "Ref",
}
REF = "6617beeaa9cfa777ca915b7c"

def load_orig(tid):
    if tid == REF:
        return json.load(open(os.path.join(ORIG_DIR, f"{REF}_assort.json")))
    return json.load(open(os.path.join(ORIG_DIR, f"{tid}.json")))

def roots_of(assort):
    return {i["_id"] for i in assort["items"] if i.get("parentId") == "hideout"}

def subtree_ids(assort, root_id):
    items = {i["_id"]: i for i in assort["items"]}
    children = {}
    for i in assort["items"]:
        if i.get("parentId") in items:
            children.setdefault(i["parentId"], []).append(i["_id"])
    out, stack = [], [root_id]
    while stack:
        cur = stack.pop()
        out.append(cur)
        stack.extend(children.get(cur, []))
    return out

def encode_item(item):
    extra = set(item) - {"_id", "_tpl", "parentId", "slotId", "upd"}
    if extra:
        sys.exit(f"ABORT: added item {item['_id']} has unsupported fields {sorted(extra)}")
    upd = item.get("upd")
    encoded_upd = None
    if upd is not None:
        key_map = {
            "UnlimitedCount": "unlimitedCount",
            "StackObjectsCount": "stackObjectsCount",
            "BuyRestrictionMax": "buyRestrictionMax",
            "BuyRestrictionCurrent": "buyRestrictionCurrent",
        }
        extra_upd = set(upd) - set(key_map)
        if extra_upd:
            sys.exit(f"ABORT: added item {item['_id']} has unsupported upd fields {sorted(extra_upd)}")
        encoded_upd = {key_map[k]: v for k, v in upd.items()}
    return {
        "id": item["_id"],
        "tpl": item["_tpl"],
        "parentId": item.get("parentId"),
        "slotId": item.get("slotId"),
        "upd": encoded_upd,
    }

def decode_item(item):
    decoded = {"_id": item["id"], "_tpl": item["tpl"]}
    if item.get("parentId") is not None:
        decoded["parentId"] = item["parentId"]
    if item.get("slotId") is not None:
        decoded["slotId"] = item["slotId"]
    if item.get("upd") is not None:
        key_map = {
            "unlimitedCount": "UnlimitedCount",
            "stackObjectsCount": "StackObjectsCount",
            "buyRestrictionMax": "BuyRestrictionMax",
            "buyRestrictionCurrent": "BuyRestrictionCurrent",
        }
        decoded["upd"] = {key_map[k]: v for k, v in item["upd"].items()}
    return decoded

result = {"dataVersion": "EFT 1.3 / tarkov.dev regular dump", "sptVersion": "4.1.6", "traders": {}}
total_offers = 0
total_removals = 0
total_additions = 0
for tid, name in TRADERS.items():
    orig = load_orig(tid)
    live = json.load(open(os.path.join(LIVE_DIR, tid, "assort.json")))

    # Nothing outside items / prices / loyalty may differ (resupply timer,
    # trader metadata embedded in the assort, ... stay vanilla).
    o, l = copy.deepcopy(orig), copy.deepcopy(live)
    for d in (o, l):
        d["items"] = []
        d["barter_scheme"] = {}
        d["loyal_level_items"] = {}
    if o != l:
        sys.exit(f"ABORT: {name} differs outside items/price/loyalty fields")

    orig_items = {i["_id"]: i for i in orig["items"]}
    live_items = {i["_id"]: i for i in live["items"]}
    for item_id in set(orig_items) & set(live_items):
        if orig_items[item_id] != live_items[item_id]:
            sys.exit(f"ABORT: {name} item {item_id} changed in place")

    orig_roots, live_roots = roots_of(orig), roots_of(live)
    removed_roots = sorted(orig_roots - live_roots)
    added_roots = sorted(live_roots - orig_roots, key=lambda r: [i["_id"] for i in live["items"]].index(r))

    removed_item_ids = set(orig_items) - set(live_items)
    for root_id in removed_roots:
        if set(subtree_ids(orig, root_id)) - removed_item_ids:
            sys.exit(f"ABORT: {name} removed offer {root_id} left subtree items behind")
    if removed_item_ids != set().union(*(set(subtree_ids(orig, r)) for r in removed_roots)) if removed_roots else removed_item_ids:
        sys.exit(f"ABORT: {name} removed items do not match removed offer subtrees")

    added_item_ids = set(live_items) - set(orig_items)
    for root_id in added_roots:
        if set(subtree_ids(live, root_id)) - added_item_ids:
            sys.exit(f"ABORT: {name} added offer {root_id} reuses existing item ids")
    if added_item_ids != set().union(*(set(subtree_ids(live, r)) for r in added_roots)) if added_roots else added_item_ids:
        sys.exit(f"ABORT: {name} added items do not match added offer subtrees")

    offers = {}
    for oid in sorted(set(orig["barter_scheme"]) & set(live["barter_scheme"])):
        scheme = live["barter_scheme"][oid]
        oscheme = orig["barter_scheme"][oid]
        if scheme == oscheme and live["loyal_level_items"].get(oid) == orig["loyal_level_items"].get(oid):
            continue
        if oid not in orig_roots:
            sys.exit(f"ABORT: {name} {oid} changed offer is not an assort root")
        if len(scheme) != 1:
            sys.exit(f"ABORT: {name} {oid} changed offer is not single-group")
        offers[oid] = {
            "tpl": orig_items[oid]["_tpl"],
            "scheme": [{"tpl": c["_tpl"], "count": c["count"]} for c in scheme[0]],
            "loyalLevel": live["loyal_level_items"].get(oid, 1),
        }

    removals = [{"id": oid, "tpl": orig_items[oid]["_tpl"]} for oid in removed_roots]
    additions = []
    for oid in added_roots:
        scheme = live["barter_scheme"].get(oid)
        if not scheme or len(scheme) != 1:
            sys.exit(f"ABORT: {name} added offer {oid} has no single-group scheme")
        additions.append({
            "id": oid,
            "tpl": live_items[oid]["_tpl"],
            "scheme": [{"tpl": c["_tpl"], "count": c["count"]} for c in scheme[0]],
            "loyalLevel": live["loyal_level_items"].get(oid, 1),
            "items": [encode_item(live_items[i]) for i in subtree_ids(live, oid)],
        })

    result["traders"][tid] = {"name": name, "offers": offers, "removals": removals, "additions": additions}
    total_offers += len(offers)
    total_removals += len(removals)
    total_additions += len(additions)
    print(f"{name}: {len(offers)} price overrides, {len(removals)} removals, {len(additions)} additions")

result["totalOverrides"] = total_offers
result["totalRemovals"] = total_removals
result["totalAdditions"] = total_additions
with open(OUT, "w", encoding="utf-8") as f:
    json.dump(result, f, ensure_ascii=False, indent=1, sort_keys=True)
print(f"total {total_offers} prices / {total_removals} removals / {total_additions} additions "
      f"-> {OUT} ({os.path.getsize(OUT)/1024:.0f} KiB)")

# simulate application onto pristine assorts and compare with assorts_live
for tid in TRADERS:
    orig = load_orig(tid)
    live = json.load(open(os.path.join(LIVE_DIR, tid, "assort.json")))
    sim = copy.deepcopy(orig)
    entry = result["traders"][tid]
    for removal in entry["removals"]:
        doomed = set(subtree_ids(sim, removal["id"]))
        sim["items"] = [i for i in sim["items"] if i["_id"] not in doomed]
        sim["barter_scheme"].pop(removal["id"], None)
        sim["loyal_level_items"].pop(removal["id"], None)
    for addition in entry["additions"]:
        sim["items"].extend(decode_item(i) for i in addition["items"])
        sim["barter_scheme"][addition["id"]] = [[{"count": c["count"], "_tpl": c["tpl"]} for c in addition["scheme"]]]
        sim["loyal_level_items"][addition["id"]] = addition["loyalLevel"]
    for oid, ov in entry["offers"].items():
        sim["barter_scheme"][oid] = [[{"count": c["count"], "_tpl": c["tpl"]} for c in ov["scheme"]]]
        sim["loyal_level_items"][oid] = ov["loyalLevel"]
    assert sim == live, f"simulation mismatch for {tid}"
print("simulation reproduces assorts_live exactly for all traders")
