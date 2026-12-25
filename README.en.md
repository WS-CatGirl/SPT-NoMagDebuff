# No Magazine Debuff (server-side mod, SPT 5.0.0)

**English** | [简体中文](README.md)

A **server-only** SPT mod that removes magazine penalties on demand, with three usage modes: **load/unload debuff removal**, **negative ergonomics removal** (magazines only, other attachments untouched), and **full removal** (load/unload debuff + negative magazine ergonomics).

> ⚠️ **Purpose: this is a feel/balance mod, not a bug fix.**
> Some high-capacity magazines (drums, quad-stack magazines, …) carry positive load/check time modifiers and negative ergonomics in vanilla as the price for their capacity and handling. This mod *deliberately* zeroes those penalties while **keeping** every negative speed buff, positive ergonomics bonus and every other stat (`MalfunctionChance`, …). The three modes are switch combinations in `config.json`; you do not need to install multiple versions, and this is not a malfunction to troubleshoot.

---

## What it does

On server startup it rewrites fields in the in-memory item template table; only magazines are processed, and only "negative" values are zeroed according to the switches:

| Property | Meaning | Handling |
| --- | --- | --- |
| `LoadUnloadModifier` | load / unload time modifier, positive = slower | when `clearLoadUnloadModifier=true`, values `> 0` become `0` |
| `CheckTimeModifier` | magazine check time modifier, positive = slower | when `clearCheckTimeModifier=true`, values `> 0` become `0` |
| `Ergonomics` (magazines) | magazine ergonomics modifier | when `clearNegativeErgonomics=true`, only magazine values `< 0` become `0` |
| `Ergonomics` (positive) | positive magazine ergonomics bonus (up to `+5`) | ❌ kept |
| **Negative values** (`LoadUnloadModifier` / `CheckTimeModifier`) | speed buffs (e.g. check time `-35`, `-50`) | ❌ kept |
| `MalfunctionChance`, `CheckOverride`, capacity, ammo type, … | all other magazine stats | ❌ untouched |
| Non-magazine items | weapons, muzzles, suppressors, scopes, grips, ammo, … | ❌ never touched |

Detection walks the `TemplateItem.Parent` ancestor chain up to `Magazine` (`5448bc234bdc2d3c308b4569`) or `CylinderMagazine` (`610720f290b75a49ff2e5e25`), so mod-added clones are covered too and names are irrelevant. Therefore **even with `clearNegativeErgonomics` enabled, only magazines are affected**; every non-magazine attachment keeps its negative ergonomics unchanged.

Measured on SPT 5.0.0 data (`items.json`):

- 235 concrete magazines: `Ergonomics < 0` on **182** (lowest `-30`), `== 0` on 10, `> 0` on 43 (highest `+5`)
- 52 magazines carry positive `LoadUnloadModifier` / `CheckTimeModifier`, and all 52 are among those 182 negative-ergonomics magazines
- **836** non-magazine items have negative ergonomics (muzzles, suppressors, scopes, …); **none of them are touched**
- The full removal mode changes **182** magazines (deduplicated; 52 of them also have load/check time zeroed)

Everything happens in server memory; `items.json` is **never written**, and restarting the server fully reverts it.

## Three usage modes (`config.json` switch combinations)

| Mode | `clearLoadUnloadModifier` | `clearCheckTimeModifier` | `clearNegativeErgonomics` |
| --- | --- | --- | --- |
| Load/unload debuff removal (shipped default) | `true` | `true` | `false` |
| Negative ergonomics removal (magazines only) | `false` | `false` | `true` |
| Full removal (load/unload debuff + negative magazine ergonomics) | `true` | `true` | `true` |

- "Full removal" = load/unload and check time debuffs + negative magazine ergonomics. It does **not** include `MalfunctionChance` or other stats.
- You can also combine the three switches freely. After editing `config.json`, **restart the server** and re-login on the client once.
- Example (full removal mode):

  ```json
  {
    "enabled": true,
    "dryRun": false,
    "clearLoadUnloadModifier": true,
    "clearCheckTimeModifier": true,
    "clearNegativeErgonomics": true,
    "writeReport": true,
    "reportFile": "report.json"
  }
  ```

## Server-only, nothing to install on the client

| Evidence | Meaning |
| --- | --- |
| `TargetFramework=net10.0` | SPT server plugin framework (the client is Unity/IL2CPP, not .NET 10) |
| References `SPTarkov.Server.Core` / `SPTarkov.DI` / `SPTarkov.Common` only | all server assemblies |

The server patches the table at `PostLoad`; the client fetches the same data (including `Ergonomics`) via `/client/items` on login. Applies to every player on the server. **The stock SPT client is enough — no client plugin is needed.**

## Installation

1. Drop the build output into:

   ```text
   <SPT root>\SPT_Runtime\user\mods\NoMagDebuff\
   ```

   At minimum: `NoMagDebuff.dll`, `config.json`. `package.json` may be included (human-readable metadata; SPT 5.0.0 does not read it for loading).

2. On a fresh SPT 5.0 install, `SPT_Runtime\user\` may not exist yet: the server creates `user\mods\` on startup, or you can create `SPT_Runtime\user\mods\NoMagDebuff\` manually before dropping the files in.

3. Restart the SPT server — the mod only runs on server startup.

4. Re-login once on the client (template cache rebuild) for the change to take effect.

> Only `NoMagDebuff.dll` is loaded: SPT treats **every** dll in a mod folder as a mod, so never drop dependency dlls in there.

## Usage

### When it applies

- Once at server startup (`OnLoad`, `OnLoadOrder.PostLoad`, i.e. after all mods injected)
- Re-checked during the first 10 update ticks (`IOnUpdate`) in case another mod injects or rewrites templates after `PostLoad`; any newly matching value is zeroed again and logged
- The client must re-login to receive the new templates; restarting the server fully reverts everything

### `config.json`

| Key | Default | Meaning |
| --- | --- | --- |
| `enabled` | `true` | master switch; `false` disables everything (needs a server restart) |
| `dryRun` | `false` | dry run: count only, patch nothing, report written as `dry-report.json` |
| `clearLoadUnloadModifier` | `true` | zero positive `LoadUnloadModifier` (slower load/unload) |
| `clearCheckTimeModifier` | `true` | zero positive `CheckTimeModifier` (slower magazine check) |
| `clearNegativeErgonomics` | `false` | zero negative magazine `Ergonomics` (`< 0` becomes `0`; positive values and non-magazine attachments untouched) |
| `writeReport` | `true` | write `report.json` |
| `reportFile` | `"report.json"` | report file name |

> Keys absent from `config.json` use code defaults.
> If `config.json` is missing, the mod writes a default one (which corresponds to the load/unload debuff removal mode, `clearNegativeErgonomics=false`). To use either of the other two modes, change the switches in the table above.
> When unsure, set `dryRun` to `true` first, check the hit counts in the report, then switch it back to `false`.

### Reading the startup log

Default config (load/unload debuff removal):

```text
[NoMagDebuff] pass 'OnLoad': scanned=5902 magazines=235 patched=52 (load=49 check=46 ergo=0) remainingPositive=(load=0 check=0) remainingNegativeErgo=182 preservedPositiveErgo=43 preservedNegative=(load=66 check=79) dryRun=False
```

Full removal mode:

```text
[NoMagDebuff] pass 'OnLoad': scanned=5902 magazines=235 patched=182 (load=49 check=46 ergo=182) remainingPositive=(load=0 check=0) remainingNegativeErgo=0 preservedPositiveErgo=43 preservedNegative=(load=66 check=79) dryRun=False
```

| Field | Meaning |
| --- | --- |
| `scanned` | concrete item templates scanned (abstract Node templates excluded) |
| `magazines` | concrete magazine templates detected (abstract base nodes excluded) |
| `patched` | templates newly zeroed in this pass (a magazine hitting several fields counts once) |
| `load` | templates zeroed because `LoadUnloadModifier > 0` |
| `check` | templates zeroed because `CheckTimeModifier > 0` |
| `ergo` | magazine templates zeroed because `Ergonomics < 0` (`0` when the switch is off) |
| `remainingPositive` | magazines still carrying a positive load/check modifier after the pass (normally `0 / 0` when the switch is on) |
| `remainingNegativeErgo` | magazines still carrying negative ergonomics after the pass (`0` when `clearNegativeErgonomics` is on) |
| `preservedPositiveErgo` | magazines whose positive ergonomics bonus was kept (43 in vanilla data) |
| `preservedNegative` | magazines whose negative load/check buffs were kept |
| `dryRun` | whether the pass was a dry run |

A single magazine can hit `load`, `check` and `ergo` at once, so their sum may exceed `patched`.

### `report.json`

Written at startup and updated during the first 10 re-check ticks if new changes appear: summary counts plus a `changed` list — template id, internal name, short name and `loadBefore` / `loadAfter` / `checkBefore` / `checkAfter` / `ergoBefore` / `ergoAfter` for every modified magazine.

New/relevant summary fields:

- `changedLoadUnload`, `changedCheckTime`, `changedNegativeErgonomics`
- `remainingPositiveLoadUnload`, `remainingPositiveCheckTime`, `remainingNegativeErgonomics`
- `preservedPositiveErgonomics`, `preservedNegativeLoadUnload`, `preservedNegativeCheckTime`

Check it first when a magazine still feels slow.

## Disable / uninstall

- Temporarily: set `enabled` to `false`, restart the server
- Only load/unload: set `clearLoadUnloadModifier` to `false`
- Only check time: set `clearCheckTimeModifier` to `false`
- Disable magazine negative-ergonomics cleanup: set `clearNegativeErgonomics` to `false`
- Completely: delete `user\mods\NoMagDebuff\`, restart the server (templates revert)

## Build from source (no release binaries)

**This repository publishes no Release binaries and commits no build outputs; versions are marked with Git tags (current source version `0.3.0`; historical tags `v0.2.0`, `v0.1.0`).** Grab the source and build it:

```bash
git clone https://github.com/WS-CatGirl/SPT-NoMagDebuff.git
cd SPT-NoMagDebuff

# looks for SPT_Runtime next to the repo by default; override with -p:SptDir
dotnet build -c Release -p:SptDir="E:\Escape From Takov\SPT_Runtime"
```

Output in `bin\Release\`: `NoMagDebuff.dll` + `config.json` + `package.json` + `README.md` + `README.en.md` + `LICENSE`; drop the folder into `SPT_Runtime\user\mods\NoMagDebuff\`.

Requires the .NET 10 SDK (`TargetFramework=net10.0`).

## How it works

- Entry point: `[Injectable(InjectionType.Singleton, OnLoadOrder.PostLoad)]` + `IOnLoad.OnLoadAsync`
- Template table: injects `TemplateTable`; `Items` is a `Dictionary<MongoId, TemplateItem>`; `/client/items` serializes the live table on every request, so memory edits need no cache rebuild
- Magazine detection: walk the `TemplateItem.Parent` ancestor chain; hitting `Magazine` (`5448bc234bdc2d3c308b4569`) or `CylinderMagazine` (`610720f290b75a49ff2e5e25`) counts, skipping the two abstract base nodes themselves; name-independent
- Zeroing, per switch:
  - `ClearLoadUnloadModifier && LoadUnloadModifier > 0` → set to `0`
  - `ClearCheckTimeModifier && CheckTimeModifier > 0` → set to `0`
  - `ClearNegativeErgonomics && Ergonomics < 0` → set to `0` (magazines only; positive values and `null` stay untouched)
- Re-check: the first 10 `IOnUpdate` ticks rescan the table in case other mods rewrite it later
- Mod metadata: `NoMagDebuffMetadata : IModMetadata` hardcoded in C# (SPT 5.0.0 does not read `package.json` for loading)

## Compatibility

- SPT 5.0.x (built against the 5.0.0 server assemblies, game 1.3.5.1); 4.1.x and earlier are no longer claimed as supported, use the matching historical version (up to `v0.2.0`)
- The 5.0 client is IL2CPP with encrypted metadata; this mod only rewrites server template fields, and the client-side load/check/ergonomics logic could not be statically re-verified and must be confirmed in game (server field names and meanings match 4.1.6)
- If another mod patches magazine load/check/ergonomics logic directly (instead of template fields), this mod does not fight it; only three template fields are handled
- If another mod injects templates after `PostLoad`, the first 10 update ticks re-check and process them
- When another mod edits the same template fields, the last write wins; check each mod's log and `report.json`

## FAQ

**Will magazines that were already faster get slower?** No. Load/check only zeroes positive values, keeping negative (speed buff) values; ergonomics only zeroes negative magazine values, keeping positive bonuses. `preservedNegative` and `preservedPositiveErgo` in the log count them.

**With `clearNegativeErgonomics` on, will my muzzle, suppressor or scope lose their negative ergonomics?** No. The main loop checks the magazine ancestor chain first and skips non-magazine templates. The 836 non-magazine items with negative ergonomics in SPT 5.0.0 are not modified.

**I changed `config.json` and nothing happened.** Restart the server, and re-login on the client so it re-fetches `/client/items`.

**Does it modify my `items.json`?** No. Everything is in server memory; delete the mod and restart to revert.

**Why is a magazine still slower than others after the patch?** It depends on the mode: without `clearNegativeErgonomics`, remaining differences may come from `Ergonomics`; with full removal, they may come from `CheckOverride`, capacity, reload animations and other stats this mod intentionally leaves alone. Check `report.json` for `loadBefore` / `checkBefore` / `ergoBefore`.

**Does it cover Scav weapons and mod-added magazines?** Yes. Detection is ancestor-chain based; any magazine descending from `Magazine` / `CylinderMagazine` is covered, vanilla or not.

## License

MIT, see `LICENSE`.

## Repository info

- No secrets, `.env`, logs or build outputs are committed; `bin/`, `obj/`, `report.json`, `dry-report.json` are ignored by `.gitignore`
- Repository: https://github.com/WS-CatGirl/SPT-NoMagDebuff
- Author: WS-CatGirl (路边一只萝莉控芙芙) <whitesocks_crs@outlook.com>
- Version: `0.3.0`, SPT `~5.0.0` (built for the 5.0.0 server, game 1.3.5.1)
