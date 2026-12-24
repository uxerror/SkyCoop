# SkyCoop Reborn — UX Edition · Test 3.6 for The Long Dark 2.61 (Steam)

The experimental overlay built into `dist/carcass/` targets the pinned RebornV1 client and Infinity save-fixed server. Use the same five Test 3.6 DLLs on the host and every client. The deployment includes a SHA-256 manifest. Back up your game and server saves, and use a disposable test world with trusted peers. The offline checks exercise the patched server and client code. Live Unity behavior and Windows installer GUI behavior require playtesting.

AimFix improves first-click targeting. Live testing is still needed. Run `python -B tests/persist36.py` after building to check accepted drops and drawer updates across two server restarts. Close drawers before quitting; the test does not cover pending client uploads.

## Placed storm lantern · Test 3.6

Placing a burning `GEAR_KeroseneLampB` beside a wall gives the placer and other players in that scene a warm point light. Each dropped GUID has its own expiry. Another player can pick up the lamp with its remaining fuel. A scene snapshot can arrive before the first clock packet or before the world model is available. The client waits for server time and retries a missing placed model through the stock gear factory. Re-entering the scene uses the same expiry saved at placement.

At 00:33:03–00:33:05 in `live36.log`, the client sampled a burning preview, logged `PlaceMeshInWorld`, and the host received `ClientSendGear`. The pickup logged Style 0. The sequence repeats at 00:33:49. The filtered session contains no tagged deposit (`сдача`) or model (`модель`) record. An ordinary pickup can restore the lamp's native switch from its gear JSON. An ordinary visual carries no lamp deadline and the stock bogus-gear factory strips the native lamp component.

The 3.5 placement prefix resolves `m_ObjectToPlace` and captures its gear before the native placement call. Its postfix resolves the saved object, logs the name and calls `SendDropItem`. Inside that method the injected hook sees `gear.Serialize(false)` before the stock proxy encoder and packet send. The host uses the received style and full JSON to construct its scene row. A successful tagged pickup would have style `0x3513`. These call sites locate the problem upstream of point-light brightness. The log cannot identify which admission guard ran.

The 3.5 offline reproduction reaches the ordinary path when the lamp remains paused by its own placement stow, or when the live switch drops between a burning preview and an on-state native save. The installed `ItemLiquidVolumeConverter` exposes native read/write thunks. Its live JSON representation is absent from the log. The former harness always serialized a field object. Test 3.6 also exercises an integer scalar and requires agreement between the encoded quantity, decoded native proxy and live item. Pickup writes the settled quantity in the same representation. Unrecognized payloads keep the ordinary gear path.

**Time and fuel.** In the pinned IL, a flare or torch finishes at `m_LastServerTime + (GetModifiedBurnLifetimeMinutes() - m_ElapsedBurnMinutes) / 60`. Their deserialization hooks convert elapsed hours back to minutes. Packet 77 carries elapsed game hours separately from normalized time of day. The stock timeline advances by 1/300 game hour per ordinary real second and also sends its elapsed hours after time skips. The lamp reads the saved `m_CurrentFuelLitersProxy` and the item's `GetModifiedFuelBurnLitersPerHour()`. Both expose `ItemLiquidVolume.m_Units` as a signed 64-bit quantity. Dividing those quantities gives game hours directly. The calculation assumes the modified rate sampled at placement for the ground interval. It applies to finite fuel and a positive rate.

| Stock path | Lamp-specific behavior |
|---|---|
| Held item to placement or drop | A burning lamp can switch off during placement unequip. A pause observed inside the burning item’s stow belongs to that operation. Placement can also corroborate its exact burning preview with the native saved switch. Unequipping another item leaves the preview intact. Independent off and pause callbacks invalidate it. Cancellation clears it before a restore can send gear. The final check reads current fuel, pause and extinguish state again. |
| Client deposit, packet 21 | The client adds the measured rate and any fractional debit to the nested lamp JSON, keeps the native fuel and switch fields, and sends style `0x3501` with a duration. Unsupported item shapes, fuel quantities or rates use ordinary gear serialization. |
| Host insertion and save | The host checks the peer, drop permission and cooking flags. It opens the actual nested gear JSON and requires a positive bounded fuel quantity and rate, a debit in [0, 1), and an exact match to the duration in wire precision. It saves the full proxy, stock drop time and the first representable clock reading at or after expiry with style `0x3512`. |
| Observer | A tagged visual includes its source scene, start time and interval validity. A decoded visual and its factory retries belong to one scene entry. Removal retires its GUID. Fresh snapshots reuse one render-only point light per root at the authored indoor anchor. Server time controls that light through time skips and expiry. |
| Authorized pickup, packet 22 | The host subtracts elapsed hours times the saved rate before rounding. It sends a stowed, settled item with style `0x3513`. A positive remainder takes at least one native unit, and the fractional debit follows the live inventory item into its next placement. The picker checks the receiving lamp, rebases its native clock, restores the switch state and reconciles native catch-up. If rebasing fails, the settled proxy can deserialize stowed. |

The host still relies on the peer for inventory ownership and its modified rate. The protocol accepts up to 16 billion native units for either quantity, up to 168 game hours per interval, and host hours from 0 through 1,048,576. These are admission limits. The client always obtains the rate from the game. At large world ages where an ordinary one-second tick rounds to zero, the host accumulates those ticks until its stock float clock can advance. Scene saves retain the start and the fuel calculation inputs. A server restart can discard less than one clock step of unreported tick time.

A recognized lamp with a bad saved interval or unusable host clock returns a failed pickup and stays in the scene with its original JSON. Bounded earlier Test 3.5 rows (`0x3502`) settle against their saved start and finish. Untagged and unknown-style lamps retain the stock pickup path. Use the corrected five DLLs together for the tagged scene trailer and pickup format.

**Live check.** In a dark interior, place one lit and one unlit lamp close to a wall. Compare the pool of light on the wall for the placer, a guest and a late joiner. Leave and return, accelerate game time, and have the guest pick up and reposition the lit lamp. Compare the inventory fuel reading and the final extinction time. Also check plain inventory drop, cancelled preview and a guest disconnect. Client and host logs use the Russian prefix `Фонарь на земле`. Match the GUID across the visual, host pickup and removal lines. Match `capture` to the gear instance, then check `unlit`, `fuel-json`, `fuel-check` or `packet-check` if it reaches ordinary style. The host logs ordinary receipt, tagged admission and scoped visual validity. The observer logs ordinary style, scene rejection, model creation and clock. Per minute, the client budgets 12 samples per diagnostic stage plus 96 transition lines, and the host budgets 64 lines. Unity rendering, native serialization and pickup animation timing still require this playtest.

> Для игроков. Все участники используют пять DLL версии 3.6. Поставленный горящий фонарь должен освещать стену у всех игроков до исчерпания топлива. При подборе другим игроком остаток топлива сохраняется.

## Held storm lantern

Test 3.4 attaches a single render-only storm lantern to each remote holder. The installed `GEAR_KeroseneLampB` world model has a top knob. The client adds a bent carrying bail to the copied static mesh, using its metal material and the measured carrying height. The glass, shell and bail inherit the prefab's 1.25 scale. Each avatar's final animation update places the center of the bail's grip between the curled middle-finger bones and holds the lamp upright. Models with an authored handle use its measured crest, with mesh bounds available for CPU-stripped geometry.

The owner samples the held game's lamp switch, fuel, pause, extinguish, unequip and death state. The existing reliable-ordered held-gear packet carries variant 1 for a burning lamp and 0 for an unlit lamp. It sends on changes and refreshes every three seconds while the lantern is held. The server checks the connected peer, slot, gameplay state and scene. It forwards the state to other players in that scene and includes it in the existing scene-entry gear snapshot. Switching gear, death, scene departure and disconnect clear the relevant presentation. The host's player uses the same client path as a guest.

On each observer, the lit variant enables a warm Unity point light at the glass and switches to the prefab's lit glass when available. The remote presentation uses mesh components and a light. The owning player's native lantern manages first-person lighting, fuel and heat.

## Controls

1. **Stone and live rabbit.** After a stone triggers a stun on a network rabbit, aim at the grounded rabbit and use the game's ordinary interaction (default **left mouse button**). The winner of the host claim takes a live rabbit in hand. Use the game's kill or release choice. Kill places one **GEAR_RabbitCarcass** in inventory. Open the inventory carcass to harvest it with the game's own controls. An ignored stun expires after eight real seconds. Release or loss of the holder returns the animal to normal wildlife simulation.
2. **Dead rabbit.** Use normal interaction (default **LMB**) to put a whole rabbit in the backpack. Select the carcass in inventory and use the game's harvest action. A partial rabbit opens the game's body-harvest panel with the remaining stock. A whole rabbit uses the same panel if pickup preflight cannot find a harvestable inventory prefab. A pickup awaiting host settlement stays protected.
3. **Large carcass.** Aim at the grounded body within 2.9 m and use normal interaction. The game's **Panel_BodyHarvest** opens in place. Release the opening click, choose quantities and a tool, then select **Harvest**. One meat unit is 0.25 kg. Hide requires a usable knife or hatchet. Stay within 15 cm of the starting position. A successful host grant charges the selected tool once and updates the shared stock. Use the native Back/Cancel action or Backspace to close.
4. **Down and claws.** The panel's hide row shows ptarmigan down by count. For a cougar, take the hide and reopen the panel to select the claw in that row. A claw requires a usable knife or hatchet. Each confirmation debits the selected part at the host.

## Rabbit ownership and saves

The rabbit commands use the existing reliable ordered carcass packet IDs. All participants must use **Test 3.6**. The server validates connection, player slot, scene, gameplay state, species and active live animal. It accepts a stone report within 35 m. The client supplies the stone collision and the host cannot independently raycast the Unity world. The player holding simulation ownership and the player who hit or picked up the rabbit may differ.

At stun the host removes the old wildlife identity from all clients. It retains one healthy animal with a fresh GUID, its original HP and spawn region in the scene save. Ordinary updates, damage and population despawn are suspended briefly. Clients display a grounded mesh taken from the live rabbit prefab. A save/load during this interval recovers a live animal. An old controller packet for the retired GUID cannot overwrite it.

The stun has a generation token. The host gives one claimant within 3 m a separate hand token, hides the ground view and allows up to 45 seconds for a decision. A local native rabbit presentation runs `PickupWildlifeItem` and the game's own hand animations. Its network hook is scoped out of the regular update and timeout path. On a choice, the client cleans up via the native release callback, retires the hand model and sends the authenticated decision. Release, timeout, disconnection and scene departure resume the saved animal at its ground position on the next wildlife update. Kill debits the animal and updates its spawn region on disk before the server replies. Whole dead pickup uses the same durable debit on ground stock.

The recipient consumes a matching grant before instantiating the game's harvestable, unstacked rabbit gear in inventory. The game and Reborn then own inventory harvesting, gear serialization, dropping and pickup. A failed host checkpoint restores the live rabbit or dead stock. A disconnect after a successful disk debit but before local inventory settlement can lose the item. There is no durable redelivery.

After a whole pickup or an in-hand kill is submitted, the client retains the action until the host grants or denies it. The ten-second hand timeout and a snapshot of the same scene can clear the presentation while the reply is in transit. A matching denial still displays a notice if the host has already announced the rabbit's escape. Each outstanding action belongs to its original player, connection, peer and scene session. At eight outstanding settlements the client asks the player to wait before starting another rabbit pickup or claim. A reply frees a slot.

## Native panel binding

The inspected RebornV1 IL shows that the stock stun prefix writes zero HP, the regular animal hook disables wildlife interaction, and Minimalizer disables BodyHarvest after Awake. Native CanEnable can refuse panel entry even with normal player controls, and immediate and cached overlay state can differ. The shipped CanEnable wrapper calls the native IL2CPP implementation. Its internal rejection predicate is unavailable through the wrapper.

Each ground view has a Gear-layer collider and a game SimpleInteraction. The stock ray-hit postfix recognizes the interaction collider. For rabbits it can also resolve an unclaimed, upward-facing surface hit within 14 cm of the box. This uses the same native interaction dispatch, checks line of sight to the rabbit, and yields to existing gear, an active interaction, weapon aim and UI. The mapped interaction rechecks camera aim and player range. For ground harvesting it creates a temporary instance of an authored ground corpse prefab, refreshes the game's references and initializes resources before applying the species metadata and host quantities. It uses CORPSE_Deer as the ground hierarchy when the species has only a wildlife or carryable template. The selected instance is excluded from native body registration. The code calls the real CanEnable, Enable and row getters. A refusal or stock mismatch closes the attempt and shows a HUD message. The host stock remains available. Independent callbacks for vanilla transfers, tool wear, quartering and time passage stay fenced to the managed selection.

## Native panel limits

- The panel presents meat by weight and hide/guts by count. Four wire units equal exactly 1 kg. A weight that does not equal an integer multiple of 0.25 kg, an empty request, or a request exceeding stock must be corrected before starting. The server independently validates the quantities.
- The panel's vanilla estimates reflect game harvesting rules. The panel uses the host timer below. World time runs normally. Quartering, accelerated time, harvesting timelines, skill XP, fat, arrow recovery, bonus drops and partial vanilla payouts are disabled for the managed selection. Freezing and decay are outside the shared stock model.
- The client keeps the exact tool chosen in the panel, including an optional tool used for meat. Dropping the tool before `finish` cancels the job. After `finish`, a matching `grant` charges the same live tool even on the ground or after selecting another tool. The client consumes the grant before applying wear. A replay has no effect. Denial and pre-finish cancellation give no items and cost no condition or calories.
- Before adding the first item, the client makes one wear call and checks that the tool lost HP or became worn out. The existing positive-rate formula is `m_HPDecreasePerHourUse × host seconds / 60`. Other tools use `DegradeOnUse`. Hands carry no wear charge. A destroyed or already worn-out tool, or a tool that lost its original harvesting component, forfeits the local payout. If wear throws, destroys the object before condition can be read, or leaves its condition unchanged, the client also withholds items and calories. Wear already applied can be lost. There is no substitute tool or second attempt.
- Tool possession and condition remain a client trust boundary. Requests carry quantities. The host checks stock and the reservation, and relies on the client to validate tool identity and apply wear. The host has already saved the debit when the grant arrives. It cannot refund failed local settlement or repair a partial inventory insertion.
- A stale selection closes when another player reserves or changes its stock. Reopen the body after the other player finishes. Loading a scene, losing control or disconnecting cancels outstanding local work. A submitted grant is fenced to its scene, connection and player. A disconnect after the host saves a debit can still lose loot. The protocol has no durable grant redelivery.
- When the local player changes, cleanup disables the panel only while it still owns the proxy, then retires the proxy. The replacement path skips the old player's normal exit and makes no control-mode writes. A panel rebound to an inventory body keeps its selection. A failed cancellation send is logged and local reset still disposes the carcass views. A reservation left on the host can expire.
- Most panel callbacks read the singleton panel's current target. If Unity delivers an old confirm, cancel or completion callback after rebinding, it can act on the newer selection or enter vanilla handling. The offline fixtures exercise rebinding. Actual callback order and the native disable method's effects on movement, camera and held items still need an in-game check.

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
- The visual uses meshes and materials from game prefabs. Some species use existing `CORPSE_*` or carryable carcass models. Others use the animal prefab's carcass model or its static geometry lying on its side. A dedicated interaction child supplies hit detection separately from the copied geometry. Native death, local pickup and `BodyHarvest` handling are intercepted for animals with a networked `BaseAiHook`. Items are resolved through `BodyHarvest` references and local game keys, including bonus items for claw or down. Harvesting cannot start if the client cannot resolve a selected resource.
- Carcasses are included in the standard scene snapshot, and updates are sent to participants in that scene. The client clears previous models on scene changes, disconnection and full snapshots. Late updates for an exhausted carcass's GUID are ignored. Geometry is created within 80 m for performance.
- Each carcass allows one harvester, and each player can have one active job. The host checks the connection, player slot, state, scene, distance, version and quantities. Starting a job fixes the selection and issues a single-use token. Completion is accepted from the same connection after the required time. The reservation is released on cancellation, departure, disconnection or 15 seconds after the completion deadline. Versions and tokens prevent duplicate grants even for simultaneous requests.
- Remaining stock is stored in the `CarcassesV1` field of the standard scene save. Before granting resources, the server writes the debited stock to a temporary file in the scene's directory, flushes it to disk and replaces the scene file. A write failure restores the in-memory stock and rejects the grant. This adds a full scene write per successful harvest. Normal saves, old scenes without the field and the Infinity save fix are supported. Active tokens do not survive loading.

## Offline build and checks

Run the following commands from the `Carcass/` directory. Prepare the local inputs before running the build or the tests. The release overlay supplies the five deployment DLLs. Obtain the build prerequisites separately.

- Python 3 and a local .NET SDK on `PATH` with the Roslyn C# compiler (`csc.dll`).
- A local The Long Dark 2.61 Steam installation with the RebornV1 inputs and generated MelonLoader IL2CPP assemblies. The default input directory is `game/`; set `TLD_DIR` to use another directory. It must contain `Mods/SkyCoopClient.dll` (stock RebornV1), `Mods/SkyCoopServer.dll` (Infinity save-fixed RebornV1), `UserLibs/LiteNetLib.dll`, `MelonLoader/Il2CppAssemblies/` and `MelonLoader/net6/` with the loader, interop, Harmony and Mono.Cecil assemblies. The full tests also require `UserLibs/Mono.Nat.dll` and the game asset catalog at `tld_Data/StreamingAssets/aa/catalog.json`.
- The .NET 6 reference assemblies in `net6ref/` (or the directory set in `NET6_REF`). This directory must directly contain the reference DLLs. A local .NET 6 runtime executable is expected at `runtime6/dotnet` by default, or at the path set in `DOTNET6`. When that executable is absent, the runner uses the SDK's `dotnet` with major-version roll-forward.
- For the full test suite, the TLD 2.61 `Sandbox` wildlife data JSON at `Carcass/Sandbox`, containing the normal and aurora prefab names for the 17 variants checked by the suite.

The build pins the input client to SHA-256 `0fc4e856457a547af0116049c7c095b7f874b3058172ceabb1e9a87a97b573c6` and the input server to `23bbb4a929639382d2bf69126e8bf6913c4c165004d1514a555c4b625df75bb6`. The separate `SaveFix/` project can produce the Infinity save-fixed server from the stock RebornV1 server. That project requires the .NET 10 SDK and Mono.Cecil 0.11.6 available to NuGet restore.

```sh
python build.py
python test.py
(cd dist/carcass && sha256sum -c SHA256SUMS)
```

The output contains five DLLs and a manifest. The test rebuilds in two directories, checks exact file hashes, resolves wrapper references with Cecil and compares the modified methods against the installed binaries. The default tests exchange byte packets in one process. Run `python test.py --loopback` for additional tests that bind IPv4 localhost and race two clients on the production LiteNetLib endpoints.

For the placed-lamp regression, the same harness builds the selected source tree and runs its placement encoder, gear and pickup packet handlers, native pickup call site and production server in memory. It uses a real scene file and distinct observer views. Native objects and rendering use test doubles. A behavior failure returns 42. The parent host can add `--loopback` for the IPv4 transport run.

```sh
python test.py --ground-lamp /path/to/Test-3.5
python test.py --ground-lamp .
python test.py --ground-lamp . --loopback
```

For the held-lantern regression, run the current harness against either source tree. It rebuilds that tree with the local pinned DLLs. A failing behavioral check returns a nonzero exit code.

```sh
python test.py --lantern /path/to/Test-3.3
python test.py --lantern .
python test.py --lantern . --loopback
```

The focused test executes the selected client's held-gear polling branch, encoder and decoder with native game objects supplied by a test rig. The default transport delivers bytes in memory through the deployed server dispatcher, scene broadcast, scene-entry snapshot and disconnect handlers. It tests fresh and reused replacement IDs. The loopback option uses the original LiteNetLib DLL on IPv4 localhost and reports the accepted peer and player slot for each join. Both transports dispatch through the retired server peer and check the replacement's gear and any vacated slot. The affine rig exercises readable and CPU-stripped mesh data, including the measured static shell and glass. The lifecycle checks cover ordered scene entry, recovery during a continuous equip and harvesting cleanup after a lantern failure. After six quick attempts, construction retries once every three minutes. A failed hand pose retries on the same schedule using the registered visual.

**Unity playtest (pending).** In a dark interior, have the host hold the installed unlit lamp while a guest watches the grip. Inspect both feet of the metal bail where they meet the cap. Light the lamp and walk, crouch and turn beside a wall. Watch whether the curled fingers stay in contact with the grip throughout the animation. Check the bail material, unlit and lit glass, light on the wall and the owner's first-person view. Swap roles, light both lamps and extinguish one. Have a third player enter the scene while the other lamp burns. Repeat with fuel exhaustion, stow, gear switch, death, scene change and a disconnect followed by slot reuse. Inspect the dropped lamp and a held torch as controls.

The focused rabbit regressions exercise the production packet handlers with inventory and hand doubles. After building, run these commands from `Carcass/` to check the current client and built server. The focused checks return exit code 42 on behavioral failures and 0 on success.

```sh
python test.py --rabbit-settlements .
python test.py --rabbit32 .
python test.py --meat .
```

## Test matrix

### Ground carcass first interaction (Test 3.6)

In `aim-live.log`, the rabbit's native callback ran repeatedly with input enabled. It rejected aim before the pickup request. In the patched Reborn client, all exits from the dropped-gear postfix reach `FindGround(hit, ref gi, ref interactiveObj)`. The callback on `SimpleInteraction.PerformInteraction` receives the interaction instance without a hit point. Test 3.5 used the same aim selector for Shift+G and native interaction. Test 3.6 opens through native interaction only. The opening press and release remain fenced from panel confirmation.

The offline probe reproduces a stock hit on the edge of a visible box while the camera's forward ray passes just outside it. Pristine 3.6 loses the mapping, or rejects the first callback if the game already mapped the body. It also rejects a directly visible rabbit face when a slope hides the center. Creation-time bounds can both miss a collider that moves onto the ray and accept one that moves away. The former sight check leaves a 5 mm gap before the box. A wall 2 mm in front reproduces acceptance through cover. Inside the rabbit margin, a clear center alone could also authorize an empty or gear-covered floor.

The client ranks current physical boxes first. An exact native hit can supply a segment from the camera to the reported point when the forward ray misses a physical target. The callback checks current geometry, cover, player distance and the selected body again. It can reuse that segment only for the same frame, mapping, player and camera pose. A new physical target under the crosshair takes priority. Direct rabbit hits need a clear face. The 14 cm floor assist still requires a visible center and now recasts for eligible ground on the callback. Player reach is 2.9 m, camera entry is under 4 m and the host independently enforces 3 m.

From the candidate directory, build once and run the same probe against both source trees. Exit 42 indicates a behavioral failure. Exit 0 indicates all cases passed.

```sh
python build.py
python test.py --aim36 /path/to/pristine-3.6
python test.py --aim36 .
python test.py
```

The probe uses production interaction and panel code with modeled camera rays, collider bounds and physics hits. The live log does not include the stock ray, camera pose or blocking collider. Actual near-crosshair sampling, player/crouch colliders, slopes and callback timing still need a Unity playtest. On a miss, compare `rabbit/find` with `Carcass interact-blocked` for the same body and frame. The first 16 refused callbacks logged by the aim and input checks include a reason, player and camera distances to the body pose, camera position and forward direction.

### Rabbit interaction regression (TLD 2.61)

The rabbit interaction tests use a synthetic version 1 `WILDLIFE_Rabbit` save row with stock `[4,1,1,0,0]`. The fixtures exercise empty `m_BodyHarvest` caches with an authored component present and native hit dispatch before the next Update. The cause of the known intermittent second-click issue in Unity remains unconfirmed.

The 2.61 wrappers expose the inventory selection, harvest action, gear cache and four-argument body panel entry. The stock Minimalizer disables BodyHarvest in its Awake postfix. The existing scoped exemption covers rabbit gear. The stock inventory-use postfix handles presents, and the gear manual-start crafting hook reads `m_Harvest` for blueprint overrides. No stock patch targets `Panel_Inventory.OnHarvest` or `Panel_BodyHarvest` in the inspected client. The client now refreshes and binds the returned inventory instance and observes the inventory action and panel entry. Native inventory retains control of harvesting. The wrappers do not reveal its native implementation.

The focused checks include host replay of the synthetic pose and stock, a camera ray 10 cm outside the physical box, competing targets and cover, missing caches, a returned prefab, late pickup, and a mixed ground grant of 0.25 kg of rabbit meat, one pelt and one gut. The test drives native inventory selection and panel callbacks through doubles. Actual game layers, component layout, input dispatch, panel entry and drop/re-pick serialization require in-game playtesting.

During playtesting, filter the client log by the affected rabbit GUID and `Carcass rabbit/`. Follow `receive`, `view`, `aim`, `find` and `interact`. Pickup adds `preflight`, `request`, `carried`, `inventory` and `inventory-ready`. Match the gear instance number to `inventory-action` and `inventory-panel`. Ground rabbit panel entry records `ground` with the stock version and quantities. Aim and ray selection log transitions. Each stage has its own limit of 16 records per client process.

### Ground meat regression (TLD 2.61)

The stock client's `GearCookingVisual.SetupGrubMesh` IL reads `FoodItem` and `FoodWeight` directly from a prefab. The `GearItem.m_FoodItem` wrapper reads a field that can be null. The offline ground meat fixture exercises harvesting with empty cache fields and valid components.

The client checks the selected raw meat before requesting a host reservation. It tries the native row, species harvest references and then the species asset key. It uses a finite positive kcal/kg from the food weight component or derives it from total calories and a positive item weight. The accepted prefab and density stay with the job through the grant. The first 64 `Carcass meat` diagnostics include the lookup result. Meat candidate records identify the source, cache and component flags, density basis and kcal/kg.

Unity prefab data and inventory instantiation are simulated. The fixture checks the resulting inventory instances and the host balance.

### Two-player scenarios

| Scenario | Offline coverage | Check in TLD with two players |
|---|---|---|
| Stone, owner and remote shooter | Patched packet dispatcher, HP, old GUID removal, expired stun and stale commands | Hit once on each ownership arrangement. Both see a grounded rabbit. Wait eight seconds and watch it escape. |
| Two claimants | One live claim, foreign token rejection, release, disconnect, timeout, disk failure and replay. The socket race runs with `--loopback`. | Click together. Only the winner should see native hand choices. Release while the other player watches. Disconnect while holding and rejoin. |
| Kill, direct death and save | Native API calls against wrappers, callback doubles, one inventory insertion, whole saved pickup, partial balance and fast repeated pickup | Kill in hand. Check one inventory carcass and no ground body. Drop it, have the other player pick it up, harvest a portion, drop/re-pick it again and compare the remaining stock. Shoot a live rabbit and repeat pickup after reloading. |
| Large bodies and input | Scoped mapped interaction, ordinary action passthrough, UI/range/cover, held click/release, CanEnable/Enable signature and row checks | Try deer, wolf, bear and moose, including a held stone, weapon, food and an intervening object. Check that the body stays in place, the opening click cannot confirm, and aiming elsewhere preserves ordinary use/fire. |
| Partial harvest and competing menus | Two clients, native rows, down and claw selection, one lease, tool identity, wear, cancellation and atomic partial debit | Choose 0.25 kg, then 1.25 kg and hide with a blade. Have the other player reserve the same body. Compare both balances and tool condition. |
| Lifecycle, saves and other species | 17 variants, 7 resource groups, rebind to vanilla inventory, dropped/destroyed tool, failed send, scene/player replacement, exhausted bodies, Infinity and legacy saves | Interrupt with a popup, movement, scene change or disconnect. Check walking, camera, chat, stone use, ptarmigan down, cougar claws and single-player harvesting. |

**In-game risks.** Physics selection layers, rabbit mesh pose, first-person animations and native release cleanup, gear drop/restore serialization, corpse prefab composition, native panel entry and overlay timing depend on the running game. Tests use substitutes at the Unity/IL2CPP boundary. The game-native method bodies and world prefab bundles require a game installation. Down and claw prefab resolution and localized row labels require verification with the corresponding game content. A shooter already aiming at an unrelated target should retain the game's normal input behavior.

For failures, record scene, species, ownership, action, quantities and tool. The first 80 `Carcass input` transition samples include frame, body/action, mode, controller, inspect, chat and overlay state. Look for `rabbit/claim`, `rabbit/held`, `rabbit/kill`, `rabbit/carried`, `native/interact`, `native/check`, `native/bound` or `native/unavailable` in the matching host and client logs. The native check records the actual target, initialization, condition, resources, host stock and CanEnable result.
