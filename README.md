# Pokémon Yellow MR

Pokémon Yellow in mixed reality:
- **The real game in a window.** It opens out of a Game Boy cartridge floating in your room.
- **A live diorama of the current map** on your table or floor, rebuilt as you walk between areas.
- **A battle arena.** The map gives way to a stadium during fights.
- **A Pikachu companion** that mirrors your in-game Pikachu.

The game itself is unmodified. It runs in an embedded emulator (SameBoy by default, with Gambatte as an alternative), and the mixed-reality layer only **reads** game memory. The memory bridge is read-only.

## Targets

| Device | Branch | Engine / SDK |
|---|---|---|
| Meta Quest 3 | `main` | Unity 6000.0.84f1, Meta XR SDK, OpenXR |
| XREAL Aura (Android XR) | `aura` | Unity 6000.5.11f1, Unity OpenXR: Android XR, XR Hands, Input System |

The `aura` branch is a port of `main` and lives alongside it. `AURA-PORT-AUDIT.md` and `AURA-PACKAGE-SWAP.md` on that branch document the port.

## Bring your own ROM

This repository contains **no ROM**, and none is provided. You supply your own Pokémon Yellow (US) ROM. The app verifies it with a SHA-1 check before it boots, and refuses anything else.

## Controls

**Quest 3.**
- **Game buttons:** right Touch controller. Thumbstick = D-pad, trigger = A, A button = B, stick click = Start, grip = Select.
- **Window and map:** pinch to grab and move with hand tracking, or use the controller laser from a distance. Poke or pinch the MENU and MAP buttons on the window frame.
- **Pause menu:** hold an open palm facing you.

**XREAL Aura.**
- **Game buttons:** a Bluetooth gamepad paired with the puck (tested with an 8BitDo Lite 2 in D-input mode). D-pad = D-pad, right/top face buttons = A, bottom/left = B, Start/Select as labelled. Hold Select + Start to bring the window back in front of you.
- **Puck:** a pointer (yellow line and dot). Click to grab and move the window or map, or to press MENU/MAP. Swipe the trackpad while holding to turn it.
- **Hands:** pinch, grab and poke, plus the open-palm pause menu. Hand tracking needs the hand-tracking permission, which the app asks for on first launch.
- **Travel mode:** turn the Aura's Travel mode off, or content follows your head instead of staying in the room.

## Status

A personal project in active development. Expect rough edges.
