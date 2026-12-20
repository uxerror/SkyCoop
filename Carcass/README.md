# SkyCoop Reborn — UX Edition · Test 3.3 for The Long Dark 2.61 (Steam)

The experimental overlay built into `dist/carcass/` targets the pinned RebornV1 client and Infinity save-fixed server. Use the same five Test 3.3 DLLs on the host and every client. The deployment includes a SHA-256 manifest. Back up your game and server saves, and use a disposable test world with trusted peers. The offline checks exercise the patched server and client code. Live Unity behavior and Windows installer GUI behavior require playtesting.

**Known issue:** Rabbit pickup may require a second click. No fix is available yet in Test 3.3.

## Controls

1. **Stone and live rabbit.** After a stone triggers a stun on a network rabbit, aim at the grounded rabbit and use the game's ordinary interaction (default **left mouse button**). The winner of the host claim takes a live rabbit in hand. Use the game's kill or release choice. Kill places one **GEAR_RabbitCarcass** in inventory. Open the inventory carcass to harvest it with the game's own controls. An ignored stun expires after eight real seconds. Release or loss of the holder returns the animal to normal wildlife simulation.
2. **Dead rabbit.** Use normal interaction (default **LMB**) to put a whole rabbit in the backpack. Select the carcass in inventory and use the game's harvest action. A partial rabbit opens the ground menu with its exact remaining stock. A whole rabbit also opens this menu if the client cannot find an owned harvest component on the pickup prefab. A Russian notice explains the ground action. **Shift+G** opens the same menu directly on available dead stock.
3. **Large carcass.** Aim at the grounded body within 2.9 m and use normal interaction. The game's **Panel_BodyHarvest** opens in place. Release the opening click, choose quantities and a tool, then select **Harvest**. One meat unit is 0.25 kg. Hide requires a usable knife or hatchet. Stay within 15 cm of the starting position. A successful host grant charges the selected tool once and updates the shared stock. Use the native Back/Cancel action, G or Backspace to close.
4. **Bitmap fallback.** On dead ground stock, Shift+G opens the bitmap menu. Use ↑/↓ to select a row, ←/→ to change quantity, Shift+←/→ for 1 kg, Home/End for none/all and Enter to submit. This also handles ptarmigan down and cougar claws. Only the live pickup interaction is available on stunned rabbits.

## Rabbit ownership and saves

The rabbit commands use the existing reliable ordered carcass packet IDs. All participants must use **Test 3.3**. The server validates connection, player slot, scene, gameplay state, species and active live animal. It accepts a stone report within 35 m. The client supplies the stone collision and the host cannot independently raycast the Unity world. The player holding simulation ownership and the player who hit or picked up the rabbit may differ.

At stun the host removes the old wildlife identity from all clients. It retains one healthy animal with a fresh GUID, its original HP and spawn region in the scene save. Ordinary updates, damage and population despawn are suspended briefly. Clients display a grounded mesh taken from the live rabbit prefab. A save/load during this interval recovers a live animal. An old controller packet for the retired GUID cannot overwrite it.

The stun has a generation token. The host gives one claimant within 3 m a separate hand token, hides the ground view and allows up to 45 seconds for a decision. A local native rabbit presentation runs `PickupWildlifeItem` and the game's own hand animations. Its network hook is scoped out of the regular update and timeout path. On a choice, the client cleans up via the native release callback, retires the hand model and sends the authenticated decision. Release, timeout, disconnection and scene departure resume the saved animal at its ground position on the next wildlife update. Kill debits the animal and updates its spawn region on disk before the server replies. Whole dead pickup uses the same durable debit on ground stock.

The recipient consumes a matching grant before instantiating the game's harvestable, unstacked rabbit gear in inventory. The game and Reborn then own inventory harvesting, gear serialization, dropping and pickup. A failed host checkpoint restores the live rabbit or dead stock. A disconnect after a successful disk debit but before local inventory settlement can lose the item. There is no durable redelivery.

After a whole pickup or an in-hand kill is submitted, the client retains the action until the host grants or denies it. The ten-second hand timeout and a snapshot of the same scene can clear the presentation while the reply is in transit. A matching denial still displays a notice if the host has already announced the rabbit's escape. Each outstanding action belongs to its original player, connection, peer and scene session. At eight outstanding settlements the client asks the player to wait before starting another rabbit pickup or claim. A reply frees a slot.

## Native panel binding

The inspected RebornV1 IL shows that the stock stun prefix writes zero HP, the regular animal hook disables wildlife interaction, and Minimalizer disables BodyHarvest after Awake. Native CanEnable can refuse panel entry even with normal player controls, and immediate and cached overlay state can differ. The shipped CanEnable wrapper calls the native IL2CPP implementation. Its internal rejection predicate is unavailable through the wrapper.

Each ground view has a Gear-layer collider and a game SimpleInteraction. The stock ray-hit postfix recognizes the interaction collider. For rabbits it can also resolve an unclaimed, upward-facing surface hit within 14 cm of the box. This uses the same native interaction dispatch, checks line of sight to the rabbit, and yields to existing gear, an active interaction, weapon aim and UI. The mapped interaction rechecks camera aim and player range. For large bodies it creates a temporary instance of an authored ground corpse prefab, refreshes the game's references and initializes resources before applying the species metadata and host quantities. It uses CORPSE_Deer as the ground hierarchy when the species has only a wildlife or carryable template. The selected instance is excluded from native body registration. The code calls the real CanEnable, Enable and row getters. A refusal or stock mismatch closes the attempt and reports Shift+G. Independent callbacks for vanilla transfers, tool wear, quartering and time passage stay fenced to the managed selection.

## Native panel limits

- The panel presents meat by weight and hide/guts by count. Four wire units equal exactly 1 kg. A weight that does not equal an integer multiple of 0.25 kg, an empty request, or a request exceeding stock must be corrected before starting. The server independently validates the quantities.
- The panel's vanilla estimates reflect game harvesting rules. Test 3.3 uses the host timer below. World time runs normally. Quartering, accelerated time, harvesting timelines, skill XP, fat, arrow recovery, bonus drops and partial vanilla payouts are disabled for the managed selection. Freezing and decay are outside the shared stock model.
- The client keeps the exact tool chosen in the panel, including an optional tool used for meat. The bitmap route keeps the blade it chose at the start. Dropping the tool before `finish` cancels the job. After `finish`, a matching `grant` charges the same live tool even on the ground or after selecting another tool. The client consumes the grant before applying wear. A replay has no effect. Denial and pre-finish cancellation give no items and cost no condition or calories.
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

The focused rabbit regressions exercise the production packet handlers with inventory and hand doubles. After building, run these commands from `Carcass/` to check the current client and built server. The focused checks return exit code 42 on behavioral failures and 0 on success.

```sh
python test.py --rabbit-settlements .
python test.py --rabbit32 .
python test.py --meat .
```

## Test matrix

### Rabbit interaction regression (TLD 2.61)

The rabbit interaction tests use a synthetic version 1 `WILDLIFE_Rabbit` save row with stock `[4,1,1,0,0]`. The fixtures exercise empty `m_BodyHarvest` caches with an authored component present and native hit dispatch before the next Update. The cause of the known intermittent second-click issue in Unity remains unconfirmed.

The 2.61 wrappers expose the inventory selection, harvest action, gear cache and four-argument body panel entry. The stock Minimalizer disables BodyHarvest in its Awake postfix. The existing scoped exemption covers rabbit gear. The stock inventory-use postfix handles presents, and the gear manual-start crafting hook reads `m_Harvest` for blueprint overrides. No stock patch targets `Panel_Inventory.OnHarvest` or `Panel_BodyHarvest` in the inspected client. The client now refreshes and binds the returned inventory instance and observes the inventory action and panel entry. Native inventory retains control of harvesting. The wrappers do not reveal its native implementation.

The focused checks include host replay of the synthetic pose and stock, a camera ray 10 cm outside the physical box, competing targets and cover, missing caches, a returned prefab, late pickup, and a mixed ground grant of 0.25 kg of rabbit meat, one pelt and one gut. The test drives native inventory selection and panel callbacks through doubles. Actual game layers, component layout, input dispatch, panel entry and drop/re-pick serialization require in-game playtesting.

During playtesting, filter the client log by the affected rabbit GUID and `Carcass rabbit/`. Follow `receive`, `view`, `aim`, `find` and `interact`. Pickup adds `preflight`, `request`, `carried`, `inventory` and `inventory-ready`. Match the gear instance number to `inventory-action` and `inventory-panel`. A bitmap open records `ground` with its cause or stock. Aim and ray selection log transitions. Each stage has its own limit of 16 records per client process.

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
| Partial harvest and competing menus | Two clients, native rows, bitmap fallback, one lease, tool identity, wear, cancellation and atomic partial debit | Choose 0.25 kg, then 1.25 kg and hide with a blade. Have the other player reserve the same body. Compare both balances and tool condition. |
| Lifecycle, saves and other species | 17 variants, 7 resource groups, rebind to vanilla inventory, dropped/destroyed tool, failed send, scene/player replacement, exhausted bodies, Infinity and legacy saves | Interrupt with a popup, movement, scene change or disconnect. Check walking, camera, chat, stone use, ptarmigan down, cougar claws and single-player harvesting. |

**In-game risks.** Physics selection layers, rabbit mesh pose, first-person animations and native release cleanup, gear drop/restore serialization, corpse prefab composition, native panel entry and overlay timing depend on the running game. Tests use substitutes at the Unity/IL2CPP boundary. The native method bodies and asset bundles are absent here. Optional species may need the bitmap fallback if their metadata or geometry differs. A shooter already aiming at an unrelated target should retain the game's normal input behavior.

For failures, record scene, species, ownership, action, quantities and tool. The first 80 `Carcass input` transition samples include frame, body/action, mode, controller, inspect, chat and overlay state. Look for `rabbit/claim`, `rabbit/held`, `rabbit/kill`, `rabbit/carried`, `native/interact`, `native/check`, `native/bound` or `native/unavailable` in the matching host and client logs. The native check records the actual target, initialization, condition, resources, host stock and CanEnable result.
