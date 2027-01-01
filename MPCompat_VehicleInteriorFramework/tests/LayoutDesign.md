# Vehicle layout design

Dimensions describe the usable cabin before VIF adds its outer wall. The Goliath uses a freestanding driver seat on RimWorld’s center tile. The 9 × 9 interior puts it at column 5, row 5, with four tiles on every side. The other 31 vehicles use a right-wall mount. Exits are on the left or below. Each plan uses one room or two rectangular compartments joined by a one-tile passage. The compartment sizes below omit the passage. Crew and passenger slots do not require individual furniture. Upgrades change vehicle statistics independently of the floor plan.

These are gameplay estimates. The vehicle definitions identify the type of cabin and the roles it must accommodate. Wheels, tracks, hoods, wings and other external features do not determine the shape of the floor.

## Progression

The median usable floor grows from 24 tiles in Tier 1 to 32 in Tier 2 and 49 in Tier 3. Size each vehicle for its function, then reward the higher tier within its class. Cargo ratings do not set room dimensions. The RV is a separate native vehicle.

| Vehicle | Tier | Interior | Room layout | Design rationale |
| --- | --- | --- | --- | --- |
| `VVE_BangBus` | 1 | 7 × 5 | Open | Open passenger compartment with a side exit and room behind the front seats. |
| `VVE_Bunsen` | 1 | 6 × 4 | Open | One crew compartment between the fuel system and driving controls. |
| `VVE_Highwayman` | 1 | 6 × 4 | Open | A single shared cabin with a side exit and clear access to the driving controls. |
| `VVE_Mule` | 1 | 6 × 4 | 3 × 4 + 2 × 4 | A small load bay and a separate driving cab share a center passage. |
| `VVE_Prowler` | 1 | 4 × 4 | Open | Compact cockpit with a single side exit and a cargo point behind the driver. |
| `VVE_Roadkill` | 1 | 5 × 4 | Open | Short shared fighting compartment. The engine is outside the crew space. |
| `VVE_Scytheman` | 1 | 7 × 4 | 4 × 4 + 2 × 4 | Rear equipment bay and driving cab joined by a clear center aisle. |
| `VVE_Toad` | 1 | 6 × 5 | Open | Shared pod cabin with a central aisle to the hatch. |
| `VVE_Traveller` | 1 | 4 × 4 | Open | Compact passenger cabin with a side door and room for luggage. |
| `VVE_Bulldog` | 2 | 7 × 4 | Open | Compact fighting compartment between the tracks. |
| `VVE_Mosquito` | 2 | 6 × 5 | Open | Small helicopter cabin with side access. The tail and rotor add no floor space. |
| `VVE_Roadrunner` | 2 | 7 × 5 | 4 × 5 + 2 × 5 | Rectangular pickup bed and cab connected by a single passage. |
| `VVE_Smuggler` | 2 | 8 × 4 | Open | Narrow passenger cabin along the center of the fuselage. |
| `VVE_Snatcher` | 2 | 8 × 5 | Open | Open van compartment with space for passengers or equipment. |
| `VVE_Tango` | 2 | 7 × 5 | Open | Shared troop compartment with a straight route from the rear exit to the controls. |
| `VVE_Trawler` | 2 | 7 × 7 | 4 × 7 + 2 × 7 | Working deck and wheelhouse joined by a central opening. |
| `VVE_Wagon` | 2 | 6 × 4 | Open | Single passenger compartment with a rear luggage area. |
| `VVE_Wisent` | 2 | 8 × 6 | 5 × 6 + 2 × 6 | Wide troop bay behind a separate cab. The central passage stays clear for boarding. |
| `VVE_Badger` | 3 | 8 × 6 | Open | Shared infantry compartment with a rear entrance. |
| `VVE_BigRig` | 3 | 12 × 8 | 8 × 8 + 3 × 8 | Long usable load bay separated from the driving cab. |
| `VVE_Burya` | 3 | 9 × 6 | 5 × 6 + 3 × 6 | Separate equipment bay and crew cab. |
| `VVE_Cherokee` | 3 | 14 × 8 | 10 × 8 + 3 × 8 | Wide cargo hold leading to a flight deck. |
| `VVE_Goliath` | 3 | 9 × 9 | Open | The driver sits at the center of the square deck with clear approaches on all four sides. |
| `VVE_Hermano` | 3 | 10 × 7 | 6 × 7 + 3 × 7 | Refrigerated cargo compartment and separate driving cab. |
| `VVE_Lightning` | 3 | 6 × 5 | Open | Tight two-person cockpit with a small luggage point. |
| `VVE_Louie` | 3 | 9 × 6 | Open | Contiguous passenger compartment and cockpit. The tail boom is outside the cabin. |
| `VVE_Marshal` | 3 | 8 × 5 | Open | Shared armored crew room with a rear exit and an open equipment area. |
| `VVE_Nomad` | 3 | 7 × 5 | Open | Open passenger cabin with space behind the seats for gear. |
| `VVE_Paladin` | 3 | 9 × 6 | Open | Armored troop cabin with an unobstructed central floor. |
| `VVE_Springbok` | 3 | 7 × 4 | Open | Short two-row passenger cabin with side access. |
| `VVE_Udar` | 3 | 8 × 5 | Open | Enclosed crew compartment with a central aisle. |
| `RVwithPD` | Native | 11 × 7 | 8 × 7 + 2 × 7 | Continuous living area with a side entrance and a separate forward cab. |

## Upgrade review

The installed Vanilla Vehicles Expanded – Upgrades definitions supply 80 choices on seven vehicles. None specify map dimensions or new interior buildings. Keep the floor fixed through upgrades and refunds so occupants, stored items and buildings can remain in place. The cargo box and packing checks use the current capacity. Passenger and weapon roles stay with Vehicle Framework.

| Vehicle | Options | Default → maximum cargo | Vehicle slot changes |
| --- | --- | --- | --- |
| Bang Bus | 11 | 140 → 280 kg | None |
| Bunsen | 12 | 80 → 100 kg | None |
| Highwayman | 11 | 180 → 200 kg | Larger cabin changes one passenger to two. |
| Mule | 11 | 600 → 820 kg | Expanded cargo space adds two passengers. |
| Prowler | 11 | 220 → 240 kg | None |
| Roadkill | 12 | 60 → 80 kg | Optional dedicated weapon operator. |
| Traveller | 12 | 300 → 400 kg | None |

Each tree offers a 20 kg increase. The Bang Bus and Mule can add another 120 kg and 200 kg respectively. The Traveller rack adds 80 kg. Armor and tracks can increase vehicle mass independently of payload. Engine, fuel, suspension, tire, protection and weapon options require no floor changes. The Prowler tire options and the barrel options on the Bunsen and Roadkill are mutually exclusive within their groups.
