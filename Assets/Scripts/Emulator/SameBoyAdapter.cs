using System;
using System.Runtime.InteropServices;
using AOT;
using UnityEngine;

namespace PokemonYellowMR.Emulator
{
    /// <summary>
    /// Phase 7 core: SameBoy (libretro, Expat, vendored under Native/)
    /// behind IEmulatorCore — the interface did not change. XRGB8888
    /// frames converted to the same Color32 framebuffer; audio rendered
    /// by the core at the headset rate (no resampling). CGB mode is
    /// automatic (model defaults to Auto Detect; Yellow's header flag
    /// selects CGB). The core runs its embedded open-source boot ROM, so
    /// the first second shows the boot screen, like real hardware.
    /// WRAM layout matches gambatte exactly (32KB, bank N at +N*0x1000),
    /// so the Phase 3 memory bridge reads identical offsets.
    /// </summary>
    public class SameBoyAdapter : IEmulatorCore
    {
        static SameBoyAdapter s_active;
        static readonly Libretro.EnvironmentCb s_envCb = OnEnvironment;
        static readonly Libretro.VideoRefreshCb s_videoCb = OnVideoRefresh;
        static readonly Libretro.AudioBatchCb s_audioCb = OnAudioBatch;
        static readonly Libretro.InputPollCb s_pollCb = OnInputPoll;
        static readonly Libretro.InputStateCb s_inputCb = OnInputState;
        static int s_targetSampleRate = 48000;

        readonly bool[] _buttons = new bool[8];
        readonly Color32[] _fb = new Color32[Libretro.ScreenWidth * Libretro.ScreenHeight];
        readonly int[] _rowScratch = new int[Libretro.ScreenWidth * Libretro.ScreenHeight];

        bool _frameReady;
        bool _running;
        double _sampleRate;
        float _volume = 1f;
        SameBoyAudio _audioOut;

        public int ScreenWidth => Libretro.ScreenWidth;
        public int ScreenHeight => Libretro.ScreenHeight;
        public bool IsRunning => _running;
        public Color32[] Framebuffer => _fb;
        public bool FrameReady => _frameReady;

        public double AudioSampleRate => _sampleRate;

        public float Volume
        {
            get => _volume;
            set => _volume = Mathf.Clamp01(value);
        }

        public void AttachAudio(SameBoyAudio audioOut)
        {
            _audioOut = audioOut;
        }

        public void LoadRom(byte[] rom, byte[] initialSave)
        {
            if (rom == null || rom.Length == 0)
                throw new ArgumentException("empty ROM");

            s_active = this;
            s_targetSampleRate = AudioSettings.outputSampleRate > 0
                ? AudioSettings.outputSampleRate
                : 48000;
            SameBoyNative.retro_set_environment(s_envCb);
            SameBoyNative.retro_set_video_refresh(s_videoCb);
            SameBoyNative.retro_set_audio_sample_batch(s_audioCb);
            SameBoyNative.retro_set_input_poll(s_pollCb);
            SameBoyNative.retro_set_input_state(s_inputCb);
            SameBoyNative.retro_init();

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
                if (!SameBoyNative.retro_load_game(ref game))
                    throw new InvalidOperationException("sameboy refused the ROM");
            }
            finally
            {
                handle.Free();
            }

            Libretro.SystemAvInfo av;
            SameBoyNative.retro_get_system_av_info(out av);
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
            Debug.Log($"[SameBoyAdapter] ROM booted ({rom.Length} bytes), " +
                      $"save {(initialSave != null ? initialSave.Length + " bytes" : "none")}, " +
                      $"audio {_sampleRate}Hz, fps {av.timing.fps:F4}.");
        }

        public void UnloadRom()
        {
            if (!_running)
                return;
            _running = false;
            if (s_active == this)
                s_active = null;
            try
            {
                SameBoyNative.retro_unload_game();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SameBoyAdapter] unload failed: " + e.Message);
            }
        }

        public void StepFrame()
        {
            if (!_running)
                return;
            _frameReady = false;
            SameBoyNative.retro_run();
        }

        public void SetButton(GBButton button, bool pressed)
        {
            _buttons[(int)button] = pressed;
        }

        public byte[] GetSaveData()
        {
            if (!_running)
                return null;
            IntPtr ptr = SameBoyNative.retro_get_memory_data(Libretro.MemorySaveRam);
            ulong size = SameBoyNative.retro_get_memory_size(Libretro.MemorySaveRam).ToUInt64();
            if (ptr == IntPtr.Zero || size == 0)
                return null;
            var data = new byte[size];
            Marshal.Copy(ptr, data, 0, (int)size);
            return data;
        }

        void PushSaveRam(byte[] save)
        {
            IntPtr ptr = SameBoyNative.retro_get_memory_data(Libretro.MemorySaveRam);
            ulong size = SameBoyNative.retro_get_memory_size(Libretro.MemorySaveRam).ToUInt64();
            if (ptr == IntPtr.Zero || size == 0)
            {
                Debug.LogWarning("[SameBoyAdapter] core exposes no save RAM; starting new game.");
                return;
            }
            int n = Math.Min(save.Length, (int)size);
            Marshal.Copy(save, 0, ptr, n);
            if (n != save.Length)
                Debug.LogWarning($"[SameBoyAdapter] save truncated ({save.Length} -> {n}).");
        }

        /// <summary>Read-only WRAM byte (0xC000-0xDFFF + echo). Same offsets as gambatte.</summary>
        public byte ReadMemory(ushort address)
        {
            if (!_running)
                throw new InvalidOperationException("core not running");
            int offset;
            if (address >= 0xE000 && address <= 0xFDFF)
                offset = address - 0xE000;
            else if (address >= 0xC000 && address <= 0xDFFF)
                offset = address - 0xC000;
            else
                throw new NotSupportedException(
                    $"WRAM only (0xC000-0xDFFF), got 0x{address:X4}");
            IntPtr ptr = SameBoyNative.retro_get_memory_data(Libretro.MemorySystemRam);
            ulong size = SameBoyNative.retro_get_memory_size(Libretro.MemorySystemRam).ToUInt64();
            if (ptr == IntPtr.Zero || (ulong)offset >= size)
                throw new NotSupportedException("system RAM unavailable");
            return Marshal.ReadByte(ptr, offset);
        }

        [MonoPInvokeCallback(typeof(Libretro.EnvironmentCb))]
        static bool OnEnvironment(uint cmd, IntPtr data)
        {
            if (cmd == Libretro.EnvSetPixelFormat)
            {
                int fmt = data != IntPtr.Zero ? Marshal.ReadInt32(data) : -1;
                return fmt == SameBoyNative.PixelFormatXRGB8888;
            }
            if (cmd == SameBoyNative.EnvGetTargetSampleRate)
            {
                if (data != IntPtr.Zero)
                    Marshal.WriteInt32(data, s_targetSampleRate);
                return true;
            }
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
                self._frameReady = false;
                return;
            }
            int stridePx = Math.Max(Libretro.ScreenWidth, (int)pitch.ToUInt64() / 4);
            int rows = Math.Min((int)height, Libretro.ScreenHeight);
            // SameBoy sends tightly packed rows (stride == width); guard anyway.
            int need = stridePx * rows;
            if (stridePx != Libretro.ScreenWidth || need > self._rowScratch.Length)
            {
                self._frameReady = false;
                return;
            }
            Marshal.Copy(data, self._rowScratch, 0, need);
            for (int y = 0; y < rows; y++)
            {
                int src = y * stridePx;
                int dst = (Libretro.ScreenHeight - 1 - y) * Libretro.ScreenWidth;
                for (int x = 0; x < Libretro.ScreenWidth; x++)
                {
                    int c = self._rowScratch[src + x]; // 0x00RRGGBB
                    self._fb[dst + x] = new Color32(
                        (byte)(c >> 16), (byte)(c >> 8), (byte)c, 255);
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
            return frames;
        }

        [MonoPInvokeCallback(typeof(Libretro.InputPollCb))]
        static void OnInputPoll()
        {
        }

        [MonoPInvokeCallback(typeof(Libretro.InputStateCb))]
        static short OnInputState(uint port, uint device, uint index, uint id)
        {
            var self = s_active;
            if (self == null || port != 0 || device != Libretro.DeviceJoypad)
                return 0;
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
