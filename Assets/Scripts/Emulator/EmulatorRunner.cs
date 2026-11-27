using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
using PokemonYellowMR.Saves;
using PokemonYellowMR.UI;

namespace PokemonYellowMR.Emulator
{
    /// <summary>
    /// Owns the core, paces it at 59.7Hz, publishes the screen texture.
    /// Boot flow: load ROM from StreamingAssets -> SHA-1 gate -> LoadRom.
    /// A missing/wrong ROM shows a persistent on-screen message and the
    /// emulator never boots. Nothing else in the shell touches the core.
    /// </summary>
    public class EmulatorRunner : MonoBehaviour
    {
        public enum BootState { Idle, LoadingRom, NoRom, BadRom, Running }

        const double FrameStep = 1.0 / 59.7;

        /// <summary>
        /// Phase 7 boot order: the chosen core first, then the rest as
        /// fallbacks (SameBoy -&gt; gambatte -&gt; UnityGB by default). The
        /// shell never sees which core is behind IEmulatorCore.
        /// </summary>
        int[] BootOrder()
        {
            int c = PokemonYellowMR.MR.AppSettings.CoreChoice;
            if (c == PokemonYellowMR.MR.AppSettings.CoreGambatte)
                return new int[] { 1, 0, 2 };
            if (c == PokemonYellowMR.MR.AppSettings.CoreUnityGB)
                return new int[] { 2, 0, 1 };
            return new int[] { 0, 1, 2 };
        }

        public IEmulatorCore Core { get; private set; }
        public Texture2D ScreenTexture { get; private set; }
        public BootState State { get; private set; } = BootState.Idle;
        public string StatusMessage { get; private set; } = "";
        public bool Paused { get; set; }
        public float Fps { get; private set; }
        public long FramesEmulated { get; private set; }
        int _speed = 1;

        /// <summary>Fast-forward: emulated frames per Unity frame (1, 2, 4).</summary>
        public int Speed
        {
            get => _speed;
            set
            {
                _speed = value == 2 || value == 4 ? value : 1;
                ApplyAudioMute();
                Debug.Log($"[EmulatorRunner] speed={_speed}x");
            }
        }

        void ApplyAudioMute()
        {
            var m = _audioComp as IMuteAudio;
            if (m != null)
                m.Muted = _speed > 1;
        }
        /// <summary>Phase 6: true while the custom (mod) ROM slot is loaded.</summary>
        public bool IsCustomRom { get; private set; }

        public event Action<BootState> OnStateChanged;

        double _acc;
        SaveManager _saves;
        MessagePanel _messages;
        bool _booted;
        Component _audioComp;
        byte[] _pendingRomBytes;

        IEnumerator LoadRomFile(string fileName)
        {
            string path = Path.Combine(Application.streamingAssetsPath, fileName);
            string uri = path.Contains("://") ? path : "file://" + path;
            Debug.Log("[EmulatorRunner] Loading ROM from " + uri);
            _pendingRomBytes = null;
            using (UnityWebRequest req = UnityWebRequest.Get(uri))
            {
                yield return req.SendWebRequest();
#if UNITY_2020_2_OR_NEWER
                bool ok = req.result == UnityWebRequest.Result.Success;
#else
                bool ok = !req.isNetworkError && !req.isHttpError;
#endif
                if (ok)
                    _pendingRomBytes = req.downloadHandler.data;
                else
                    Debug.LogWarning("[EmulatorRunner] ROM read failed: " + req.error);
            }
        }

        public void Initialize(SaveManager saves, MessagePanel messages)
        {
            _saves = saves;
            _messages = messages;
        }

        public void Boot()
        {
            if (_booted)
                return;
            _booted = true;
            StartCoroutine(BootRoutine(PokemonYellowMR.MR.AppSettings.UseCustomRom));
        }

        /// <summary>
        /// Phase 6: switch ROM slots live (pause menu). Unloads the current
        /// game, swaps the save slot, and reboots into the other ROM.
        /// </summary>
        public void SwitchRom(bool toCustom)
        {
            if (IsCustomRom == toCustom && State == BootState.Running)
                return;
            PokemonYellowMR.MR.AppSettings.UseCustomRom = toCustom;
            if (_saves != null)
                _saves.Flush();
            TeardownCore();
            SetState(BootState.Idle, "");
            StartCoroutine(BootRoutine(toCustom));
        }

        void TeardownCore()
        {
            if (_saves != null)
                _saves.UnbindCore();
            var sb = Core as SameBoyAdapter;
            if (sb != null)
                sb.UnloadRom();
            var g = Core as GambatteAdapter;
            if (g != null)
                g.UnloadRom();
            if (_audioComp != null)
            {
                Destroy(_audioComp);
                _audioComp = null;
            }
            Core = null;
            FramesEmulated = 0;
        }

        IEnumerator BootRoutine(bool wantCustom)
        {
            SetState(BootState.LoadingRom, "Loading ROM\u2026");
            bool custom = wantCustom;
            yield return LoadRomFile(custom ? RomLoader.CustomFileName : RomLoader.ExpectedFileName);
            byte[] rom = _pendingRomBytes;
            _pendingRomBytes = null;

            if (custom)
            {
                string reason;
                if (rom == null || rom.Length == 0)
                    reason = "no custom ROM file found (did you build one?).";
                else if (!RomLoader.ValidateCustomRom(rom, out reason))
                    reason = "invalid custom ROM: " + reason;
                else
                    reason = null;
                if (reason != null)
                {
                    Debug.LogWarning("[EmulatorRunner] custom ROM rejected: " + reason);
                    _messages.Show("Custom ROM rejected:\n" + reason +
                        "\nLoading the verified ROM instead.", persistent: false, isError: true);
                    custom = false;
                    yield return LoadRomFile(RomLoader.ExpectedFileName);
                    rom = _pendingRomBytes;
                    _pendingRomBytes = null;
                }
            }

            if (!custom)
            {
                if (rom == null || rom.Length == 0)
                {
                    SetState(BootState.NoRom,
                        "No ROM found.\nPlace your Pok\u00e9mon Yellow (USA/Europe) ROM at\n" +
                        "Assets/StreamingAssets/pokemon_yellow.gb\nand rebuild.");
                    _messages.Show(StatusMessage, persistent: true, isError: true);
                    yield break;
                }

                string actual;
                if (!RomLoader.VerifyHash(rom, out actual))
                {
                    SetState(BootState.BadRom,
                        "Wrong ROM.\nExpected SHA-1:\n" + RomLoader.ExpectedSha1 +
                        "\nFound:\n" + actual +
                        "\nUse your Pok\u00e9mon Yellow (USA/Europe) ROM.");
                    _messages.Show(StatusMessage, persistent: true, isError: true);
                    yield break;
                }
                Debug.Log($"[EmulatorRunner] ROM verified ({rom.Length} bytes, sha1 {actual}).");
            }
            else
            {
                Debug.Log($"[EmulatorRunner] custom ROM accepted ({rom.Length} bytes, mod build).");
            }

            IsCustomRom = custom;
            _saves.SetSlot(custom);
            byte[] save = _saves.LoadSram();

            IEmulatorCore core = null;
            string lastError = "";
            foreach (int which in BootOrder())
            {
                try
                {
                    core = BootCore(which, rom, save);
                    break;
                }
                catch (Exception e)
                {
                    lastError = e.Message;
                    Debug.LogWarning($"[EmulatorRunner] core {which} failed: {e.Message}");
                }
            }
            if (core == null)
            {
                SetState(BootState.BadRom, "No core could boot:\n" + lastError);
                _messages.Show(StatusMessage, persistent: true, isError: true);
                yield break;
            }

            Core = core;
            PokemonYellowMR.MR.AppSettings.ResetVolumeOnce();
            Core.Volume = PokemonYellowMR.MR.AppSettings.Volume;
            _speed = PokemonYellowMR.MR.AppSettings.Speed;
            ApplyAudioMute();
            ScreenTexture = new Texture2D(core.ScreenWidth, core.ScreenHeight,
                TextureFormat.RGBA32, false);
            ScreenTexture.filterMode = FilterMode.Point;
            var blank = new Color32[core.ScreenWidth * core.ScreenHeight];
            for (int i = 0; i < blank.Length; i++)
                blank[i] = new Color32(0, 0, 0, 255);
            ScreenTexture.SetPixels32(blank);
            ScreenTexture.Apply(false);
            SetState(BootState.Running, save != null ? "Save loaded." : "New game.");
            _messages.Show(custom ? RomLoader.CustomModLabel + " \u2014 booting." :
                "Pok\u00e9mon Yellow verified \u2014 booting.", persistent: false);
        }

        IEmulatorCore BootCore(int which, byte[] rom, byte[] save)
        {
            int spp = Mathf.Max(64, Mathf.CeilToInt(AudioSettings.outputSampleRate / 59.7f));
            if (which == PokemonYellowMR.MR.AppSettings.CoreSameBoy)
            {
                SameBoyAudio audio = null;
                try
                {
                    var sb = new SameBoyAdapter();
                    audio = gameObject.AddComponent<SameBoyAudio>();
                    sb.AttachAudio(audio);
                    sb.LoadRom(rom, save);
                    audio.Init(sb, spp);
                    _saves.BindCore(sb);
                    _audioComp = audio;
                    Debug.Log("[EmulatorRunner] sameboy core booted.");
                    return sb;
                }
                catch
                {
                    if (audio != null)
                        Destroy(audio);
                    throw;
                }
            }
            if (which == PokemonYellowMR.MR.AppSettings.CoreGambatte)
            {
                GambatteAudio audio = null;
                try
                {
                    var g = new GambatteAdapter();
                    audio = gameObject.AddComponent<GambatteAudio>();
                    g.AttachAudio(audio);
                    g.LoadRom(rom, save);
                    audio.Init(g, spp);
                    _saves.BindCore(g);
                    _audioComp = audio;
                    Debug.Log("[EmulatorRunner] gambatte core booted.");
                    return g;
                }
                catch
                {
                    if (audio != null)
                        Destroy(audio);
                    throw;
                }
            }
            {
                var adapter = new UnityGBAdapter();
                var audio = gameObject.AddComponent<UnityGBAudio>();
                adapter.AttachAudio(audio);
                try
                {
                    adapter.LoadRom(rom, save);
                }
                catch
                {
                    Destroy(audio);
                    throw;
                }
                audio.Init(adapter, spp);
                _saves.BindCore(adapter);
                _audioComp = audio;
                Debug.Log("[EmulatorRunner] unitygb core booted.");
                return adapter;
            }
        }

        void SetState(BootState s, string msg)
        {
            State = s;
            StatusMessage = msg;
            Debug.Log($"[EmulatorRunner] state={s} {msg}");
            if (OnStateChanged != null)
                OnStateChanged(s);
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (dt > 0f)
                Fps = Mathf.Lerp(Fps <= 0f ? 1f / dt : Fps, 1f / dt, 0.05f);

            if (State != BootState.Running || Paused || Core == null)
                return;

            _acc += dt;
            if (_acc < FrameStep)
                return;

            // Up to Speed emulated frames per Unity frame; resync instead
            // of spiraling. Last produced frame is the one shown.
            int steps = 0;
            while (_acc >= FrameStep && steps < _speed)
            {
                Core.StepFrame();
                _acc -= FrameStep;
                steps++;
                if (Core.FrameReady)
                {
                    ScreenTexture.SetPixels32(Core.Framebuffer);
                    ScreenTexture.Apply(false);
                    FramesEmulated++;
                }
            }
            if (_acc > FrameStep * 3)
                _acc = 0;
        }
    }
}
