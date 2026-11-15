using System;
using System.Runtime.InteropServices;
using AOT;
using UnityEngine;

namespace PokemonYellowMR.Emulator
{
    /// <summary>
    /// Phase 2 core: gambatte (libretro, GPL 2, vendored under Native/)
    /// behind IEmulatorCore. Full GBC color (RGB565 frames converted to
    /// the same Color32 framebuffer the shell already consumes) and real
    /// Game Boy audio incl. Pikachu's digitized voice. No BIOS needed.
    ///
    /// IEmulatorCore needed NO changes for the swap: Framebuffer already
    /// carries color, and audio flows through the attached GambatteAudio
    /// exactly like UnityGBAudio. Shell untouched.
    ///
    /// Native callbacks arrive on the calling thread (main thread: the
    /// runner calls StepFrame from Update), so the framebuffer needs no
    /// locking. Audio crosses to the audio thread via GambatteAudio's
    /// locked queue, same pattern as Phase 1.
    /// </summary>
    public class GambatteAdapter : IEmulatorCore
    {
        const double ExpectedFps = 4194304.0 / 70224.0; // ~59.7275

        // Single live core: native callbacks dispatch through here.
        // Delegates are static readonly so the GC can never collect them
        // while native code holds the function pointers (IL2CPP-safe).
        static GambatteAdapter s_active;
        static readonly Libretro.EnvironmentCb s_envCb = OnEnvironment;
        static readonly Libretro.VideoRefreshCb s_videoCb = OnVideoRefresh;
        static readonly Libretro.AudioBatchCb s_audioCb = OnAudioBatch;
        static readonly Libretro.InputPollCb s_pollCb = OnInputPoll;
        static readonly Libretro.InputStateCb s_inputCb = OnInputState;

        readonly bool[] _buttons = new bool[8];
        readonly Color32[] _fb = new Color32[Libretro.ScreenWidth * Libretro.ScreenHeight];
        // Worst-case row stride from the core is 256 px; rows are copied
        // whole (stride) and the visible 160 px converted per row.
        readonly short[] _rowScratch = new short[256 * Libretro.ScreenHeight];

        bool _frameReady;
        bool _running;
        double _sampleRate;
        float _volume = 1f;
        GambatteAudio _audioOut;

        public int ScreenWidth => Libretro.ScreenWidth;
        public int ScreenHeight => Libretro.ScreenHeight;
        public bool IsRunning => _running;
        public Color32[] Framebuffer => _fb;
        public bool FrameReady => _frameReady;

        /// <summary>Core render rate from av_info (32768 Hz). Set by LoadRom.</summary>
        public double AudioSampleRate => _sampleRate;

        public float Volume
        {
            get => _volume;
            set => _volume = Mathf.Clamp01(value);
        }

        public void AttachAudio(GambatteAudio audioOut)
        {
            _audioOut = audioOut;
        }

        /// <summary>Phase 6 ROM switching: unloads the game from the native core.</summary>
        public void UnloadRom()
        {
            if (!_running)
                return;
            _running = false;
            if (s_active == this)
                s_active = null;
            try
            {
                Libretro.retro_unload_game();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[GambatteAdapter] unload failed: " + e.Message);
            }
        }

        public void LoadRom(byte[] rom, byte[] initialSave)
        {
            if (rom == null || rom.Length == 0)
                throw new ArgumentException("empty ROM");

            s_active = this;
            Libretro.retro_set_environment(s_envCb);
            Libretro.retro_set_video_refresh(s_videoCb);
            Libretro.retro_set_audio_sample_batch(s_audioCb);
            Libretro.retro_set_input_poll(s_pollCb);
            Libretro.retro_set_input_state(s_inputCb);
            Libretro.retro_init();

            var handle = GCHandle.Alloc(rom, GCHandleType.Pinned);
            try
            {
                var game = new Libretro.GameInfo
                {
                    path = IntPtr.Zero,
                    data = handle.AddrOfPinnedObject(),
                    size = new UIntPtr((uint)rom.Length),
                    meta = IntPtr.Zero
                };
                if (!Libretro.retro_load_game(ref game))
                    throw new InvalidOperationException("gambatte refused the ROM");
            }
            finally
            {
                handle.Free();
            }

            Libretro.SystemAvInfo av;
            Libretro.retro_get_system_av_info(out av);
            if (av.geometry.base_width != Libretro.ScreenWidth ||
                av.geometry.base_height != Libretro.ScreenHeight)
            {
                throw new InvalidOperationException(
                    $"unexpected geometry {av.geometry.base_width}x{av.geometry.base_height}");
            }
            _sampleRate = av.timing.sample_rate;

            if (initialSave != null && initialSave.Length > 0)
                PushSaveRam(initialSave);

            _running = true;
            Debug.Log($"[GambatteAdapter] ROM booted ({rom.Length} bytes), " +
                      $"save {(initialSave != null ? initialSave.Length + " bytes" : "none")}, " +
                      $"audio {_sampleRate}Hz, fps {av.timing.fps:F4} " +
                      $"(runner paces {ExpectedFps:F4}).");
        }

        public void StepFrame()
        {
            if (!_running)
                return;
            _frameReady = false;
            Libretro.retro_run();
        }

        public void SetButton(GBButton button, bool pressed)
        {
            _buttons[(int)button] = pressed;
        }

        public byte[] GetSaveData()
        {
            if (!_running)
                return null;
            IntPtr ptr = Libretro.retro_get_memory_data(Libretro.MemorySaveRam);
            ulong size = Libretro.retro_get_memory_size(Libretro.MemorySaveRam).ToUInt64();
            if (ptr == IntPtr.Zero || size == 0)
                return null;
            var data = new byte[size];
            Marshal.Copy(ptr, data, 0, (int)size);
            return data;
        }

        void PushSaveRam(byte[] save)
        {
            IntPtr ptr = Libretro.retro_get_memory_data(Libretro.MemorySaveRam);
            ulong size = Libretro.retro_get_memory_size(Libretro.MemorySaveRam).ToUInt64();
            if (ptr == IntPtr.Zero || size == 0)
            {
                Debug.LogWarning("[GambatteAdapter] core exposes no save RAM; starting new game.");
                return;
            }
            // Raw SRAM, same bytes as UnityGB's .sav: copy in as-is.
            int n = Math.Min(save.Length, (int)size);
            Marshal.Copy(save, 0, ptr, n);
            if (n != save.Length)
                Debug.LogWarning($"[GambatteAdapter] save truncated ({save.Length} -> {n}).");
        }

        /// <summary>
        /// Read-only WRAM byte (0xC000-0xDFFF; echo RAM 0xE000-0xFDFF mirrors
        /// 0xC000-0xDDFF). The core exposes 32KB of contiguous CGB work RAM.
        /// Phase 3's memory bridge builds on this; the MR layer never writes.
        /// </summary>
        public byte ReadMemory(ushort address)
        {
            if (!_running)
                throw new InvalidOperationException("core not running");
            int offset;
            if (address >= 0xE000 && address <= 0xFDFF)
                offset = address - 0xE000; // echo of 0xC000-0xDDFF
            else if (address >= 0xC000 && address <= 0xDFFF)
                offset = address - 0xC000;
            else
                throw new NotSupportedException(
                    $"Phase 2 maps WRAM only (0xC000-0xDFFF), got 0x{address:X4}");
            IntPtr ptr = Libretro.retro_get_memory_data(Libretro.MemorySystemRam);
            ulong size = Libretro.retro_get_memory_size(Libretro.MemorySystemRam).ToUInt64();
            if (ptr == IntPtr.Zero || (ulong)offset >= size)
                throw new NotSupportedException("system RAM unavailable");
            return Marshal.ReadByte(ptr, offset);
        }

        // ---------- native callbacks (main thread, during retro_run) ----------

        [MonoPInvokeCallback(typeof(Libretro.EnvironmentCb))]
        static bool OnEnvironment(uint cmd, IntPtr data)
        {
            if (cmd == Libretro.EnvSetPixelFormat)
            {
                // Our build REQUIRES RGB565; anything else fails the load.
                int fmt = data != IntPtr.Zero ? Marshal.ReadInt32(data) : -1;
                return fmt == Libretro.PixelFormatRGB565;
            }
            // Minimal frontend: unanswered queries return false. The core
            // runs on defaults (CGB auto-detect from the ROM header, no
            // BIOS, blipper audio at 32768 Hz).
            return false;
        }

        [MonoPInvokeCallback(typeof(Libretro.VideoRefreshCb))]
        static void OnVideoRefresh(IntPtr data, uint width, uint height, UIntPtr pitch)
        {
            var self = s_active;
            if (self == null)
                return;
            if (data == IntPtr.Zero || width != Libretro.ScreenWidth || height != Libretro.ScreenHeight)
            {
                // Dupe frame (or unexpected geometry): keep the last pixels.
                self._frameReady = false;
                return;
            }
            int stridePx = Math.Max(Libretro.ScreenWidth, (int)pitch.ToUInt64() / 2);
            int rows = Math.Min((int)height, Libretro.ScreenHeight);
            if (stridePx * rows > self._rowScratch.Length)
            {
                self._frameReady = false;
                return;
            }
            Marshal.Copy(data, self._rowScratch, 0, stridePx * rows);
            // RGB565 -> Color32, flipping top-row-first to bottom-row-first.
            for (int y = 0; y < rows; y++)
            {
                int src = y * stridePx;
                int dst = (Libretro.ScreenHeight - 1 - y) * Libretro.ScreenWidth;
                for (int x = 0; x < Libretro.ScreenWidth; x++)
                {
                    ushort c = unchecked((ushort)self._rowScratch[src + x]);
                    int r = (c >> 11) & 31;
                    int g = (c >> 5) & 63;
                    int b = c & 31;
                    self._fb[dst + x] = new Color32(
                        (byte)((r << 3) | (r >> 2)),
                        (byte)((g << 2) | (g >> 4)),
                        (byte)((b << 3) | (b >> 2)),
                        255);
                }
            }
            self._frameReady = true;
        }

        [MonoPInvokeCallback(typeof(Libretro.AudioBatchCb))]
        static UIntPtr OnAudioBatch(IntPtr data, UIntPtr frames)
        {
            var self = s_active;
            int n = (int)frames.ToUInt64();
            if (self != null && self._audioOut != null && data != IntPtr.Zero && n > 0)
                self._audioOut.EnqueueNative(data, n);
            return frames; // fully consumed, even with no sink attached
        }

        [MonoPInvokeCallback(typeof(Libretro.InputPollCb))]
        static void OnInputPoll()
        {
            // Buttons arrive via SetButton; nothing to poll.
        }

        [MonoPInvokeCallback(typeof(Libretro.InputStateCb))]
        static short OnInputState(uint port, uint device, uint index, uint id)
        {
            var self = s_active;
            if (self == null || port != 0 || device != Libretro.DeviceJoypad)
                return 0;
            // Retropad id -> GB button. Turbo/palette ids read 0 (unmapped).
            switch (id)
            {
                case Libretro.JoypadA: return self._buttons[(int)GBButton.A] ? (short)1 : (short)0;
                case Libretro.JoypadB: return self._buttons[(int)GBButton.B] ? (short)1 : (short)0;
                case Libretro.JoypadSelect: return self._buttons[(int)GBButton.Select] ? (short)1 : (short)0;
                case Libretro.JoypadStart: return self._buttons[(int)GBButton.Start] ? (short)1 : (short)0;
                case Libretro.JoypadUp: return self._buttons[(int)GBButton.Up] ? (short)1 : (short)0;
                case Libretro.JoypadDown: return self._buttons[(int)GBButton.Down] ? (short)1 : (short)0;
                case Libretro.JoypadLeft: return self._buttons[(int)GBButton.Left] ? (short)1 : (short)0;
                case Libretro.JoypadRight: return self._buttons[(int)GBButton.Right] ? (short)1 : (short)0;
                default: return 0;
            }
        }
    }
}
