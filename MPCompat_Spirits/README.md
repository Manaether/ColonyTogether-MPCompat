# [AE-MPCompat] - Spirits

Experimental compatibility add-on for [Spirits](https://steamcommunity.com/sharedfiles/filedetails/?id=3472437470) on RimWorld 1.7 with the recorded RimWorld Multiplayer 0.64 build. Synchronize `mpcompat.spirits` on the host and all clients after Harmony, Multiplayer and Spirits.

## What changes

The host handles new player Spirit deaths. A pawn with an active Ectoplasm gene can lose its corpse before the native component checks it. RimWorld also writes a destroyed pawn as a null reference in the original pending list. The add-on saves new references separately with destroyed-pawn support and puts the original recovered pawn into the Spirits holder. Guests cannot run the return timer. Solo games keep native behavior.

## When a Spirit returns in 0.2.0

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

Live multiplayer verification is pending. On a disposable world, test a corpse and a lost body, two active colonies with different clocks, a retired faction and guest reconnect. Let the timer expire in daylight and reload while waiting. Verify that only the owner’s local night allows the pawn to return, that a blocked entrance delays the return and that both players see the same pawn exactly once.
