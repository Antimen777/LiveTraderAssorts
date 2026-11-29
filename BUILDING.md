# Building and updating the data

## Structure

```
live_assorts_mod/
  LiveTraderAssorts-1.0.0-SPT-4.1.x.zip   ready-to-install package for the server root
  release/LiveTraderAssorts/              package contents without the user/mods structure
  src/LiveTraderAssorts/
    LiveTraderAssorts.csproj              net10.0, references SPTushonka.* 4.1.2 packages (see below)
    LiveTraderAssorts.cs                  mod metadata + price application logic
    overrides.json                        data: 2,421 prices, 8 removals, 7 additions (also embedded in the DLL)
    config.example.json                   example config
  tools/generate_overrides.py             regenerates overrides.json from the finished assorts
```

## Building the DLL

Requires the .NET SDK 10:

```bash
cd src/LiveTraderAssorts
dotnet build -c Release
# output: bin/Release/net10.0/LiveTraderAssorts.dll
```

On `\PrivateAssets\` and package versions: for the 4.1 branch, the SPTushonka.* packages are
published on nuget.org only up to 4.1.2, while the 4.1.6 server binds the mod to its own,
newer assemblies when loading it.
All APIs used here (`TradersTable`, `TraderAssort`, `MongoId`, `IOnLoad`, `ModHelper`) are
unchanged in 4.1.6; the built mod was additionally verified by running it against a real
server built from the 4.1.6 tag.

If you build SPT from source, you can reference the DLLs from your server installation
directly instead of the packages (`SPTushonka.Server.Core.dll`, `SPTushonka.Common.dll`,
`SPTushonka.DI.dll`, SemanticVersioning) — the mod's logic does not depend on how the
references are made.

## How the application works

- `LiveTraderAssortsPreload` (`OnLoadOrder.Preload + 1`) — the main pass at the very
  beginning of loading: live prices become the baseline. Systems that snapshot assorts
  later (generating flea market trader offers, etc.) see the final result already including
  all changes from other mods.
- `LiveTraderAssortsPostload` (`OnLoadOrder.PostLoad + 100`) — strict mode only
  (`"enforceExactPrices": true` in config.json, off by default): the same pass repeated,
  prices are set absolutely and override other mods' multipliers.
- Every offer goes through safety checks: the offer exists, it is a single-component cash
  scheme, the currency matches the expected one, and the root item's template matches.
  On a mismatch, the offer is skipped and counted in the log; the server does not crash.
- Removals take the entire offer subtree (root + children) out of `items`, `barter_scheme`,
  and `loyal_level_items`; additions create a subtree from the `overrides.json` data
  (stock/limits are cloned from the original SPT offer at the "wrong" trader).
  Both operations are idempotent — the strict PostLoad pass does not duplicate items
  and does not "resurrect" removed offers.
- An external `overrides.json` next to the DLL takes priority over the resource embedded in
  the DLL.

## Updating the price data

1. Update the dumps in `../../data/` and regenerate the assorts:
   `python3 ../../generate_assorts.py` (new `../../assorts_live/` and an audit will appear).
2. Rebuild the mod's data file: `python3 tools/generate_overrides.py`.
   The script compares the original SPT 4.1.6 assorts with `assorts_live`; differences are
   allowed only in price/loyalty level, in fully removed offers (item subtree + scheme + LL),
   and in fully added offers. Self-check by simulation: applying `overrides.json` to the
   originals must reproduce `assorts_live` exactly in terms of values. Manual decisions for
   offers with no automatic match (9 prices, 8 removals, 7 relocations) are hardcoded at the
   end of `../../generate_assorts.py` (manual decisions section, source data in
   `../../unmatched_offers_analysis.csv`).
3. Rebuild the DLL (or simply replace `overrides.json` next to the DLL — recompilation is
   only needed to update the embedded copy as well).
