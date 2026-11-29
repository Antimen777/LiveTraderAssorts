# EFT 1.3 Live Trader Assorts — a server mod for SPT 4.1.6

Brings **trader prices and purchase availability** in SPT 4.1.6 in line with the live
state of version 1.3 (data source: tarkov.dev dump, regular/PvP). No `SPT_Data` files are
modified: the mod edits assorts in memory after the database has loaded.

## What changes

- Exact live prices for **2421 offers** from eight traders: Prapor, Therapist, Skier,
  Peacekeeper, Mechanic, Ragman, Jaeger, and Ref. "Assembled" weapons and armor are matched
  against live listings by composition (components and their quantities), so trader
  "default" builds also get their prices, not just individual items.
- Loyalty levels are updated wherever they changed in live.
- **8 cash offers have been removed** — the seven sources of the relocations below and the
  Hexagon "Wafflemaker" suppressor at Mechanic (in live it is sold only by Ref for GP,
  and for cash nowhere).
- **7 offers have been relocated** to the trader who sells the item in live (live price and
  LL; limits and stock come from the original SPT offer): scopes and grips return to
  "their own" traders (HK Slim Line and TangoDown — to Peacekeeper, Hexgrip/GRAL-S/Skeletonized —
  to Skier, Lo-Pro and GL-CORE — to Mechanic).

### About quests

16 cash offers in SPT are unlocks of former **event quests** that no longer exist in the
current live version (Failed Setup, The Punisher - Harvest, Cocktail Tasting, Hint,
Bloodhounds, Fearless Beast, Friend from Norvinsk - Part 5), and SPT keeps them as
permanent content: GP-25/VOG-25/M203/M386 at Mechanic, six top-tier ammo types at
Peacekeeper, Burris/Vortex at Skier, PBP at Skier, 7.62 BP and F-1 at Jaeger, and
the programmer's notebook at Mechanic. These offers are **deliberately left vanilla**: they
are not visible until their quest, they unlock as in stock SPT, and they do not spam the
server log with warnings. Everything else that in live is sold for cash by the "wrong"
trader has been brought in line with live (see the relocations above).

## What does NOT change

- Purchase limits, restock timers, and item-for-item barters — as in SPT 4.1.6
  (including the relocated offers: their limits are taken from the original SPT offers).
- 23 offers are deliberately left vanilla: 16 quest unlocks (see above), 6 that in live
  are sold by the same trader only for barter items (ELCAN SpecterDR, KAC PRS/QDC
  suppressors, KAC QDSS NT4, SilencerCo Saker ASR, Ase Utra SL7i at Peacekeeper, and
  EOTech Vudu 1-6 at Skier), and the PM pistol slide at Prapor (in live it is not sold
  separately).
- Fence is untouched: he has no fixed assortment.
- Handbook prices (and therefore selling to traders, insurance, and repair) are not
  touched by the mod. For a live economy overall, combine it with handbook fixes
  (e.g. SVM Price Changer) and/or a mod that sells to traders at real prices
  (BetterFlea, etc.).

## Installation

1. Drag the SPT_Runtime folder from the archive into your SPT folder.
2. Start the server. A line like the following should appear in the log:
   `[LiveTraderAssorts] preload: applied 2421 live prices, removed 8 offers, added 7 offers …`.
3. Uninstalling the mod: just remove the `user/mods/LiveTraderAssorts` folder and restart
   the server. (The removed offers come back — the mod writes nothing to the database or
   the profile.)

## Load order and co-tuning prices

The mod applies its changes **once, at the very beginning** of loading
(`OnLoadOrder.Preload + 1`) — as a baseline. After that, other mods are free to multiply
and edit prices on top: for example, SVM (its pass is at Preload + 10) will apply its
trader multipliers to the already-live prices.

For those who need guaranteed accuracy in spite of other mods, there is a strict mode:
in `config.json` set `"enforceExactPrices": true` — the mod will then re-apply absolute
prices (and repeat the removals/additions) at the PostLoad stage and override third-party
multipliers. An offer removed by another mod is not "resurrected" by this: the safety
checks on the item template skip missing/foreign offers.

## Compatibility

- **SPT 4.1.x**, tested on **4.1.6** (the mod was validated by running a server built from
  the 4.1.6 sources in both normal and strict modes: 2421 prices, 8 removals, and
  7 additions applied, no errors or warnings).
- **SVM:** compatible. Mind the load order above: SVM's multipliers will stack on top of
  live prices; for an exact live economy, set them to 1.0 or enable `enforceExactPrices`.
  Other SVM settings are unaffected.
- **BetterFlea and selling/flea market mods:** no conflict — the mod only changes purchases
  in trader assortments.
- Mods that add their own traders or new offers are unaffected. If another mod has
  repacked a vanilla trader's offer (different currency/composition), the mod's safety
  checks will skip that offer rather than put a price on "the wrong item".
- Known limitation: mods that change trader prices on a timer at runtime may override this
  mod's prices (in strict mode, only if they change them after PostLoad).

## Settings (optional)

Rename `config.example.json` to `config.json` next to the DLL:

```json
{
  "enabled": true,
  "disabledTraders": [],
  "enforceExactPrices": false,
  "verbosePerTraderLog": true
}
```

- `enabled` — disable the mod entirely without deleting the folder.
- `disabledTraders` — a list of traders to leave alone (no prices, no removals, no
  additions), by ID or name, e.g. `["6617beeaa9cfa777ca915b7c"]` or `["Ref"]`.
- `enforceExactPrices` — strict mode (see above), off by default.
- `verbosePerTraderLog` — per-trade, line-by-line logging.

The `overrides.json` file next to the DLL is the data itself (2,421 prices, 8 removals,
7 additions). It takes priority over the copy embedded in the DLL: the data can be updated
without recompiling. If the file is deleted, the mod falls back to the embedded copy.

## License

MIT (see `LICENSE`). An unofficial fan project; not affiliated with Battlestate Games
or the SPT project. Game item identifiers and prices belong to their respective owners.
