# Pokémon Yellow MR: Android XR (XREAL Aura) port audit

Date: 2026-11-29. This is Step 1 of `pokemon-aura-port-session.md`. **Status: STOPPED after the audit because of blockers.** Steps 2–4 were not started, and nothing in the project was changed apart from adding this file.

## Step 0: backup

- `~/Documents/pokemon-yellow-mr-backup-aura-port-2026-11-29.zip`: a full project folder backup, Library/ included.
  - Size: 5.3 GB zipped, 141,686 files, 18.3 GB uncompressed.
  - `unzip -t` reports "No errors detected".
- The project is also under git: `fandomgames/pokemon-yellow-mr`. Local HEAD is `2bc38f8`; five commits are not pushed yet.
- Aura puck seen over USB adb: `(serial redacted)`, `model:Android_XR_Puck`.

## Current stack (Quest)

- Unity 6000.0.84f1.
- Packages: `com.meta.xr.sdk.all` 207.0.0, `com.meta.xr.sdk.core` 207.0.0, `com.unity.xr.openxr` 1.16.1, `com.unity.xr.hands` 1.7.3, `com.unity.xr.management` 4.5.4.
- Not installed: XR Interaction Toolkit, AR Foundation, Android XR package.
- Android OpenXR features enabled:
  - Meta XR Feature (`com.meta.openxr.feature.metaxr`)
  - Meta XR Foveation
  - Meta XR Subsampled Layout
  - Oculus Touch Controller Profile
  - Hand Tracking Subsystem
- The OpenXR feature settings are per build target. Quest and Aura are both Android, so they share them today.

## Meta-specific uses in code

| Where | What | Android XR equivalent |
|---|---|---|
| `MR/MRBootstrap.cs:71,113-136` | `OVRCameraRig`, `OVRManager.trackingOriginType = FloorLevel`, `OVRPassthroughLayer` (added at runtime) | XR Origin plus Camera with TrackedPoseDriver; OpenXR environment blend mode (see-through) |
| `Input/PinchInput.cs:37` | `OVRCameraRig.trackingSpace` (joint poses to world) | XR Origin's camera-offset transform |
| `MR/CartridgeWindow.cs:862` | `OVRCameraRig.centerEyeAnchor` | Main camera transform |
| `MR/PauseMenu.cs:626-710` | `OVRPlugin.systemDisplayFrequency` (RATE row) | Android XR display refresh rate, or hide the row on Aura |
| `Editor/MRSetup.cs` | Adds `OVRCameraRig.prefab`; `OVRProjectConfig` (hand tracking, passthrough); the always-include shader list; `BuildApk` | Needs a separate Aura setup and build entry |

Not used: Meta Interaction SDK, MRUK, OVR anchors, OVRInput, OVRHand, OVRSkeleton.

## How the emulator reaches the screen

- **Cores:** `Assets/Plugins/Android/libsameboy_libretro.so` (the default core) and `libgambatte_libretro.so`. Both are `ELF 64-bit ... ARM aarch64` Android shared objects. They are called via `[DllImport]` in `Emulator/Libretro.cs`.
- **Frames:** the core fills a framebuffer, which goes to `EmulatorRunner.ScreenTexture` (`Texture2D`, `SetPixels32` + `Apply`). `CartridgeWindow` binds that texture to the screen quad.
- **Map mode:** procedural meshes and textures (`MapMode`, `MonVoxel`, `VoxelInflate`), using the custom shaders AtlasVC, VoxelVC, TintTransparent and Text3D.
- **Meta dependency in this path:** none. It is device-neutral Unity.

## Interactions, and what provides them today

| Interaction | Provided by | On Aura |
|---|---|---|
| Hand pinch / poke / grab (window, map, buttons, menu rows) | `XRHandSubsystem` (Unity XR Hands) via `PinchInput` | Should carry over (XR Hands; needs the `HAND_TRACKING` permission). Android XR's system gesture is a palm-facing pinch, which opens Home. |
| Controller trigger grab / laser | `UnityEngine.XR.InputDevices` (generic) | No controllers on Aura |
| **Game buttons (D-pad, A, B, Start, Select)** | `ControllerInput`: right Touch controller stick, trigger, A, B, click and grip | **No source on Aura** (see blocker 2) |
| Screen tap = Start | `PinchInput` tap | Works with hands |
| Palm-up menu gesture | XR Hands joints (`PauseMenu`) | Should work |

## Blockers (stop conditions)

### 1. Editor and package versions

Unity's official XREAL Aura support came with **Unity 6.5**. The announcement says: "Use the Android XR Build Profile in Unity 6.5+". It calls for Unity OpenXR: Android XR **1.3.1+** (`com.unity.xr.androidxr-openxr`), OpenXR Plugin **1.18+** and XR Interaction Toolkit **3.4.0+**.

This project is pinned to **6000.0.84f1 / OpenXR 1.16.1**. Older Android XR package versions supported 6000.0.23f1 and later, but they predate Aura support. Unity's thread does not answer whether older editors can target Aura.

Meeting the requirements means upgrading the editor and OpenXR. That conflicts with "Quest build must stay intact" and with the pinned stack, so it is Farrah's decision. One option is a separate branch or project copy on Unity 6.5.

### 2. Game input

The emulator's buttons come only from the Quest Touch controller. Aura's inputs are hands plus the **puck trackpad**, and Unity maps the trackpad to the **Input System and XR Interaction Toolkit**. This project uses neither: it relies on legacy `InputDevices` and `Input`.

With hands only, the game gets "tap = Start" and nothing else. You can't walk or press A or B. A new input path has to be chosen (puck trackpad, on-screen controls, or a Bluetooth gamepad), and that is a design decision, not glue.

## Additive display notes (flag only, nothing redesigned)

Black renders as transparent on Aura. These would vanish or go see-through:
- the window frame (dark navy) and black screen placeholder,
- the pause card's dark border and the toast's dark panel (0.02/0.02/0.03),
- the stadium's dark-blue stands ring,
- the dark outline voxels on the Pokémon and characters,
- `Custom/DepthOnly` hand occlusion (it writes no colour, so it would be fine).

The Game Boy screen itself is mostly light, so it would stay readable.

## Sources

- Unity blog, "Unity Adds XR Glasses Support for Android": https://unity.com/blog/unity-android-xr-wired-glasses-support
- Unity Discussions, "XREAL AURA support now available in Unity 6.5": https://discussions.unity.com/t/xreal-aura-support-now-available-in-unity-6-5/1723292
- Android Developers, Develop with Unity for Android XR: https://developer.android.com/develop/xr/unity
- Unity docs, Install Android XR (1.1 / 0.4): https://docs.unity3d.com/Packages/com.unity.xr.androidxr-openxr@1.1/manual/installation.html

## Inventory addendum (2026-11-29, Aura copy)

- **Scene** `Assets/Scenes/Main.unity`: a prefab instance of `OVRCameraRig` (`Packages/com.meta.xr.sdk.core/Prefabs/OVRCameraRig.prefab`, guid 126d619c…) including its hand and controller anchor children, an `OVRPassthroughLayer` component (guid 555725d4…), `MRBootstrap`, and a Directional Light.
- **Meta-SDK settings assets** (owned by `com.meta.xr.sdk.core` scripts):
  - `Assets/Oculus/OculusProjectConfig.asset` (OVRProjectConfig)
  - `Assets/Resources/OVRBuildConfig.asset`
  - `Assets/Resources/OculusRuntimeSettings.asset`
  - `Assets/Resources/InputActions.asset` (Meta InputActions RuntimeSettings)
  - `Assets/Resources/ImmersiveDebuggerSettings.asset`
  - `Assets/Resources/DevAgentSettings.asset`
- **Gradle templates:** `pickFirsts` for the duplicate `libopenxr_loader.so` (Meta OVRPlugin + Unity OpenXR). No other Meta entries. There is no custom AndroidManifest.xml.
- **Input settings:** `activeInputHandler: 0` (old Input Manager only). Legacy `UnityEngine.Input.GetKey*` is used in `PauseMenu` (keyboard mirror) and `ControllerInput`. No Input System actions are in use.
- **Android player:** minSdk 32, targetSdk 34, arm64, Vulkan, Built-in render pipeline. No assembly definitions.
- **Not Meta, ports as-is:** `Assets/ThirdParty/UnityGB` (managed fallback emulator) and both libretro `.so` cores.
- **Package swap:** staged in `AURA-PACKAGE-SWAP.md` and `Packages/manifest.aura-staged.json`.
