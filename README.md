# 🚗 Drift Delivery

**A 2-player online drift-and-deliver racing game built in Unity with AI-assisted development.**

▶️ **[Play in your browser](https://kondapallivenkatarao93.github.io/drift-delivery/)** · 🎬 Gameplay video: *coming soon*

> 🛠️ Status: in development

![Gameplay GIF](docs/media/gameplay.gif)

## 🎮 Gameplay
Two players race around a small city to grab parcels and deliver them before each other. Only one parcel is on the map at a time: grab it, drift to the drop-off, and bump your rival to knock the parcel loose and steal it. Chain drifts for combo points.

**Win:** first to 5 deliveries, or the most deliveries when the 3-minute timer ends.

**Modes:**
- **Online 1v1**: private room code or quick match (max 2 players)
- **Solo time trial**: deliver as many parcels as possible before time runs out

## ✨ Features
- Arcade drift physics with WheelColliders, drift steering and combo scoring
- Online multiplayer for 2 players with Photon Fusion 2 (Shared mode), works in the browser
- Networked parcel ownership, bump-to-steal and synced scores
- Delivery markers with a minimap arrow
- Touch controls for mobile plus keyboard / gamepad
- Builds for WebGL (browser) and Android

## 🧰 Tech
| | |
|---|---|
| Engine | Unity 6 (URP) |
| Language | C# |
| Networking | Photon Fusion 2 (Shared mode) |
| Packages | Cinemachine, Input System |
| Platforms | WebGL, Android |
| Architecture | *e.g. CarController, DriftScorer, ParcelManager (networked), DeliveryZone, MatchManager, NetworkBootstrap, RoomUI, MinimapArrow* |

## 🌐 Networking design
- Each player has authority over their own car; movement is synced to the other client.
- The parcel and the scores have a single state authority, so two players can't both "own" the parcel.
- Bump-to-steal: a collision above a speed threshold requests a parcel transfer from the current holder.
- *Add notes on interpolation, lag handling and what you tested.*

## 🤖 AI Dev Log
How this game was built with AI tools: what I did, what the AI did, and how long it took.

| Feature | What I did | What AI did | Tools | Time |
|---|---|---|---|---|
| Project setup | | | | |
| Car controller & drift physics | | | | |
| City, parcels & delivery zones | | | | |
| Solo time-trial mode | | | | |
| Photon setup & rooms | | | | |
| Car sync & interpolation | | | | |
| Parcel ownership & bump-to-steal | | | | |
| Scores, timer & win screen | | | | |
| UI, touch controls & audio | | | | |
| WebGL build & optimisation | | | | |
| **Total** | | | | |

### Workflow
*Describe your flow: how you broke tasks down for the AI, how you reviewed and fixed generated code, and what you changed by hand.*

## 📈 Challenges solved
- *e.g. Made drifting feel good with … (friction curves, steering assist)*
- *e.g. Prevented both players grabbing the parcel at once by …*
- *e.g. Kept remote cars smooth on slow connections by …*

## 🚀 Run it locally
1. Clone the repo (with [Git LFS](https://git-lfs.com/) installed).
2. Open the folder in Unity Hub using the Unity version in `ProjectSettings/ProjectVersion.txt`.
3. Add your own Photon Fusion App ID in the Photon settings asset.
4. Open `Assets/Scenes/Main.unity` and press Play. To test multiplayer, run one build and one Editor instance.

## 👤 Author
**Venkata Rao Kondapalli**, Lead Unity / XR Developer
[LinkedIn](https://www.linkedin.com/in/venkata-rao-kondapalli-xr/) · [Portfolio](https://venkataraokondapalli.site/) · [Showreel](https://www.youtube.com/watch?v=7GNfRNjVZsM) · [Stack Tower Rush](https://github.com/kondapallivenkatarao93/stack-tower-rush) · [Sort It!](https://github.com/kondapallivenkatarao93/sort-it-liquid-puzzle)
