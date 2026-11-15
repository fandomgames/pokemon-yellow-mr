using System;
using System.Reflection;
using UnityEngine;
using UnityGB;

namespace PokemonYellowMR.Emulator
{
    /// <summary>
    /// Phase 1 core: UnityGB (MIT, third-party, UNMODIFIED) behind IEmulatorCore.
    /// Implements UnityGB's IVideoOutput/IAudioOutput/ISaveMemory itself so no
    /// shell code reaches into UnityGB internals. The two reflection call sites
    /// below (SRAM pull, memory read) are the documented narrow exceptions:
    /// UnityGB exposes no public API for either, and Phase 2 replaces them.
    /// </summary>
    public class UnityGBAdapter : IEmulatorCore, IVideoOutput, IAudioOutput, ISaveMemory
    {
        const double Fps = 59.7;

        UnityGB.Emulator _emu;
        int _w;
        int _h;
        Color32[] _fb = new Color32[0];
        bool _frameReady;
        int _sampleRate;
        int _samplesPerFrame;
        byte[] _initialSave;
        float _volume = 1f;
        UnityGBAudio _audioOut;

        FieldInfo _gameField;
        FieldInfo _x80Field;
        MethodInfo _readByteMethod;
        bool _saveWarned;

        /// <summary>Raised when UnityGB pushes SRAM (its destructor path). Backup only.</summary>
        public event Action<byte[]> OnSavePushed;

        public int ScreenWidth => _w;
        public int ScreenHeight => _h;
        public bool IsRunning => _emu != null;
        public Color32[] Framebuffer => _fb;
        public bool FrameReady => _frameReady;

        public float Volume
        {
            get => _volume;
            set => _volume = Mathf.Clamp01(value);
        }

        public void AttachAudio(UnityGBAudio audioOut)
        {
            _audioOut = audioOut;
        }

        public void LoadRom(byte[] rom, byte[] initialSave)
        {
            if (rom == null || rom.Length == 0)
                throw new ArgumentException("empty ROM");

            _sampleRate = AudioSettings.outputSampleRate;
            if (_sampleRate <= 0)
                _sampleRate = 48000;
            _samplesPerFrame = Mathf.Max(64, Mathf.CeilToInt((float)(_sampleRate / Fps)));
            _initialSave = initialSave;

            // Emulator ctor calls Video.SetSize -> allocates _fb. Main thread only.
            _emu = new UnityGB.Emulator(this, this, this);
            _emu.LoadRom(rom);
            Debug.Log($"[UnityGBAdapter] ROM booted ({rom.Length} bytes), save " +
                      $"{(_initialSave != null ? _initialSave.Length + " bytes" : "none")}, " +
                      $"audio {_sampleRate}Hz/{_samplesPerFrame}spp.");
        }

        public void StepFrame()
        {
            if (_emu == null)
                return;
            _frameReady = false;
            _emu.RunNextStep();
        }

        public void SetButton(GBButton button, bool pressed)
        {
            if (_emu == null)
                return;
            _emu.SetInput(ToUnityGB(button), pressed);
        }

        static EmulatorBase.Button ToUnityGB(GBButton b)
        {
            switch (b)
            {
                case GBButton.Up: return EmulatorBase.Button.Up;
                case GBButton.Down: return EmulatorBase.Button.Down;
                case GBButton.Left: return EmulatorBase.Button.Left;
                case GBButton.Right: return EmulatorBase.Button.Right;
                case GBButton.A: return EmulatorBase.Button.A;
                case GBButton.B: return EmulatorBase.Button.B;
                case GBButton.Start: return EmulatorBase.Button.Start;
                default: return EmulatorBase.Button.Select;
            }
        }

        // ---------- IVideoOutput ----------

        void IVideoOutput.SetSize(int w, int h)
        {
            _w = w;
            _h = h;
            _fb = new Color32[w * h];
            for (int i = 0; i < _fb.Length; i++)
                _fb[i] = new Color32(0, 0, 0, 255);
        }

        void IVideoOutput.SetPixels(uint[] colors)
        {
            // UnityGB row 0 = TOP; Texture2D raw upload wants row 0 = BOTTOM.
            for (int i = 0; i < colors.Length && i < _fb.Length; i++)
            {
                uint c = colors[i];
                int x = i % _w;
                int y = i / _w;
                int ti = (_h - 1 - y) * _w + x;
                _fb[ti] = new Color32((byte)(c >> 16), (byte)(c >> 8), (byte)c, 255);
            }
            _frameReady = true;
        }

        // ---------- IAudioOutput ----------

        int IAudioOutput.GetOutputSampleRate() => _sampleRate;

        int IAudioOutput.GetSamplesAvailable() => _samplesPerFrame;

        void IAudioOutput.Play(byte[] data)
        {
            if (_audioOut != null)
                _audioOut.Enqueue(data);
        }

        // ---------- ISaveMemory ----------

        byte[] ISaveMemory.Load(string name) => _initialSave;

        void ISaveMemory.Save(string name, byte[] data)
        {
            // UnityGB calls this from a finalizer; treat as a last-resort backup.
            if (data != null && OnSavePushed != null)
                OnSavePushed(data);
        }

        // ---------- SRAM pull (reflection; UnityGB has no public API) ----------

        public byte[] GetSaveData()
        {
            try
            {
                if (_emu == null)
                    return null;
                if (_gameField == null)
                    _gameField = typeof(UnityGB.Emulator).GetField("game",
                        BindingFlags.NonPublic | BindingFlags.Instance);
                object game = _gameField != null ? _gameField.GetValue(_emu) : null;
                if (game == null)
                    return null;
                FieldInfo cartField = game.GetType().GetField("cartridge",
                    BindingFlags.Public | BindingFlags.Instance);
                object cart = cartField != null ? cartField.GetValue(game) : null;
                if (cart == null)
                    return null;
                MethodInfo getSaved = cart.GetType().GetMethod("GetSavedData",
                    BindingFlags.Public | BindingFlags.Instance);
                if (getSaved == null)
                    return null;
                return getSaved.Invoke(cart, null) as byte[];
            }
            catch (Exception e)
            {
                if (!_saveWarned)
                {
                    _saveWarned = true;
                    Debug.LogWarning("[UnityGBAdapter] SRAM pull failed: " + e.Message);
                }
                return null;
            }
        }

        public byte ReadMemory(ushort address)
        {
            if (_emu == null)
                throw new InvalidOperationException("core not running");
            if (_x80Field == null)
                _x80Field = typeof(UnityGB.Emulator).GetField("x80",
                    BindingFlags.NonPublic | BindingFlags.Instance);
            object cpu = _x80Field != null ? _x80Field.GetValue(_emu) : null;
            if (cpu == null)
                throw new NotSupportedException("no CPU handle");
            if (_readByteMethod == null)
                _readByteMethod = cpu.GetType().GetMethod("ReadByte",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (_readByteMethod == null)
                throw new NotSupportedException("UnityGB exposes no memory read (Phase 3)");
            object v = _readByteMethod.Invoke(cpu, new object[] { (int)address });
            return (byte)(Convert.ToInt32(v) & 0xFF);
        }
    }
}
