# No Magazine Debuff (server-side mod, SPT 4.1.6)

**English** | [简体中文](README.md)

A **server-only** SPT mod that removes the **load/unload and check speed penalties** from every magazine, so drums and other high-capacity magazines no longer slow you down.

> ⚠️ **Purpose: this is a feel/balance mod, not a bug fix.**
> Some high-capacity magazines (drums, quad-stack magazines, …) carry positive load/check time modifiers in vanilla as the price for their capacity and ergonomics. This mod *deliberately* zeroes those penalties while **keeping** every negative value (speed buffs) and every other stat (ergonomics, malfunction chance, …). Turn the relevant switch off in `config.json` if you only want one of them changed, instead of treating it as a malfunction.

---

## What it does

On server startup it rewrites `LoadUnloadModifier` and `CheckTimeModifier` in the in-memory item template table, zeroing **positive** values only:

| Property | Meaning | Handling |
| --- | --- | --- |
| `LoadUnloadModifier` | load / unload time modifier, positive = slower | ✅ values `> 0` become `0` |
| `CheckTimeModifier` | magazine check time modifier, positive = slower | ✅ values `> 0` become `0` |
| **Negative values** | speed buffs (e.g. check time `-35`, `-50`) | ❌ kept |
| `Ergonomics` | ergonomics modifier (`-30` … `+7`) | ❌ untouched |
| `MalfunctionChance` | malfunction chance modifier | ❌ untouched |
| `CheckOverride`, capacity, ammo type, … | all other magazine stats | ❌ untouched |
| Non-magazine items | weapons, attachments, ammo, … | ❌ untouched |

Detection walks the `TemplateItem.Parent` ancestor chain up to `Magazine` (`5448bc234bdc2d3c308b4569`) or `CylinderMagazine` (`610720f290b75a49ff2e5e25`), so mod-added clones are covered too and names are irrelevant.

Only those two fields are touched; `items.json` is **never written**, no other property is modified, and everything happens in server memory — restart the server and it is back to vanilla.

## Server-only, nothing to install on the client

| Evidence | Meaning |
| --- | --- |
| `TargetFramework=net10.0` | SPT server plugin framework (the client is Unity/IL2CPP, not .NET 10) |
| References `SPTarkov.Server.Core` / `SPTarkov.DI` / `SPTarkov.Common` only | all server assemblies |

The server patches the table at `PostLoad`; the client fetches the same data via `/client/items` on login. Applies to every player on the server. **The stock SPT client is enough — no client plugin is needed.**

## Installation

1. Drop the build output into:

   ```text
   <SPT root>\SPT_Runtime\user\mods\NoMagDebuff\
   ```

   At minimum: `NoMagDebuff.dll`, `config.json`. `package.json` may be included (human-readable metadata; SPT 4.1.6 does not read it for loading).

2. Restart the SPT server — the mod only runs on server startup.

3. Re-login once on the client (template cache rebuild) for the change to take effect.

> Only `NoMagDebuff.dll` is loaded: SPT treats **every** dll in a mod folder as a mod, so never drop dependency dlls in there.

## Usage

### When it applies

- Once at server startup (`OnLoad`, `OnLoadOrder.PostLoad`, i.e. after all mods injected)
- Re-checked during the first 10 update ticks (`IOnUpdate`) in case another mod injects or rewrites templates after `PostLoad`; any new positive modifier is zeroed again and logged
- The client must re-login to receive the new templates; restarting the server fully reverts everything

### `config.json`

| Key | Default | Meaning |
| --- | --- | --- |
| `enabled` | `true` | master switch; `false` disables everything (needs a server restart) |
| `dryRun` | `false` | dry run: count only, patch nothing, report written as `dry-report.json` |
| `clearLoadUnloadModifier` | `true` | zero positive `LoadUnloadModifier` (slower load/unload) |
| `clearCheckTimeModifier` | `true` | zero positive `CheckTimeModifier` (slower magazine check) |
| `writeReport` | `true` | write `report.json` |
| `reportFile` | `"report.json"` | report file name |

> Keys absent from `config.json` use code defaults.
> If `config.json` is missing, the mod writes a default one.

When unsure, set `dryRun` to `true` first, check the hit counts in `report.json`, then switch it back to `false`.

### Reading the startup log

```text
[NoMagDebuff] pass 'OnLoad': scanned=5655 magazines=224 patched=39 (load=31 check=34) remainingPositive=(load=0 check=0) preservedNegative=(load=64 check=46) dryRun=False
```

| Field | Meaning |
| --- | --- |
| `scanned` | item templates scanned |
| `magazines` | concrete magazine templates detected (abstract base nodes excluded) |
| `patched` | templates newly zeroed in this pass |
| `load` | templates zeroed because `LoadUnloadModifier > 0` |
| `check` | templates zeroed because `CheckTimeModifier > 0` |
| `remainingPositive` | magazines still carrying a positive modifier after the pass (normally `0 / 0`) |
| `preservedNegative` | magazines whose negative (speed buff) values were kept |
| `dryRun` | whether the pass was a dry run |

A single magazine can hit both `load` and `check`, so `load + check` may exceed `patched`.

### `report.json`

Overwritten at each startup: summary counts plus a `changed` list — template id, internal name, short name and `loadBefore` / `loadAfter` / `checkBefore` / `checkAfter` for every modified magazine. Check it first when a magazine still feels slow.

## Disable / uninstall

- Temporarily: set `enabled` to `false`, restart the server
- Only load/unload: set `clearLoadUnloadModifier` to `false`
- Only check time: set `clearCheckTimeModifier` to `false`
- Completely: delete `user\mods\NoMagDebuff\`, restart the server (templates revert)

## Build from source (no tags, no releases)

**This repository publishes no Git tags and no release binaries.** Grab the source and build it:

```bash
git clone https://github.com/WS-CatGirl/SPT-NoMagDebuff.git
cd SPT-NoMagDebuff

# looks for SPT_Runtime next to the repo by default; override with -p:SptDir
dotnet build -c Release -p:SptDir="D:\SPT\SPT_Runtime"
```

Output in `bin\Release\`: `NoMagDebuff.dll` + `config.json` + `package.json` + `README.md`; drop the folder into `SPT_Runtime\user\mods\`.

Requires the .NET 10 SDK (`TargetFramework=net10.0`).

## How it works

- Entry point: `[Injectable(InjectionType.Singleton, OnLoadOrder.PostLoad)]` + `IOnLoad.OnLoadAsync`
- Template table: injects `TemplateTable`; `Items` is a `Dictionary<MongoId, TemplateItem>`; `/client/items` serializes the live table on every request, so memory edits need no cache rebuild
- Magazine detection: walk the `TemplateItem.Parent` ancestor chain; hitting `Magazine` (`5448bc234bdc2d3c308b4569`) or `CylinderMagazine` (`610720f290b75a49ff2e5e25`) counts, skipping the two abstract base nodes themselves; name-independent
- Zeroing: only when `Properties.LoadUnloadModifier > 0` or `Properties.CheckTimeModifier > 0` is the value set to `0`; negative values and `null` stay untouched
- Re-check: the first 10 `IOnUpdate` ticks rescan the table in case other mods rewrite it later
- Mod metadata: `NoMagDebuffMetadata : IModMetadata` hardcoded in C# (SPT 4.1.6 does not read `package.json` for loading)

## Compatibility

- SPT 4.1.x (developed and verified on 4.1.6, game 0.16.9.5)
- If another mod patches magazine load/check logic directly (instead of template fields), this mod does not fight it; only the two template modifiers are handled
- If another mod injects templates after `PostLoad`, the first 10 update ticks re-check and zero them
- When another mod edits the same template fields, the last write wins; check each mod's log and `report.json`

## FAQ

**Will magazines that were already faster get slower?** No. Only positive values are zeroed; negatives (speed buffs) are kept — `preservedNegative` in the log counts them.

**I changed `config.json` and nothing happened.** Restart the server, and re-login on the client so it re-fetches `/client/items`.

**Does it modify my `items.json`?** No. Everything is in server memory; delete the mod and restart to revert.

**Why is a magazine still slower than others after the patch?** Remaining differences come from `Ergonomics`, `CheckOverride`, capacity, reload animations and other stats, which this mod intentionally leaves alone. Check `report.json` for that magazine's `loadBefore` / `checkBefore`.

**Does it cover Scav weapons and mod-added magazines?** Yes. Detection is ancestor-chain based; any magazine descending from `Magazine` / `CylinderMagazine` is covered, vanilla or not.

## License

MIT, see `LICENSE`.

## Repository info

- No secrets, `.env`, logs or build outputs are committed; `bin/`, `obj/`, `report.json`, `dry-report.json` are ignored by `.gitignore`
- Repository: https://github.com/WS-CatGirl/SPT-NoMagDebuff
- Author: 白丝小猫娘 <whitesocks_crs@outlook.com>
- Version: `0.1.0`, SPT `~4.1.0` (developed and verified on 4.1.6, game 0.16.9.5)
