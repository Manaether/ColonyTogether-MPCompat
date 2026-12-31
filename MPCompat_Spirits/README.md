# [AE-MPCompat] - Spirits

Experimental compatibility add-on for [Spirits](https://steamcommunity.com/sharedfiles/filedetails/?id=3472437470) on RimWorld 1.7 with the recorded RimWorld Multiplayer 0.64 build. Synchronize `mpcompat.spirits` on the host and all clients after Harmony, Multiplayer and Spirits.

## What changes

The host handles new player Spirit deaths. A pawn with an active Ectoplasm gene can lose its corpse before the native component checks it. RimWorld also writes a destroyed pawn as a null reference in the original pending list. The add-on saves new references separately with destroyed-pawn support and puts the original recovered pawn into the Spirits holder. Guests cannot run the return timer. Solo games keep native behavior.

The original global Spirit Moon schedule, darkness test and one-pawn selection remain. Each candidate must have an active colony with a loaded home. The host checks a reachable entry cell on that home before proceeding. A disconnected player can still have an active colony. A retired, pending, unfounded or ambiguous site never qualifies.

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

With `RW_WS` and `RW_GAME` set to the Workshop and game roots, run `dotnet run --project tests/Probe.csproj -c Release`. Set `SPIRIT_SAVE` to an offline copy and `SPIRIT_REQUEST` to its request to check identity and colony records. The save is read only. The test uses installed assemblies, a test-only Unity type forwarder and simulated world state, ownership and resurrection. It checks native storage and scheduling, pending references across save/load and rejection of other colonies.

Live multiplayer verification is pending. On a disposable world, test a corpse and a lost body, two active colonies, a retired faction and guest reconnect. Check the original pawn appears once at the correct home after a night roll. Confirm a blocked home defers the return.
