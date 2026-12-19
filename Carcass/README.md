# SkyCoop Reborn — UX Edition · Carcass patch

This patch targets SkyCoop RebornV1 and The Long Dark 2.61. When a networked animal dies, the host leaves a carcass with a shared stock of resources. Players can select parts in a Russian-language harvest menu, spend time harvesting and receive the selected items in their inventory. A partially harvested carcass remains for the next player.

The overlay in `dist/carcass/` contains five DLLs. All hosts and clients need the same build, with the original `Mods/` and `UserLibs/` paths preserved. The game, RebornV1, MelonLoader and their dependencies must already be installed. See the [playtester README](../README.md) for the `ux-v1.0.0-test.2` installer and manual overlay download. Back up saves, including the server world, and use a new world with trusted peers.

## Controls

1. Approach the body within 2.9 m, aim the center of the screen at it and press **G** when prompted. Movement is locked during selection and harvesting.
2. **↑ / ↓** select a resource, and **← / →** change the amount. Meat is selected in **0.25 kg** steps, or **1 kg** with **Shift** held. Other parts are selected one at a time. **Home / End** clear the selected row or select all of its remaining stock. Each row shows the selected amount and the shared stock remaining.
3. **Enter** (or numpad Enter) starts harvesting. Hide and claw require a usable hunting knife, improvised knife, cougar claw knife, hatchet or improvised hatchet in the inventory. Other parts can be harvested by hand. The menu shows the time required beforehand.
4. **Backspace** closes the menu or cancels harvesting before the completion request is sent. **Esc** also closes the menu and may trigger the normal game pause. The stock remains in the carcass when harvesting is cancelled. While the reward is pending, the client waits for the host's final response.

After server confirmation, meat is added in portions of up to 1 kg, including the final fractional portion. Weight and calories are set from the game prefab's food data. Other parts are added individually. Completion expends calories and applies wear to any tool used. The networked character uses the standard harvesting action signal, and world time advances normally.

## Stock per carcass

The patch uses the fixed balance below. Prefab names in the last column omit the `WILDLIFE_` prefix. Aurora variants are selected from the animal's data and the host's weather when it dies.

| Animal | Meat (kg) | Hide | Guts | Special parts | Sandbox names |
|---|---:|---:|---:|---|---|
| Deer | 8 | 1 | 2 | | Stag, Doe |
| Wolves | 4 | 1 | 2 | | Wolf, Wolf_grey, Wolf_Fluffy Variant, Wolf_Starving, Wolf_aurora, Wolf_grey_aurora, Wolf_aurora_Fluffy Variant, Wolf_Starving_Aurora |
| Bears | 24 | 1 | 8 | | Bear, Bear_aurora |
| Moose | 28 | 1 | 10 | | Moose |
| Rabbit | 1 | 1 | 1 | | Rabbit |
| Ptarmigan | 0.5 | 0 | 1 | 4 down | Ptarmigan |
| Cougars | 12 | 1 | 2 | 1 claw | CougarA, CougarA_Aurora |

Harvesting takes 2 seconds plus 1 per 0.25 kg of meat, 8 per hide, 3 per gut, 2 per down and 6 per claw. Time counts from host authorization. Pausing, opening another active panel, losing control, dying or moving out of range interrupts the action. Command-spawned animals marked `m_Summoned` are excluded from harvesting.

## Synchronization and persistence

- The server handles lethal damage, bleed-out after inactivity and death reports from the animal's network owner. It checks the current instance in the scene dictionary, notifies the regional spawner of the death and removes the live model using the standard packet. A naturally spawned animal may have no regional spawner. Routine unloading and population management alone do not create carcasses.
- The visual uses meshes and materials from game prefabs. Some species use existing `CORPSE_*` or carryable carcass models. Others use the animal prefab's carcass model or its static geometry lying on its side. The visual contains only transforms and rendering components. Native death, local pickup and `BodyHarvest` handling are intercepted for animals with a networked `BaseAiHook`. Items are resolved through `BodyHarvest` references and local game keys, including bonus items for claw or down. Harvesting cannot start if the client cannot resolve a selected resource.
- Carcasses are included in the standard scene snapshot, and updates are sent to participants in that scene. The client clears previous models on scene changes, disconnection and full snapshots. Late updates for an exhausted carcass's GUID are ignored. Geometry is created within 80 m for performance.
- Each carcass allows one harvester, and each player can have one active job. The host checks the connection, player slot, state, scene, distance, version and quantities. Starting a job fixes the selection and issues a single-use token. Completion is accepted from the same connection after the required time. The reservation is released on cancellation, departure, disconnection or 15 seconds after the completion deadline. Versions and tokens prevent duplicate grants even for simultaneous requests.
- Remaining stock is stored in the `CarcassesV1` field of the standard scene save. Before granting resources, the server writes the debited stock to a temporary file in the scene's directory, flushes it to disk and replaces the scene file. A write failure restores the in-memory stock and rejects the grant. This adds a full scene write per successful harvest. Normal saves, old scenes without the field and the Infinity save fix are supported. Active tokens do not survive loading.

## Reproduce the overlay build

The separate `Carcass/` build applies patches to pinned RebornV1 binaries. It needs the external inputs below to reproduce the overlay used by the release. Building the upstream solution alone is insufficient to produce this overlay.

Run the commands from `Carcass/` in a shell with Python 3 and the .NET SDK on `PATH`. Supply these local inputs first (the ignored paths below are defaults or example locations):

- A copy of the Windows x64 game installation at `game/` (or set `TLD_DIR` to an external staging directory), with TLD 2.61, MelonLoader 0.7.4 and RebornV1 dependencies. Include the generated `MelonLoader/Il2CppAssemblies/` wrappers, `MelonLoader/net6/` assemblies (including Mono.Cecil, Harmony and IL2CPP interop), and `UserLibs/LiteNetLib.dll` and `UserLibs/Mono.Nat.dll`. Tests also read `tld_Data/StreamingAssets/aa/catalog.json` in this installation.
- The stock RebornV1 `SkyCoopClient.dll` at `game/Mods/SkyCoopClient.dll` (SHA-256 `0fc4e856457a547af0116049c7c095b7f874b3058172ceabb1e9a87a97b573c6`).
- The original RebornV1 `SkyCoopServer.dll` in a separate location, for example `../reborn-stock/SkyCoopServer.dll` (SHA-256 `A1D5753AE661D71A8B10306493F33321FB86277269A99A0935FF371BB9362D5F`). Obtain both stock binaries from the upstream [RebornV1 release](https://github.com/Filigrani/SkyCoop/releases/tag/RebornV1).
- A .NET 10 SDK and Mono.Cecil 0.11.6 available to `SaveFix/Patch.csproj` via NuGet restore or the local package cache.
- A .NET 6 reference assembly directory containing the reference DLLs at `net6ref/` (or set `NET6_REF`) and a compatible .NET runtime executable at `runtime6/dotnet` (or set `DOTNET6`).
- For tests, the external `Sandbox` JSON file at `Carcass/Sandbox`, containing the game's normal and aurora prefab mappings (17 variants).

Generate the Infinity save-fixed server first using the original server as input and a new output file. The output path must not already exist. In the example staging tree, keep the stock server outside `game/Mods/` so that the fixer can create the new DLL there.

```sh
export TLD_DIR="$PWD/game"
export NET6_REF="$PWD/net6ref"
export DOTNET6="$PWD/runtime6/dotnet"
dotnet run --project SaveFix/Patch.csproj -- ../reborn-stock/SkyCoopServer.dll "$TLD_DIR/Mods/SkyCoopServer.dll"
```

The fixed server must have SHA-256 `23bbb4a929639382d2bf69126e8bf6913c4c165004d1514a555c4b625df75bb6`. The client must remain the stock binary with the hash above. With those inputs in place, build and test using the local toolchain:

```sh
export DOTNET_PROCESSOR_COUNT=4 DOTNET_EnableDiagnostics=0
python3 build.py
python3 test.py
(cd dist/carcass && sha256sum -c SHA256SUMS)
```

`build.py` uses local Roslyn and Mono.Cecil, verifies both input hashes and produces two patched mod DLLs under `dist/carcass/Mods/`, three managed patch libraries under `dist/carcass/UserLibs/` and a `SHA256SUMS` manifest. The installer uses a pinned ZIP of the five-DLL overlay. When `DOTNET6` is unset, the scripts try `runtime6/dotnet` first and fall back to the system dotnet with `DOTNET_ROLL_FORWARD=Major` if that executable is unavailable. On Windows, set `DOTNET6` to a compatible Windows `dotnet.exe`.

`python3 test.py` runs a lethal damage scenario on the input server (expected exit code 42) and then on the candidate (expected exit code 0). It uses real packets in memory, the RebornV1 server dispatcher, the client state machine, file-based save/load methods and a temporary world under `build/`. Coverage includes the Sandbox variants, simultaneous requests, partial harvest, cancellation, tokens, failed writes, late joins and depletion. A Cecil audit checks client call sites, Harmony bindings, referenced game methods and patch boundaries. A second build in a clean directory must reproduce all five DLL hashes.

On a host that permits sockets, run the additional network test:

```sh
python3 test.py --loopback
```

This also exercises `tests/Wire.cs` using real LiteNetLib connections on IPv4 loopback, the game server dispatcher, the host client and two simulated remote clients. It covers death reported by the network owner, simultaneous requests, a single grant, repeated confirmation and a late-join snapshot after reloading from disk.

## What to verify in the game

1. Join the same scene from a Windows host and a remote client. Kill a naturally spawned deer. On both machines, verify the live animal disappears, the carcass sits correctly on a slope, the G prompt appears and Cyrillic text is readable. Try harvesting simultaneously. One player should receive the reward.
2. Harvest 0.25 kg, then 1.25 kg of meat. Check weight, calories and cooking the final fractional portion. Test harvesting hide, knife condition, cancellation, leaving the scene and disconnecting during harvesting. The other player should see the correct remaining stock and be able to continue.
3. Repeat with rabbits and ptarmigan after stunning and shooting, then with normal and aurora cougars. Check actual DLC prefabs, down and claw, absence of carryable duplicates and absence of live-animal sounds or behavior. Ensure wolf and aurora variants retain recognizable fur. The client tries the exact prefab geometry first for these variants, then an available carcass model.
4. Leave one carcass partially harvested and deplete another. Rejoin from the remote client, save the world and restart the host. Check both scenes, player inventories and subsequent joins. If something differs, report the species, scene and action and attach `MelonLoader/Latest.log` from both machines after removing private information.

This is an experimental engine playtest candidate. The Windows installation, Unity input, optional DLC assets, materials, lighting and actual rewards through IL2CPP need in-game verification. The local build and test commands require external inputs and were not rerun during this documentation and installer update.

The menu uses fixed stock and times, excluding freezing, decay, skill, quartering, fat and arrow recovery. The RebornV1 server has no complete player inventory. The client checks tool availability and wear, while the host controls stock and authorizes grants. Resources can be lost if the connection drops after the server saves the debit but before the reward enters the inventory. Manual rollback of unsynchronized host and player saves is outside the protocol.
