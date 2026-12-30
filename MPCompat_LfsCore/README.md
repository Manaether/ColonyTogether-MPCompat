# [AE-MPCompat] - [LFS] UI Rethemed - Core

Compatibility add-on for [[LFS] UI Rethemed - Core](https://steamcommunity.com/sharedfiles/filedetails/?id=3832843406). Package ID: `mpcompat.lfs.core`. Supports **RimWorld 1.7** with ColonyTogether (`Rimworld.Multiplayer` / `RimworldMultiplayer.Api` v11) and Harmony. This module patches the installed target, not a replacement for it.

## Installation

Copy this complete folder into RimWorld's `Mods/` directory on the host and all clients and enable the same build on every seat. Use the load-after order in [About/About.xml](About/About.xml): `brrainz.harmony`, `Ludeon.RimWorld`, `Rimworld.Multiplayer`, `LazyFridayStudio.UIRethemed.Core`. Optional integration targets are needed only when using their features. See the [installation guide](../README.md#install-a-fix) and [build instructions](../README.md#building-from-source).

## Fixes

- Scans loaded `UIRethemed*` assemblies and registers concrete `Window`/`ThemedPopup`-derived types as local with `RegisterWindowRule`, excluding abstract/generic types and `MainTabWindow` subclasses. This avoids `GenericWindowMirror` stripping the delegate-backed content used by themed choice menus.
- Stabilizes client-side `HoverCard.Request` keys for replicated pawn and game objects using stable identities (pawn ID, relevant def/record IDs), including skill, trait, ability, hediff, health, need, thought, bill, log and tuple keys. This avoids unstable UI hover identity when a replica is refreshed.
- Leaves native main-tab gameplay routing in place; individual LFS add-ons supply their own ownership filters or gameplay relays.

## Verification and limitations

The shared offline suite checks the installed `HoverCard.Request` signature. That is not a live test of every dynamically discovered popup. Test opening and closing menus, hovering while replica data updates, and triggering actions from local windows on two seats. Local presentation does not itself make a gameplay-changing callback host-authoritative; verify that separately with the dedicated modules.

Source: [Source/](Source/) · Compatibility metadata: [compat.json](compat.json) · [Shared regression checks](../README.md#regression-checks).
