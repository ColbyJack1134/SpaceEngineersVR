<img width="1280" height="640" alt="Space Engineers VR plugin banner" src="https://github.com/user-attachments/assets/cc85a7b4-460d-445f-afbd-cc008968c509" />

[Trailer 2](https://youtu.be/koYKR48HvFg) • [Trailer 1](https://youtu.be/UGdSjBTu-30) • [Raw Gameplay](https://www.youtube.com/watch?v=4BAt21If5LI)

## Space Engineers VR Plugin

A native-feeling VR experience for Space Engineers.

Features:
- **Interactive cockpits** - every base game and DLC cockpit, with in-game flight sticks. Inspired by [VTOL VR](https://store.steampowered.com/app/667970/VTOL_VR/)
- **Tools and weapons** - two-handed holds and functional reticles
- **VR building** - painting, symmetry and blueprints
- **Third-person and spectator** - hand-controlled camera views
- **Camera, turret and remote-grid views** - picture-in-picture, head-aimed turrets and live camera feeds on LCDs. Inspired by [CameraLCD](https://github.com/austinvaness/CameraLCD)
- **HUD built for VR** - maintaining base game art
- **Multiplayer** - including vanilla servers

Other features:
- Third-person diorama build mode
- Left-handed mode
- Wrist tablet, radial menus and VR keyboard
- [Mod API](guides/MOD-API.md) and [programmable block API](https://github.com/ColbyJack1134/SpaceEngineersVR/blob/main/guides/MECH-SCRIPTS.md) with tracked hands and an example mech arm script
- Optional NVIDIA DLAA and DLSS on Windows RTX GPUs
- Stereo 3D, 6DOF and roomscale (obviously)

Warfare 3 is the latest update supported by this plugin.

## Installation

**Note:** The plugin only runs when SteamVR is running as the game starts. Otherwise, Space Engineers starts normally.

1. Install [Pulsar](https://github.com/SpaceGT/Pulsar)
2. Start SteamVR, then launch Space Engineers with Pulsar's `Interim.exe` (the installer's default). `Legacy.exe` also works.

<img width="688" height="515" alt="image" src="https://github.com/user-attachments/assets/5f0dbdbf-321b-4960-bf84-7325c99f2f36" />

3. Open **Plugins** from the main menu, search for `Space Engineers VR`, enable it and click **Apply**. Click **Yes** to restart.

<img width="1918" height="1079" alt="image" src="https://github.com/user-attachments/assets/b92509c4-ca99-4ba0-afd8-740c407980a7" />
<img width="1919" height="1079" alt="image" src="https://github.com/user-attachments/assets/ed48a74a-7838-4723-b58c-b64b1febf015" />
<img width="1919" height="1079" alt="image" src="https://github.com/user-attachments/assets/06bf98f2-a87e-4cc8-98d9-7fed04cad1dd" />
<img width="1919" height="1079" alt="image" src="https://github.com/user-attachments/assets/df6ee082-cdf9-4c58-9038-162072083209" />


Set **Model Quality** to **High** to avoid artifacts with your in-game hand model.

To install from a GitHub release or the optional flatscreen multiplayer companion, see [Installing manually from a release](guides/MANUAL-INSTALL.md).

### Native Linux

Use Pulsar's `Interim.dll` and install your distribution's `libgdiplus` package. Has been tested in [Issue #16](https://github.com/ColbyJack1134/SpaceEngineersVR/issues/16).

## Controls

[Controls guide](guides/CONTROLS.md) and [Steam Frame controls guide](guides/CONTROLS-FRAME.md). Also available in game.

Controls guides made for Quest 3 and Steam Frame. Touch controllers (All quests and Rift S) and Steam Frame controllers are fully supported.

Other bindings provided but untested:
- Index Controllers
- HTC Vive (pro, cosmos, focus)
- PICO controllers
- WMR controllers
- HP Reverb G2
- Legacy Knuckles

## Mod Support

Some mods may already work with no support required.

Supported:
- Interactive LCDs with [Arthur's Lcd Mod](https://steamcommunity.com/workshop/filedetails/?id=3730092649) and [TouchScreenAPI](https://steamcommunity.com/workshop/filedetails/?id=2668820525)
- [Terrain Tool](https://steamcommunity.com/sharedfiles/filedetails/?id=2820001381) and [Concrete Tool](https://steamcommunity.com/sharedfiles/filedetails/?id=396679430)
- [Improvised Experimentation](https://steamcommunity.com/workshop/filedetails/?id=2891367014) (formerly improvised engineering)
  - Grip plus trigger on a grid to hold it. With trigger held, rotate with the sticks, B to throw. Release trigger only to use the sticks to move around like normal.
- [WeaponCore](https://steamcommunity.com/workshop/filedetails/?id=3154371364) and [Defense Shields](https://steamcommunity.com/workshop/filedetails/?id=3154379105)
  - [Controls guide](guides/CONTROLS.md) and guide in game with mod enabled show the relevant controls.
- [Paint Gun](https://steamcommunity.com/sharedfiles/filedetails/?id=500818376)
- [Build Info](https://steamcommunity.com/sharedfiles/filedetails/?id=514062285)
- [Build Vision 3.0](https://steamcommunity.com/workshop/filedetails/?id=1697184408)

If you want to see specific mods, feel free to reach out! Mod developers can add VR support with the [Mod API](guides/MOD-API.md).

### Recommended Mods

Mods that I think improve the VR experience:
- [HD LCD Displays](https://steamcommunity.com/sharedfiles/filedetails/?id=3735691793)
- [Screen Gunk Be Gone!](https://steamcommunity.com/sharedfiles/filedetails/?id=1289657379)

## Issues

For bugs or feature requests, open an [issue](https://github.com/ColbyJack1134/SpaceEngineersVR/issues) on GitHub. For bugs, attach the latest `SpaceEngineers_<timestamp>.log` and `SpaceEngineersVR_<timestamp>.log` from the session when it happened. Find them in:

- Windows: `%APPDATA%\SpaceEngineers`
- Native Linux: `~/.config/SpaceEngineers/`

## Credit

Based on [SpaceEngineersVR](https://github.com/Math0424/SpaceEngineersVR) by Math0424 and contributors, licensed under GPL-2.0.

DLSS integration adapted from [SE-DLSS](https://github.com/PhoenixTheSage/SE-DLSS) by PhoenixTheSage, licensed under MIT.
