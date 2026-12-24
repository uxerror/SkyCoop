# SkyCoop Reborn — UX Edition

Experimental multiplayer mod prerelease for **The Long Dark 2.61 on Windows x64 (Steam)**, based on SkyCoop RebornV1. This unofficial fork, `uxerror/SkyCoop`, adds shared wildlife carcasses, harvesting and a server save fix.

## Playtest `ux-v1.0.0-test.3.6`

[Download the Windows installer ZIP](https://github.com/uxerror/SkyCoop/releases/download/ux-v1.0.0-test.3.6/SkyCoop-Windows-uxerror-test3.6.zip) · [Release page](https://github.com/uxerror/SkyCoop/releases/tag/ux-v1.0.0-test.3.6) · [SHA-256 checksums](https://github.com/uxerror/SkyCoop/releases/download/ux-v1.0.0-test.3.6/SHA256SUMS)

1. Close the game. Back up your game saves, server/world saves and existing mod installation separately. Use a new world for this test.
2. If you trust the download, right-click the ZIP, open **Properties > Unblock** (if shown) and apply before extraction.
3. Extract the entire ZIP into a folder, run `Install.cmd` and select `tld.exe` in your Steam installation when prompted. Review the component replacement prompt if upgrading. The installer moves recognized existing components into a `SkyCoop-Backup-*` folder in the game directory.
4. Launch The Long Dark through Steam and select **Multiplayer**. The host and all peers must use the same Test 3.6 build and all five matching DLLs. Play with trusted peers only.

The installer needs internet access to GitHub and NuGet for pinned, checksum-verified dependencies. A copy of `SkyCoop-uxerror-test3.6.zip` beside `Install.ps1` is used locally after SHA-256 verification. It installs MelonLoader 0.7.4 and, if needed, downloads and installs the x64 .NET 6 Desktop Runtime from Microsoft. .NET 6 has reached end of support.

### Manual patch for an existing RebornV1 installation

Download [SkyCoop-uxerror-test3.6.zip](https://github.com/uxerror/SkyCoop/releases/download/ux-v1.0.0-test.3.6/SkyCoop-uxerror-test3.6.zip). With the game closed and backups made, extract the ZIP to a temporary folder. Verify the archive and the five DLLs against the release checksums and included `SHA256SUMS`, respectively. Copy the `Mods/` and `UserLibs/` contents into the game directory, preserving their paths and replacing existing versions of the five DLLs. This requires an existing RebornV1 installation and its dependencies.

## Harvest controls

1. **Stone and live rabbit.** After a stone triggers a stun on a network rabbit, aim at the grounded rabbit and use the game's ordinary interaction (default **left mouse button**). The winner of the host claim takes a live rabbit in hand. Use the game's kill or release choice. Kill places one **GEAR_RabbitCarcass** in inventory. Open the inventory carcass to harvest it with the game's own controls. An ignored stun expires after eight real seconds. Release or loss of the holder returns the animal to normal wildlife simulation.
2. **Dead rabbit.** Use normal interaction (default **LMB**) to put a whole rabbit in the backpack. Select the carcass in inventory and use the game's harvest action. A partial rabbit opens the game's body-harvest panel with the remaining stock. A whole rabbit uses the same panel if pickup preflight cannot find a harvestable inventory prefab. A pickup awaiting host settlement stays protected.
3. **Large carcass.** Aim at the grounded body within 2.9 m and use normal interaction. The game's **Panel_BodyHarvest** opens in place. Release the opening click, choose quantities and a tool, then select **Harvest**. One meat unit is 0.25 kg. Hide requires a usable knife or hatchet. Stay within 15 cm of the starting position. A successful host grant charges the selected tool once and updates the shared stock. Use the native Back/Cancel action or Backspace to close.
4. **Down and claws.** The panel's hide row shows ptarmigan down by count. For a cougar, take the hide and reopen the panel to select the claw in that row. A claw requires a usable knife or hatchet. Each confirmation debits the selected part at the host.

## Storm lanterns

Placed lights retry when the clock or model arrives late. Check remaining fuel after pickup.

## Known issues and limitations

- Close drawers and allow time for synchronization before leaving. Pending client changes may be lost.
- Shared resources remain available for other players until the carcass is depleted. Disconnects or client-side inventory failures after the host saves a harvest or pickup can cause item loss. The shared harvesting system has experimental fixed stock and timing.
- Some mod notices are in Russian. Windows installation GUI and in-game Unity behavior still need playtesting. Use a disposable test world and keep your backups.

## Source and credits

The separate [Carcass build instructions and test checklist](https://github.com/uxerror/SkyCoop/blob/ux-v1.0.0-test.3.6/Carcass/README.md) describe patching the pinned RebornV1 binaries and building the five-DLL overlay.

Based on the original MIT-licensed [Filigrani/SkyCoop](https://github.com/Filigrani/SkyCoop) project. See the [MIT license](LICENSE). The Long Dark belongs to Hinterland Studio Inc.
