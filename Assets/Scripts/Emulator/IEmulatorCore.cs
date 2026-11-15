using System;

namespace PokemonYellowMR.Emulator
{
    /// <summary>
    /// Game Boy buttons. Shared vocabulary between the shell and any core.
    /// </summary>
    public enum GBButton { Up, Down, Left, Right, A, B, Start, Select }

    /// <summary>
    /// NARROW INTERFACE between the MR shell and the emulator core.
    /// The shell talks ONLY through this. Phase 2 swaps UnityGB for
    /// gambatte behind this same interface without touching the shell.
    ///
    /// Frames out: StepFrame() advances exactly one emulated frame; after it
    /// returns, Framebuffer holds the new pixels (if the frame produced one).
    /// Buttons in: SetButton(). Memory readable: ReadMemory(). Save/load:
    /// GetSaveData() pulls SRAM on demand; LoadRom() pushes the initial SRAM.
    /// </summary>
    public interface IEmulatorCore
    {
        int ScreenWidth { get; }
        int ScreenHeight { get; }
        bool IsRunning { get; }

        /// <summary>
        /// Display-ready pixels, row-major, index 0 = BOTTOM-left texel
        /// (ready for Texture2D.LoadRawTextureData with no further flipping).
        /// Length is always ScreenWidth * ScreenHeight.
        /// </summary>
        UnityEngine.Color32[] Framebuffer { get; }

        /// <summary>Set when StepFrame() produced a fresh framebuffer.</summary>
        bool FrameReady { get; }

        /// <summary>Boot the given ROM bytes. initialSave may be null (= new game).</summary>
        void LoadRom(byte[] rom, byte[] initialSave);

        /// <summary>Advance exactly one emulated frame (~1/59.7s). Shell paces the calls.</summary>
        void StepFrame();

        void SetButton(GBButton button, bool pressed);

        /// <summary>Pull a copy of cartridge SRAM right now (null when none).</summary>
        byte[] GetSaveData();

        /// <summary>Read one byte of emulated memory (Phase 3 bridge; may throw NotSupportedException).</summary>
        byte ReadMemory(ushort address);

        /// <summary>0..1 output volume.</summary>
        float Volume { get; set; }
    }
}
