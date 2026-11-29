# Aura copy: staged package swap (Unity 6000.5.11f1)

Project: `~/Documents/pokemon-yellow-mr-aura` (git worktree, branch `aura`). The Quest project at `~/Documents/pokemon-yellow-mr` (branch `main`, Unity 6000.0.84f1) is not touched by anything here.

**Rule: never open this copy in 6000.0.84f1.** Open it in **6000.5.11f1** only.

Everything below is staged, not applied. `Packages/manifest.json` is still the Quest manifest. The new one is `Packages/manifest.aura-staged.json`.

## Package changes (versions verified 2026-11-29 from each package's own changelog)

| Package | Quest (now) | Aura (staged) | Source |
|---|---|---|---|
| com.meta.xr.sdk.all | 207.0.0 | **removed** | Meta, Quest only |
| com.meta.xr.sdk.core | 207.0.0 | **removed** | Meta, Quest only |
| com.unity.xr.androidxr-openxr | — | **1.5.1** (2026-10-27) | https://docs.unity3d.com/Packages/com.unity.xr.androidxr-openxr@1.5/changelog/CHANGELOG.html |
| com.unity.xr.openxr | 1.16.1 | **1.19.0** (2026-10-16) | https://docs.unity3d.com/Packages/com.unity.xr.openxr@1.19/changelog/CHANGELOG.html |
| com.unity.xr.arfoundation | — | **6.7.1** (2026-10-27) | https://docs.unity3d.com/Packages/com.unity.xr.arfoundation@6.7/changelog/CHANGELOG.html |
| com.unity.xr.hands | 1.7.3 | **1.10.0** (2026-10-16) | https://docs.unity3d.com/Packages/com.unity.xr.hands@1.10/changelog/CHANGELOG.html |
| com.unity.xr.interaction.toolkit | — | **3.7.0** (2026-10-16) | https://docs.unity3d.com/Packages/com.unity.xr.interaction.toolkit@3.7/changelog/CHANGELOG.html |
| com.unity.inputsystem | — | **1.20.1** (2026-10-05) | https://docs.unity3d.com/Packages/com.unity.inputsystem@1.20/changelog/CHANGELOG.html |
| com.unity.xr.management | 4.5.4 | **4.7.0** (2026-07-02) | https://docs.unity3d.com/Packages/com.unity.xr.management@4.7/changelog/CHANGELOG.html |

How these meet the requirements given:
- All are on Unity's 6000.5 released-packages list: https://docs.unity.com/en-us/engine/6000.5/manual/packages-list/packages-all/pack-safe
- Android XR 1.5.1 ≥ 1.3.1. It also includes the 1.4.1 fix for the `android.software.xr.api.spatial` uses-feature capitalisation.
- OpenXR 1.19.0 ≥ 1.18.
- XR Interaction Toolkit 3.7.0 ≥ 3.4.
- Input System 1.20.1.
- Android XR 1.5.1 itself requires AR Foundation ≥ 6.7.1 and OpenXR ≥ 1.19.0.

All `com.unity.modules.*` entries are unchanged.

## Mechanical swap, in order, once 6000.5.11f1 is installed

The Meta packages are what the camera-rig and passthrough code compile against. Removing them breaks that code, so the code edits in step 3 must go in **before** the first open. Otherwise Unity opens the project in Safe Mode.

1. **Packages:** `cp Packages/manifest.aura-staged.json Packages/manifest.json`, then delete `Packages/packages-lock.json` so it re-resolves.
2. **Remove Meta-SDK assets** (all owned by `com.meta.xr.sdk.core`):
   - `Assets/Oculus/OculusProjectConfig.asset`
   - `Assets/Resources/OVRBuildConfig.asset`
   - `Assets/Resources/OculusRuntimeSettings.asset`
   - `Assets/Resources/InputActions.asset`
   - `Assets/Resources/ImmersiveDebuggerSettings.asset`
   - `Assets/Resources/DevAgentSettings.asset`
3. **Code: replace the Meta glue** (Aura branch only; full list in AURA-PORT-AUDIT.md):
   - `MRBootstrap.cs:71,113-136`: `OVRCameraRig` / `OVRManager` / `OVRPassthroughLayer` → XR Origin (camera + TrackedPoseDriver, floor origin), plus see-through via the OpenXR environment blend mode (Additive on Aura).
   - `PinchInput.cs:37` `OVRCameraRig.trackingSpace` → the XR Origin camera-offset transform.
   - `CartridgeWindow.cs:862` `centerEyeAnchor` → the main camera.
   - `PauseMenu.cs:626-710` `OVRPlugin.systemDisplayFrequency` → hide the RATE row on Aura.
   - `Editor/MRSetup.cs`: replace the OVR rig prefab and `OVRProjectConfig` with XR Origin setup; add an Aura `BuildApk` entry.
   - **New input:** a Bluetooth gamepad (Input System `Gamepad`) and the Aura puck trackpad (Input System / XRI mapping) feed `GBButton`. The existing hand pinch, grab and poke paths stay.
4. **Scene:** `Assets/Scenes/Main.unity` holds a prefab instance of `OVRCameraRig` (guid 126d619c…) and an `OVRPassthroughLayer` component (guid 555725d4…). Both will be missing once Meta is removed. Rebuild the scene through the updated `MRSetup` rather than editing YAML by hand.
5. **First open, batchmode, 6000.5.11f1:** let it upgrade and import, then confirm 0 compile errors (gate 1).
6. **XR Plug-in Management → Android → OpenXR:**
   - Enable the Android XR feature group (verify the exact feature names in the 6.5 editor).
   - Enable the Hand Tracking Subsystem and Hand Interaction Profile.
   - Choose the puck's interaction profile as named in the editor (unconfirmed name).
   - Set the environment blend mode to Additive / see-through.
7. **Player settings:**
   - Active Input Handling: **Both** (today it is `0` = old Input Manager). Legacy `Input.GetKey` is still used in `PauseMenu`, and the Input System is needed for the gamepad and puck.
   - Keep Vulkan and arm64.
   - minSdk 32 / targetSdk 34 is already above Android XR's API 26 floor for 6.5+.
8. **Build profile:** use Unity 6.5's **Android XR** build profile for the Aura build.
9. **Gradle templates:** `mainTemplate.gradle` and `launcherTemplate.gradle` carry a `pickFirsts` for the duplicate `libopenxr_loader.so` (Meta OVRPlugin and Unity OpenXR). It's harmless once Meta is gone and can stay.

## Open risks to verify in the 6.5 editor (not guesses)

- **Render pipeline:** this project uses the Built-in pipeline with custom unlit shaders. Android's Unity docs *recommend* URP + Vulkan. Built-in support on Android XR is unconfirmed.
- **Puck interaction profile:** its exact name and bindings are unconfirmed.
- **Hand tracking:** XR Hands needs `android.permission.HAND_TRACKING`. A palm-facing pinch is Android XR's system gesture (it opens Home), which collides with the palm-up pause gesture.
