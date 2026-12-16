# Champions of the Sons

RPG overhaul mod for Sons of the Forest (RedLoader 0.8.6, .NET 6, IL2CPP, HDRP, Unity 2022.2.16f1). A rebuild of the mechanics of Champions of the Forest (The Forest) — new code, same rules. Spec and plan: Obsidian ticket COS-1.

## Layout
- `src/ChampionsOfTheSons.Core` — pure .NET 6 library: rules (`Rules/`), content definitions and loading (`Content/`), save model (`Saving/`), net protocol (`Networking/`), seeded RNG. No Unity, Il2Cpp or game references, ever. Everything game-agnostic goes here.
- `src/ChampionsOfTheSons.Mod` — the RedLoader mod: game bridge (Harmony patches), UI (SUI; the mod screen in `ModScreen/`), gamepad layer (`Gamepad/`), spells and effects. Compiles the Core sources in, so the mod ships as one DLL. Content JSON is embedded.
- `content/` — item, item-stat, player-stat, perk, spell, set, enemy and player buff/debuff (`buffs.json`) definitions plus `text/` tables (JSON, stable string IDs). Level bands and the game-difficulty rule are in code (`Core/Rules/Difficulty.cs`); spell buffs are timed stat sources (`SpellBuffs.cs`). Embedded in the mod, copied next to the tests.
- `tests/ChampionsOfTheSons.Core.Tests` — xUnit tests for the rules core, save model and net protocol only.
- `docs/internals.md` — how the game, IL2CPP interop, Bolt and the mod's co-op work underneath, and how to review co-op by reading. Read it before touching hooks, enemies, networking or the dedicated server; add what you learn.
- `docs/mechanics.md` — the rules and formulas we implement (taken from the original mod's behavior).
- `unity/CotsBundles` — Unity 2022.2.16f1 HDRP project for the mod's asset bundle (`tools/build-bundles.ps1`, docs/asset-bundles.md).
- `docs/release.md` — releases (`just release`: version from conventional commits, tag, GitHub release with the zip; `tools/release.ps1`) and packaging for sotf-mods.com (`tools/package-release.ps1` writes `dist/`).

## Build
- `./build.ps1` builds and tests the core. Needs a .NET 10 SDK (PATH, or the local one at `D:\dev\deps\dotnet`; set `DOTNET_ROOT` to it).
- Build the mod with `-p:DeployToGame=false`. Deploy and test in-game only through `tools/run-selftest.ps1 -Headless -Only <Feature,...>`: it builds this checkout, deploys, loads test save 1999999999 headless, runs those features' `--cots-selftest` steps and prints PASS/FAIL, all under a machine-wide lock, because every worktree shares one game folder. Add in-game checks with `SelfTest.Add(...)`.
- The full in-game suite (all features in one run) is disabled and the runner refuses it without `-Only` (Max, 2026-11-20: it only ever found test-setup problems and cost time and tokens). Run only the features a change touches; don't file QA tickets for full runs.
- Test saves come from the current game release, never Early Access: the test save (slot 1999999999) is a fresh world started and saved on the current Sons of the Forest build. When the game updates, or a test needs something the save lacks, make a new one on the current build instead of reusing an old save. Old mod-save formats still get migrations (Rules), but test fixtures and in-game runs use current saves.
- `dotnet run --project tools/ContentCheck -- content` validates all content JSON with the mod's own loader.
- `dotnet run --project tools/PacingSim -c Release -- content` prints the XP pacing and kill-time tables (COS-60); its game-side assumptions are at the top of `Program.cs`.
- The mod build needs RedLoader 0.8.6 installed in the game folder and the game launched once, so `_RedLoader\Game` holds the interop assemblies. Game folder: `C:\Program Files (x86)\Steam\steamapps\common\Sons Of The Forest` (override with `-p:GameDir=`).
- Fast in-game checks: launch option `--savegame <id>` (RedLoader 0.8.6 has no launch option for a new world; for a new test save start a single-player world and run `cots testsave` in the console); RedLoader log in `_RedLoader\Latest.log`.

## Parallel work conventions
- New features implement `IModFeature` (`src/ChampionsOfTheSons.Mod/Features.cs`) in their own folder; they are discovered automatically. Don't edit `ChampionsOfTheSonsMod.cs` for wiring.
- New English strings go in a fragment `content/text/en.<feature>.json` (keys prefixed `ui.<feature>.`), not in `en.json`; fragments merge into English at load. Don't touch other languages' files.
- Translations: `docs/translations.md` has the workflow (`tools/text_merge_fragments.py`, `text_todo.py`, `text_apply.py`, `check_translations.py`, stale detection). `build.ps1` runs the checker leniently; the branch that adds English text also translates it.
- Self-tests: `SelfTest.Add(delay, name, step)` from `RegisterSelfTests()`, using `TestKit` (spawn, hit, kill, give items, screenshots to `%TEMP%\cots-ui\`).

## Rules
- Core code must not reference Unity or game types; the bridge converts.
- Content IDs are stable strings; never derive IDs from order. Saves stay at version 1 until release (Max, 2026-11-23): no version bumps, no migrations; new fields default when missing. After release: bump the save version and add a migration for any format change.
- Host is authoritative for enemies, drops and the game difficulty it reads. A client computes its own outgoing hits; the host applies defense.
- Content stays fantasy and RPG: nothing political or religious, no real-world people, slogans or brands (names, text, icons).
- Do not copy code or lore/description text from the original Champions of the Forest repo (it has no license). Mechanics and numbers are fine.
- Tests: rules, save migrations and codec round-trips. No tests that restate content values.

## Commits and releases
- Conventional commit subjects: `type(scope): summary (COS-123)`. `feat` = new player-facing behavior, `fix` = bug fix, `perf`; `refactor`, `test`, `docs`, `build`, `chore` release nothing. `!` after the type or a `BREAKING CHANGE:` footer for save or co-op protocol breaks.
- Releases: `just release` on a clean main in the main checkout (`D:\dev\champions-of-the-sons`), `just release-dry` to preview (docs/release.md). It picks the version from those subjects since the last `v*` tag, so the type matters. Don't bump `manifest.json` by hand, and release only when Max asks (it pushes main and publishes). Before releasing, write the player-facing notes in `docs/release-notes/next.md` (docs/release.md).

## Task tracking
Tasks live in the Obsidian vault, project folder `champions-of-the-sons`, prefix `COS` (`C:\Users\max\Documents\Obsidian Vault\champions-of-the-sons`). See `Ticket System.md` in the vault root for everything else. GitHub Issues and TODO files are not used.
