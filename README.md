# SkyCoop Reborn — UX Edition

Experimental multiplayer mod prerelease for **The Long Dark 2.61 on Windows x64 (Steam)**, based on SkyCoop RebornV1. This unofficial fork, `uxerror/SkyCoop`, adds shared wildlife carcasses, harvesting and a server save fix.

## Playtest `ux-v1.0.0-test.3.5`

[Download the Windows installer ZIP](https://github.com/uxerror/SkyCoop/releases/download/ux-v1.0.0-test.3.5/SkyCoop-Windows-uxerror-test3.5.zip) · [Release page](https://github.com/uxerror/SkyCoop/releases/tag/ux-v1.0.0-test.3.5) · [SHA-256 checksums](https://github.com/uxerror/SkyCoop/releases/download/ux-v1.0.0-test.3.5/SHA256SUMS)

1. Close the game. Back up your game saves, server/world saves and existing mod installation separately. Use a new world for this test.
2. If you trust the download, right-click the ZIP, open **Properties > Unblock** (if shown) and apply before extraction.
3. Extract the entire ZIP into a folder, run `Install.cmd` and select `tld.exe` in your Steam installation when prompted. Review the component replacement prompt if upgrading. The installer moves recognized existing components into a `SkyCoop-Backup-*` folder in the game directory.
4. Launch The Long Dark through Steam and select **Multiplayer**. The host and all peers must use the same Test 3.5 build and all five matching DLLs. Play with trusted peers only.

The installer needs internet access to GitHub and NuGet for pinned, checksum-verified dependencies. A copy of `SkyCoop-uxerror-test3.5.zip` beside `Install.ps1` is used locally after SHA-256 verification. It installs MelonLoader 0.7.4 and, if needed, downloads and installs the x64 .NET 6 Desktop Runtime from Microsoft. .NET 6 has reached end of support.

### Manual patch for an existing RebornV1 installation

Download [SkyCoop-uxerror-test3.5.zip](https://github.com/uxerror/SkyCoop/releases/download/ux-v1.0.0-test.3.5/SkyCoop-uxerror-test3.5.zip). With the game closed and backups made, extract the ZIP to a temporary folder. Verify the archive and the five DLLs against the release checksums and included `SHA256SUMS`, respectively. Copy the `Mods/` and `UserLibs/` contents into the game directory, preserving their paths and replacing existing versions of the five DLLs. This requires an existing RebornV1 installation and its dependencies.

## Storm lanterns

Test 3.5 synchronizes held and placed storm lanterns, including visible light and remaining fuel on pickup. Check the light on a wall with a second player before using an existing world.

## Harvest controls

- Aim at a large carcass from within 2.9 m and use the game's ordinary interaction (default **left mouse button / LMB**). Release the opening click, choose quantities and a tool in the native harvest panel, then select **Harvest**. Stay still while harvesting.
- Use **LMB** on a stunned rabbit to pick it up alive, then use the game's kill or release choice. Killing it in hand yields a rabbit carcass in inventory. Use **LMB** on a whole dead rabbit to pick it up directly. Harvest the inventory carcass through the game's own inventory action. Partial dead rabbits open the ground menu, as do whole rabbits when the pickup prefab lacks the required harvest component.
- Aim at dead ground stock and press **Shift+G** for the bitmap fallback, including ptarmigan down and cougar claws. The bitmap menu leaves the camera free.

### Bitmap menu controls

- **↑ / ↓** select a resource. **← / →** decrease/increase the amount in 0.25 kg meat steps or one item. Hold **Shift** for 1 kg meat steps.
- **Home / End** clear the selected row or select all of its remaining resource.
- **Enter** (including numpad Enter) starts harvesting. Hide and claw require a usable knife or hatchet in your inventory. Other parts can be harvested by hand.
- **G** or **Backspace** closes the menu. Moving more than 15 cm cancels work before the completion request. Esc is handled by the game. Closing the menu cannot undo a submitted completion request.

## Known issues and limitations

- If the host clock is unavailable during scene loading, placed lights may stay dark until the next scene refresh. A stale update may leave an unlit model after pickup.
- In long-running worlds, clock rounding can skew fuel use. Above 1,048,576 game hours, pickup of a placed burning lamp can fail. Dropping an unlit lamp may reset a fractional fuel debit.

- Rabbit pickup may require a second click. No fix is available yet in Test 3.5.
- Shared resources remain available for other players until the carcass is depleted. Disconnects or client-side inventory failures after the host saves a harvest or pickup can cause item loss. The shared harvesting system has experimental fixed stock and timing.
- The bitmap interface and some mod notices are in Russian. Windows installation GUI and in-game Unity behavior still need playtesting. Use a disposable test world and keep your backups.

## Source and credits

The separate [Carcass build instructions and test checklist](https://github.com/uxerror/SkyCoop/blob/ux-v1.0.0-test.3.5/Carcass/README.md) describe patching the pinned RebornV1 binaries and building the five-DLL overlay.

Based on the original MIT-licensed [Filigrani/SkyCoop](https://github.com/Filigrani/SkyCoop) project. See the [MIT license](LICENSE). The Long Dark belongs to Hinterland Studio Inc.
