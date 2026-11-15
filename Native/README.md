# Native code (Phase 2)

## gambatte-libretro (vendored, unmodified)

Accuracy-focused Game Boy / Game Boy Color emulator core, exposed through
the libretro API. Upstream: https://github.com/libretro/gambatte-libretro
(GPL 2; engine upstream https://github.com/sinamas/gambatte).

- Fetched as a shallow clone; no local patches. To refresh:
  `git -C gambatte-libretro pull` (then rebuild + re-verify in-headset).
- No BIOS / boot ROM is used or required. Do not add one.

## Rebuilding libgambatte_libretro.so

Built with the Android NDK bundled with Unity's Android Build Support
(6000.0.84f1), targeting arm64-v8a, API 32:

```
NDK=/Applications/Unity/Hub/Editor/6000.0.84f1/PlaybackEngines/AndroidPlayer/NDK
TC=$NDK/toolchains/llvm/prebuilt/darwin-x86_64/bin
cd gambatte-libretro
make -f Makefile.libretro platform=unix \
  CC=$TC/aarch64-linux-android32-clang \
  CXX=$TC/aarch64-linux-android32-clang++ \
  LD=$TC/aarch64-linux-android32-clang++ \
  LDFLAGS="-Wl,-z,max-page-size=16384" -j8
cp gambatte_libretro.so ../Assets/Plugins/Android/libgambatte_libretro.so
```

Notes:

- The core compiles with `VIDEO_RGB565`: it REQUIRES the frontend to
  accept RGB565 (load fails otherwise). The C# bridge converts to Color32.
- Video arrives as 160x144 with a 256-pixel row stride — rows must be
  stepped by the pitch the core reports, not by 160.
- Audio renders at exactly 32768 Hz stereo int16; the bridge resamples
  to the headset output rate.
- GBC mode is automatic: Yellow's header CGB flag (0x143 = 0x80) puts
  the core in CGB mode with default options.

---

# Native code (Phase 7)

## sameboy (vendored, unmodified)

Most-accurate Game Boy / Game Boy Color core, libretro API. Upstream:
https://github.com/LIJI32/SameBoy (Expat/MIT). Shallow clone, no patches.

- Its open-source boot ROMs are embedded at build time (compiled from
  BootROMs/*.asm by the repo's own makefile with our RGBDS). No external
  BIOS files are used or required. Do not add any.
- Upstream quirk: the libretro makefile never sets BOOTROMS_DIR, so the
  boot ROMs must be built first and the path passed explicitly (below).

Rebuild (Unity NDK r27.2, arm64-v8a, API 32):

```
NDK=/Applications/Unity/Hub/Editor/6000.0.84f1/PlaybackEngines/AndroidPlayer/NDK
TC=$NDK/toolchains/llvm/prebuilt/darwin-x86_64/bin
cd sameboy
make bootroms RGBDS=/Users/farrah/tools/rgbds-1.0.4/
cd libretro
make platform=unix \
  CC=$TC/aarch64-linux-android32-clang \
  CXX=$TC/aarch64-linux-android32-clang++ \
  LD=$TC/aarch64-linux-android32-clang++ \
  LDFLAGS="-Wl,-z,max-page-size=16384" \
  BOOTROMS_DIR=$PWD/../build/bin/BootROMs -j8
cp ../sameboy_libretro.so ../../Assets/Plugins/Android/libsameboy_libretro.so
```

Notes:

- Pixel format is XRGB8888 (uint32 0x00RRGGBB, tightly packed rows).
  The C# bridge converts to Color32.
- Audio renders at the rate the frontend names via
  RETRO_ENVIRONMENT_GET_TARGET_SAMPLE_RATE (we pass the headset rate,
  so no resampling). Stereo int16 batches, same as gambatte.
- Model defaults to Auto Detect: Yellow's header CGB flag selects CGB.
- WRAM layout matches gambatte (32KB, bank N at +N*0x1000), so the
  Phase 3 memory bridge reads identical offsets. No bridge changes.
- mGBA was the designated fallback but was never needed: SameBoy
  built and linked clean on the first real attempt.
