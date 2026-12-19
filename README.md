# SkyCoop Reborn — UX Edition

Experimental multiplayer mod prerelease for **The Long Dark 2.61 on Windows x64 (Steam)**, based on SkyCoop RebornV1. This unofficial fork, `uxerror/SkyCoop`, adds shared wildlife carcasses, harvesting and a server save fix. The in-game harvest UI is currently in Russian.

## Playtest `ux-v1.0.0-test.2.1`

[Download the Windows installer ZIP](https://github.com/uxerror/SkyCoop/releases/download/ux-v1.0.0-test.2.1/SkyCoop-Windows-uxerror-test2.1.zip) · [Release page](https://github.com/uxerror/SkyCoop/releases/tag/ux-v1.0.0-test.2.1)

1. Close the game. Back up your game saves, server/world saves and existing mod installation separately. Use a new world for this test.
2. If you trust the download, right-click the ZIP, open **Properties > Unblock** (if shown) and apply before extraction.
3. Extract the entire ZIP into a folder, run `Install.cmd` and select `tld.exe` in your Steam installation when prompted. Review the component replacement prompt if upgrading. The installer moves recognized existing components into a `SkyCoop-Backup-*` folder in the game directory.
4. Launch The Long Dark through Steam and select **Multiplayer**. The host and all peers must use the same build. Play with trusted peers only.

The installer needs internet access to GitHub and NuGet for pinned, checksum-verified dependencies. A copy of `SkyCoop-uxerror-test2.1.zip` beside `Install.ps1` is used locally after SHA-256 verification. It installs MelonLoader 0.7.4 and, if needed, the x64 .NET 6 Desktop Runtime from Microsoft. .NET 6 has reached end of support.

### Manual patch for an existing RebornV1 installation

Download [SkyCoop-uxerror-test2.1.zip](https://github.com/uxerror/SkyCoop/releases/download/ux-v1.0.0-test.2.1/SkyCoop-uxerror-test2.1.zip). With the game closed and backups made, extract the five DLLs into the game directory, retaining their `Mods/` and `UserLibs/` paths and replacing the two existing SkyCoop DLLs. This requires the existing RebornV1 installation and its dependencies.

## Harvest controls

- Aim at a carcass from within 2.9 m and press **G**. The bitmap menu leaves the camera free. Stay still while harvesting.
- **↑ / ↓** select a resource. **← / →** decrease/increase the amount in 0.25 kg meat steps or one item. Hold **Shift** for 1 kg meat steps.
- **Home / End** clear the selected row or select all of its remaining resource.
- **Enter** (including numpad Enter) starts harvesting. Hide and claw require a usable knife or hatchet in your inventory. Other parts can be harvested by hand.
- **G** or **Backspace** closes the menu. Moving more than 15 cm cancels work before the completion request. Esc is handled by the game. Closing the menu cannot undo a submitted completion request.

Shared resources remain available for other players until the carcass is depleted. This is a test build with potential save and gameplay issues. Windows installation and in-game Unity behavior still need playtesting.

## Source and credits

The separate [Carcass/ build instructions and test checklist](Carcass/README.md) describe patching the pinned RebornV1 binaries and building the five-DLL overlay.

Based on the original MIT-licensed [Filigrani/SkyCoop](https://github.com/Filigrani/SkyCoop) project. See the [MIT license](LICENSE). The Long Dark belongs to Hinterland Studio Inc.
