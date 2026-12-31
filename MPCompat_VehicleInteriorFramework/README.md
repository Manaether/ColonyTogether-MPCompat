# [AE-MPCompat] - Vehicle Interior Framework

Experimental 0.1.0 for RimWorld 1.7 and the recorded Multiplayer 0.64, Vehicle Framework and [Vehicle Interior Framework](https://steamcommunity.com/sharedfiles/filedetails/?id=3184281714) builds. Use a disposable copy of the campaign. Live multiplayer testing is pending.

## Install and retrofit

1. Sync the same list on the server and every client. Load this package after the frameworks, Vanilla Vehicles Expanded, Tier 3, Walk the World compatibility and Caravan Planning when present. Keep VIF vehicle settings and size offsets identical. Check the log for `[MPCompat_VehicleInteriorFramework] Host retrofit, ownership, caravan and travel hooks ready.` If any peer reports unavailable protection, stop before loading.
2. Load a backup in multiplayer. At the vehicle's own settlement, park it, cancel caravan formation, undraft and disembark everyone. Ordinary cargo can stay on board.
3. Select the existing Mule and choose **Retrofit interior** or **Aménager l’intérieur**. Check the displayed dimensions and confirm once. Any controller of the owning colony can request this. The host checks membership, control, identity, location, size, movement, seats and existing links again.
4. Verify the door in both directions. Check the cargo, hit points and fuel. Save under a new name, reconnect and check for exactly one cabin. If creation is unconfirmed, check the host log and reload the backup before retrying.

Creation uses VIF's generator on the original vehicle and consumes no materials. The add-on does not rebuild vehicles, resize existing maps or batch-convert a save. Newly spawned vehicles follow VIF's automatic creation rules. The XML definitions also apply outside multiplayer while the package is enabled. Restore a pre-install backup to roll back safely.

## Default usable floor

These are gameplay estimates based on vehicle footprint, cargo capacity, crew and space taken up by equipment. The longer side follows the native RV. VIF adds a border outside this floor. A prior interior definition takes precedence. Manual VIF settings can override the defaults.

| Floor | Vehicle |
| --- | --- |
| 3 × 2 | Prowler, Roadkill, Scytheman |
| 3 × 3 | Bunsen, Highwayman, Mosquito, Toad, Traveller |
| 4 × 3 | Bulldog, Burya, Lightning, Marshal, Udar |
| 5 × 3 | Bang Bus, Wagon, Snatcher, Tango, Badger, Nomad, Springbok |
| 5 × 4 | Paladin, Smuggler |
| 7 × 5 | Mule, Roadrunner |
| 8 × 5 | Hermano |
| 9 × 5 | Wisent, Louie |
| 9 × 7 | Goliath |
| 13 × 7 | Big Rig |
| 17 × 9 | Cherokee |
| 7 × 7 | Trawler, from VIF |
| 11 × 7 | RV, from VIF |

No new interior for Dirtbike, Charley, Dinghy, Frog or Warbird. The patch adds no seats and leaves vehicle movement, cargo limits and flight rules to the original mods. Sizing an aircraft does not give it Walk the World land travel.

## Multiplayer behavior and limitations

- The host creates interiors in the vehicle faction's context and records pocket ownership. When colony clocks are enabled, exterior changes queue a clock and tick-list migration on the host. A detached interior can run on its own clock.
- Guest formation and reform submit a bounded selection including seats and item counts. The host checks current vehicle links, permissions, route and crew and starts VIF's packing job. Only selected interiors and the exterior can supply substitute cargo. Keep crew and interior occupants in one colony. Mixed factions, prisoners, unverified owners, off-surface routes or unsupported cargo may cause a refusal. Caravan Planning continues to use the native dialog rows.
- The optional Walk the World integration checks the same cabin through departure and arrival. World-tile lookups ignore co-located vehicle interiors. Existing land vehicle, crew, terrain and quest restrictions still apply.
- During closure the host tries to move pawns to their colony and loose items to the vehicle's colony. Unresolved destinations can leave a closing map pending. Built fixtures and contents of storage buildings are outside the loose-item recovery path. Unload before scrapping a vehicle.

## Live test checklist

Use a guest, another player in the same colony and a separate colony. Try simultaneous retrofit, a foreign request and an occupied vehicle. Verify one map after reconnect. Pack with a seated driver, a pawn on the interior floor and a partial item stack. Change tabs, cancel and retry, travel normally and reform. Check edge and quest travel separately with different colony speeds. Verify pawn count, needs, cargo, exit links and control after return, save and reconnect. Test a destroyed vehicle only on a disposable copy. Check ordinary caravans and the five excluded models too.

## Offline probes

Set `RW_GAME` to the game directory and `RW_WS` to the RimWorld Workshop content directory. Run in this module with the sibling compatibility packages built. Use the repository build properties for nonstandard game paths. The test project forwards legacy Unity types to the game's stubs only in the probe.

```powershell
dotnet build tests/Probe.csproj -c Release -m:1
dotnet tests/bin/Release/net10.0/Probe.dll
dotnet tests/bin/Release/net10.0/Probe.dll --startup
dotnet tests/bin/Release/net10.0/Probe.dll --startup --standalone
```

These checks use installed assemblies and XML, simulated data and an isolated startup harness. They do not generate a real map or open a network session.
