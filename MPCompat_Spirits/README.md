# [AE-MPCompat] - Spirits

Experimental compatibility add-on for [Spirits](https://steamcommunity.com/sharedfiles/filedetails/?id=3472437470) on RimWorld 1.7 with the recorded RimWorld Multiplayer 0.64 build. Synchronize `mpcompat.spirits` on the host and all clients after Harmony, Multiplayer and Spirits.

## What changes

The host handles new player Spirit deaths. A pawn with an active Ectoplasm gene can lose its corpse before the native component checks it. RimWorld also writes a destroyed pawn as a null reference in the original pending list. The add-on saves new references separately with destroyed-pawn support and puts the original recovered pawn into the Spirits holder. Guests cannot run the return timer. Solo games keep native behavior.

## Beyond the Veil in 0.3.0

Open **Quests → Active** in the standard or LFS interface. Each waiting Spirit has a read-only entry in English or French. The host reads the native queue, including pawns already there when a save loads. You do not need to submit a recovery request for a queued pawn. An Elysian Spirit’s story follows the active Elysian gene, including on custom xenotypes.

The bar follows the shared moon cycle. The countdown gives the earliest opportunity for a return. A local message warns you once during the final day of a cycle in the current session. When the moon is due, the entry can show a cooldown, daylight, a missing home map or a blocked entrance. Only one eligible Spirit returns per moon. Everyone else follows the next cycle.

The tracker refreshes about every two seconds with Quests open and every fifteen seconds otherwise. The host checks colony membership for each request. Spectators receive no entries. The display never registers a quest with the storyteller or adds a transferable multiplayer offer. The original return letter is unchanged. History keeps the latest successful return per pawn, up to 12 per colony, from this version onward. A new wait for the same pawn takes precedence.

## When a Spirit returns

The host keeps the original shared Spirit Moon timer. When it expires with a Spirit waiting, the host checks the sky at that Spirit’s home using the colony’s own clock. If it is already dark enough, the Spirit can return immediately. During daylight, the host holds the return and checks again every 250 world ticks (six in-game minutes). An unavailable home, blocked map entrance or active event cooldown also keeps the return pending.

The original darkness threshold is 0.4 sun glow or lower. The host chooses one eligible Spirit at random, uses its own colony for the moon and spawn, then rolls the next shared 30–60 day interval. Another colony still in daylight cannot block a ready Spirit. An empty queue keeps the original cycle. A disconnected player can still have an active colony. A retired, pending, unfounded or ambiguous site never qualifies.

Existing saves keep their queued Spirits and elapsed time. The original counter also records the overdue wait across saves and reloads. An interval already rerolled by an older build continues from its saved value.

## Recovering an earlier death

Keep a backup first. The default installation performs no scan to revive historical losses. For one known missing Spirit, the server administrator can place a private `MPCompat_Spirits/Recovery.xml` file under the host's RimWorld save-data root, alongside the `Saves` directory. Keep it outside the mod, Config sync and source control.

Use a single `SpiritRecovery` element with these seven integer attributes, all taken from the same world and death.

| Attribute | Saved value |
| --- | --- |
| `world` | World info persistentRandomValue |
| `site` | Active ColonyTogether settlement ID |
| `faction` | Player faction load ID |
| `pawn` | Numeric pawn thing ID |
| `despawned` | Pawn despawnedTick at the loss |
| `condition` | REDS_Spirit hediff loadID |
| `gene` | REDS_Ectoplasm_Gene loadID |

On the first active host tick, the add-on checks the dead world pawn, colony and home. Missing sites defer recovery. A mismatch, a discarded pawn, an existing corpse or a duplicate prevents the transfer. Empty reference slots are never assigned an identity. The host uses normal resurrection with spawning disabled, removes the dead-world reference and stores the pawn until a valid return roll. It cannot restore gear already destroyed with the corpse.

Check the server log for `[MPCompat_Spirits] Queued pawn` and make a new save. Remove the private request after verifying the save. Replaying a request cannot duplicate a queued pawn or match a later death with a different despawn tick. Loading a backup from before recovery can apply the request again. To roll back, remove the request and restore the pre-recovery save with the previous mod list.

## Verification

With `RW_WS` and `RW_GAME` set to the Workshop and game roots, run `dotnet run --project tests/Probe.csproj -c Release`. Set `SPIRIT_SAVE` to an offline copy and `SPIRIT_REQUEST` to its request to check identity and colony records. The save is read only. The probe exercises the native Spirits timer, Scribe storage and ColonyTogether map clocks. It simulates ownership, light levels, resurrection, entry and spawn. A test-only Unity type forwarder and graphics stubs keep the checks headless.

To exercise the existing-queue projection, set `SPIRIT_QUEUE_SAVE` to an offline save containing a waiting Elysian and `SPIRIT_QUEUE_ID` to its full human load ID. This uses the saved nickname, identity, gene and counters in an isolated holder. When LFS Quests and its core are installed the probe also checks the actual LFS patches, Active page and dismissal guard.

Live multiplayer verification is pending. Sync the same build to server and clients. Check Active with a previously queued Spirit, a member of its colony, another colony and a spectator. Reconnect and verify that the entry remains unique and that History changes only on a successful return. On a disposable world, test a corpse and a lost body, two active colonies with different clocks, a retired faction and guest reconnect. Let the timer expire in daylight and reload while waiting. Verify that only the owner’s local night allows the pawn to return, that a blocked entrance delays the return and that both players see the same pawn exactly once.
