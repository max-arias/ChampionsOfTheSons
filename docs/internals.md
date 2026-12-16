# How the game and the mod work underneath

What cost time to find out: the game's start order, its enemy objects, IL2CPP interop, Photon Bolt, and how the mod's co-op is built on them. Rules and numbers are in `mechanics.md`, running the co-op test in `coop-testing.md`. Ticket ids point at the evidence.

Facts here come from code, logs or in-game runs. What was only assumed is listed at the end. When you learn something new or find an error, fix it here.

## Looking things up

- Game classes: decompile the interop assemblies in `<game>\_RedLoader\Game` (`Sons.Ai.Vail.dll`, `bolt.dll`, `udpkit.dll`, ...) with `D:\dev\deps\tools\ilspycmd.cmd`: `-l c <dll>` lists classes, `-t <full type name> <dll>` prints one. You get members and signatures only. Method bodies are native, so how the game behaves inside a method cannot be read, only observed.
- SonsSdk and RedLoader are ordinary managed code: the same tool gives real bodies.
- Logs: `_RedLoader\Latest.log` in the game folder. Co-op lines carry `CoopTestJoin.Tag`.

## Start order

| Moment | What is true |
|---|---|
| `OnInitializeMod` | Always runs. Content loads here, because of the dedicated server. |
| `OnSdkInitialized` | Title screen. **Never raised on a dedicated server**, so `EnsureInitialized` also runs from `OnGameStart`. |
| World load | The game creates the world's enemies **before** `OnGameStart` (COS-165, COS-230). Feature `OnGameStart` hooks have not run, and on a dedicated server `Init` has not either. |
| `OnGameStart` | SonsSdk's `LoadedMainScene` event. The player has no body yet. Features run in order of full type name (`...Loot.*` before `...Net.*`). |
| `LocalPlayer.IsInWorld` | Seconds later (6 s in the COS-258 log). |

- `IsInWorld` is false while the player holds the guide book. For "does the player have a body", check `LocalPlayer.Transform != null`.
- A dedicated server never has a local player, so `inWorld` is always false there. Code it must run cannot be gated on `inWorld`.
- A dedicated server loads only the features in `Mod.Net`, `Mod.Loot` and `Mod.Admin`, plus `EnemyAbilityFeature` and `ActiveAbilitiesFeature` (`Features.Discover`). Anything only done in another namespace (`HostRules`, `Visuals`, ...) does not happen there. Calling their static methods is fine (COS-266).
- `ServerConfig.OnDedicatedServer` is cheap and right from process start; `IsDedicatedServer` asks the game.

## Enemies

- One enemy has several `VailActor` objects over its life, and a `WorldSimActor`. The object they share is the `StatsManager`, so `EnemyRegistry` is keyed by its pointer. The actor seen in `SetMaxHealthStat` is often not the live one; `EnemyRegistry.ResolveActors` re-points it.
- The world simulation tracks thousands of enemies; `EnemyRegistry.Live` holds the few dozen active in the scene. Loop over `Live`, never over all tracked enemies or a `FindObjectsOfType` scan (70-90 ms spikes, COS-132, COS-257).
- Current health is 0 when the max is set at world load: that means "not filled yet", not dead (COS-165).
- Writing health to 0 does not kill: call `Actor.OnDeath()` too (`EnemyPatches.DealForced`).
- Never change an actor inside a setup method such as `SetMaxHealthStat`. Scaling it there left its CharacterController at size 0, and enemies ran in place (COS-219). Change it once active. The game resets scale when it activates an actor.
- The player has a target health the game pulls health back to, so a heal must raise both (`PlayerEffects.Heal`, COS-213).

## IL2CPP interop

- Interop may hand out a new managed wrapper for the same native object. Compare and key by `.Pointer` (or `GetInstanceID()` for Unity objects), not by reference: `ConnectionComparer` for connections.
- A pointer can be reused after its object is destroyed, so clear pointer-keyed caches when the object goes or the session ends (COS-256).
- `GetComponentInChildren<T>(true)` throws for some types; `GetComponentsInChildren<T>(true)` works.
- No Unity calls in static initializers: they run during feature discovery and crashed the game.

## Photon Bolt

- `BoltNetwork.isServer` is true for a listen host and a dedicated server. Alone, `isRunning` is false. `EnemyRegistry.IsAuthority` is "alone or server".
- `BoltEntity.source` is the connection an entity is replicated from, null on its owner. `networkId.PackedValue` names the same enemy on every machine (`EnemySyncFeature.NetIdOf`, `ActorOf`, `LiveByNetId`).
- Enemy AI and the world simulation run on the host. On a client the host's death hook (`OnActorDied` work) does not run, and the client's own simulation may remove and re-add an enemy the host still has (COS-258).
- The game resolves an enemy's melee hit on a player on that player's own machine, with vanilla damage, so the client scales it from its mirror.

## The mod's co-op

**Transport.** One SonsSdk NetEvent, `CotsNetEvent`, which sends each packet once as a datagram: it can be lost or reordered. `ReliableLink` adds numbering, acknowledgement and resends for messages where `Delivery.MustArrive` is true (the default): every 0.3 s, 10 tries, then dropped without telling the sender. A receiver waits up to 4 s for a missing earlier message. So an answer can take about 10 s, and "must arrive" still needs a fallback if losing it costs the player something. The plain types are for state that is repeated.

**Handshake.** The client sends `Hello` once in the world; the host checks mod version and protocol (both must match exactly) and answers `WorldSettings` or `HelloReject`. Host side the connection is then in `CoopFeature.Verified`, client side `Accepted` is true. Between joining and that moment, and for a player without the mod, the two differ: check both states in anything new. The host sends mod messages only to verified clients (`CoopSession.SendToPeers`). A broadcast to unverified ones broke the whole handshake once (COS-258).

**Enemies.** The host rolls each profile and announces it (`EnemySync`), then sends `EnemyHealth`, `EnemyState` (shield, revive, rain, damage multiplier) and `EnemyAware` on change, and `EnemyGone` when it leaves the scene. The client builds a mirror `EnemyRuntime` with its own `EnemyCombatState`.
- A message can arrive before the mirror can be made (the profile waits in `Pending`), and a mirror can be made again later. Keep per-enemy state by net id and apply it in `TryApply`, or it is lost.
- The mirror's timers tick on the client, but damage ticks are ignored there. What only the host knows comes through `EnemyCombatState.FollowHost`.

**Hits.** A client runs the full hit pipeline on the mirror for its own procs and numbers, then sends `Hit` or `EnemyEffectNet`; the host applies defense and owns health. The vanilla hit the host sees from a verified player is dropped. Effects from a client have `#<player id>` added to their source (`KillCredit.EffectSource`).

**Kills.** `AfterActorDied` runs on the host only. A player's on-kill effect placed there never reaches clients: use `EnemyRuntime.LastHitBy` and `XpGranted.YourKill` (COS-264).

**Loot.** Only the host makes drops; clients mirror them under the host's ids and ask to pick up. A client's own drops use ids from `GroundLoot.ClientIds`. An item that leaves the bag is kept in `CoopLoot.Unanswered` until the host answers (COS-263).

**Changing a message.** Update the record, `MessageCodec` encode and decode, `ProtocolVersion` with a note, and a round-trip case in `MessageCodecTests`. Old versions are refused, so no compatibility code is needed. Mark the commit as breaking.

## Reviewing co-op without playing

Most bugs of the 2026-12-15 playtest could be found by reading. For each feature, walk through it as: alone, listen host, client, dedicated server, late joiner, and a player who is not verified. Ask:

1. Which hook does the work, and does it run on this machine? Is its feature loaded, and is it gated on `inWorld` or `IsAuthority`?
2. What if the message is lost, arrives first, or arrives twice? Who notices a refusal? A `break` or `return` on the host that tells the client nothing is suspect.
3. Is state marked as sent while nobody is connected, and does a late joiner get it?
4. Does it happen before `OnGameStart`, or between joining and `Accepted`?
5. "The local player" on the host: is it really the player who did it?
6. What does it cost per frame on a client? Use dictionaries by pointer or net id; no scene scans.

Then compare with the playtest log. A line that should be there and is not (`sent Hello`, `got enemy`) says more than an error.

## Assumed, not confirmed in game

- The stimuli of a remote player's hit sits on or under that player's networked body, so the host can find their connection (`CoopHits.ReplacesVanillaHitOf`, COS-265).
- A dedicated server's game mode is readable when the first enemy is rolled (COS-266).
- Enemies created during world load are rolled at party level 1 (COS-268, open).
- Whether a client's explosions and traps damage enemies properly.
- Whether `PlayerTracker.AllPlayerEntities` lists the remote players on a client (`CoopBodies`).
