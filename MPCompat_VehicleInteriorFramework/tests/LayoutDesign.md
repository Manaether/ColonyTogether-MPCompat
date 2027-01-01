# Vehicle layout design

All 32 plans use a single rectangular floor inside the outer wall added by VIF. The exterior exit (D) is on the left or bottom. Vehicle cab access (C) opens the driving cab from the right wall. VIF draws the door on the rim and uses the tile just inside for boarding. Keep this tile clear. The cargo shelf (B) has a free neighbor for transfers. On the Goliath, the cab interaction moves from column 5 to column 9 on row 5. The 9 × 9 floor stays the same size.

These are gameplay estimates. The vehicle definitions identify the type of cabin and the roles it must accommodate. Wheels, tracks, hoods, wings and other external features do not determine the shape of the floor.

## Progression

The median usable floor grows from 24 tiles in Tier 1 to 35 in Tier 2 and 54 in Tier 3. Size each vehicle for its function, then reward the higher tier within its class. Cargo ratings do not set room dimensions. The RV is a separate native vehicle.

| Vehicle | Tier | Interior | Floor tiles | Design rationale |
| --- | --- | --- | --- | --- |
| `VVE_BangBus` | 1 | 7 × 5 | 35 | Open passenger compartment with a side exit and room behind the front seats. |
| `VVE_Bunsen` | 1 | 6 × 4 | 24 | One crew compartment between the fuel system and driving controls. |
| `VVE_Highwayman` | 1 | 6 × 4 | 24 | A single shared cabin with a side exit and clear access to the driving controls. |
| `VVE_Mule` | 1 | 6 × 4 | 24 | Removing the divider frees three tiles in the compact load bay. |
| `VVE_Prowler` | 1 | 4 × 4 | 16 | Compact cockpit with a single side exit and a cargo point behind the driver. |
| `VVE_Roadkill` | 1 | 5 × 4 | 20 | Short shared fighting compartment. The engine is outside the crew space. |
| `VVE_Scytheman` | 1 | 7 × 4 | 28 | An uninterrupted equipment bay leaves a direct route to the cab door. |
| `VVE_Toad` | 1 | 6 × 5 | 30 | Shared pod cabin with a central aisle to the hatch. |
| `VVE_Traveller` | 1 | 4 × 4 | 16 | Compact passenger cabin with a side door and room for luggage. |
| `VVE_Bulldog` | 2 | 7 × 4 | 28 | Compact fighting compartment between the tracks. |
| `VVE_Mosquito` | 2 | 6 × 5 | 30 | Small helicopter cabin with side access. The tail and rotor add no floor space. |
| `VVE_Roadrunner` | 2 | 7 × 5 | 35 | The pickup bed extends the full width of the interior. |
| `VVE_Smuggler` | 2 | 8 × 4 | 32 | Narrow passenger cabin along the center of the fuselage. |
| `VVE_Snatcher` | 2 | 8 × 5 | 40 | Open van compartment with space for passengers or equipment. |
| `VVE_Tango` | 2 | 7 × 5 | 35 | Shared troop compartment with a straight route from the rear exit to the controls. |
| `VVE_Trawler` | 2 | 7 × 7 | 49 | An open working deck preserves the native Trawler dimensions. |
| `VVE_Wagon` | 2 | 6 × 4 | 24 | Single passenger compartment with a rear luggage area. |
| `VVE_Wisent` | 2 | 8 × 6 | 48 | A wide troop bay leaves several routes to the cab door. |
| `VVE_Badger` | 3 | 8 × 6 | 48 | Shared infantry compartment with a rear entrance. |
| `VVE_BigRig` | 3 | 12 × 8 | 96 | A continuous cargo floor leaves room for bulky equipment. |
| `VVE_Burya` | 3 | 9 × 6 | 54 | Full-width equipment bay with a clear approach to the cab. |
| `VVE_Cherokee` | 3 | 14 × 8 | 112 | An open cargo hold leads to the flight deck door. |
| `VVE_Goliath` | 3 | 9 × 9 | 81 | The wall-mounted cab door leaves the center of the square deck free. |
| `VVE_Hermano` | 3 | 10 × 7 | 70 | The refrigerated cargo floor extends to the front wall. |
| `VVE_Lightning` | 3 | 6 × 5 | 30 | Tight two-person cockpit with a small luggage point. |
| `VVE_Louie` | 3 | 9 × 6 | 54 | Contiguous passenger compartment and cockpit. The tail boom is outside the cabin. |
| `VVE_Marshal` | 3 | 8 × 5 | 40 | Shared armored crew room with a rear exit and an open equipment area. |
| `VVE_Nomad` | 3 | 7 × 5 | 35 | Open passenger cabin with space behind the seats for gear. |
| `VVE_Paladin` | 3 | 9 × 6 | 54 | Armored troop cabin with an unobstructed central floor. |
| `VVE_Springbok` | 3 | 7 × 4 | 28 | Short two-row passenger cabin with side access. |
| `VVE_Udar` | 3 | 8 × 5 | 40 | Enclosed crew compartment with a central aisle. |
| `RVwithPD` | Native | 11 × 7 | 77 | A single living area with a side entrance preserves the native RV dimensions. |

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
