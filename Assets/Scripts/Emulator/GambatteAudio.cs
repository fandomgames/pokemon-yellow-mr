using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace PokemonYellowMR.Emulator
{
    /// <summary>
    /// Drains gambatte audio into an AudioSource via OnAudioFilterRead.
    /// Same locked-queue pattern as UnityGBAudio (producer: emulator step
    /// on the main thread; consumer: audio thread), but the queue holds
    /// resampled floats: the core renders stereo int16 at 32768 Hz while
    /// the headset consumes outputSampleRate (usually 48000), so each
    /// batch is linear-resampled on the way in. Requires an AudioSource
    /// on the same GameObject; source plays with no clip.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class GambatteAudio : MonoBehaviour
    {
        readonly Queue<float> _queue = new Queue<float>();
        readonly object _lock = new object();
        int _capacitySamples = 32768;
        GambatteAdapter _adapter;
        AudioSource _source;

        // Resampler state: fractional position in input-frame space plus
        // the previous input frame for interpolation across batches.
        double _coreRate = 32768.0;
        double _outRate = 48000.0;
        double _phase;
        short _prevL;
        short _prevR;
        bool _havePrev;
        int _batchFrames;
        short[] _scratch = new short[0];

        bool _muted;

        public bool Muted
        {
            set
            {
                lock (_lock)
                {
                    _muted = value;
                    if (value)
                        _queue.Clear();
                }
            }
        }

        public void Init(GambatteAdapter adapter, int samplesPerFrame)
        {
            _adapter = adapter;
            if (adapter != null && adapter.AudioSampleRate > 0)
                _coreRate = adapter.AudioSampleRate;
            _outRate = AudioSettings.outputSampleRate > 0
                ? AudioSettings.outputSampleRate
                : 48000;
            _capacitySamples = Mathf.Max(4096, samplesPerFrame * 2 * 8);
            _source = GetComponent<AudioSource>();
            _source.clip = null;
            _source.loop = true;
            _source.spatialBlend = 0f;
            _source.volume = 1f;
            _source.Play();
        }

        /// <summary>
        /// Copy a native stereo int16 batch and resample it into the queue.
        /// Called on the main thread from inside retro_run. Never throws:
        /// audio must not be able to crash the emulator step.
        /// </summary>
        public void EnqueueNative(IntPtr data, int frames)
        {
            if (_muted)
                return;
            try
            {
                if (data == IntPtr.Zero || frames <= 0)
                    return;
                int need = frames * 2;
                if (_scratch.Length < need)
                    _scratch = new short[need];
                Marshal.Copy(data, _scratch, 0, need);
                _batchFrames = frames;

                // Linear resample coreRate -> outRate. Phase is in input-
                // frame coordinates relative to this batch; stopping one
                // frame early leaves a NEGATIVE carry so the next batch
                // interpolates from this batch's last frame (no seam click).
                double step = _coreRate / _outRate;
                double ratio = _outRate / _coreRate;
                int outCount = Math.Max(1, (int)Math.Ceiling(frames * ratio) + 2) * 2;
                float[] outBuf = new float[outCount];
                int o = 0;
                while (_phase < frames - 1 && o + 1 < outCount)
                {
                    int idx = (int)Math.Floor(_phase);
                    double frac = _phase - idx;
                    short l0, r0, l1, r1;
                    SampleAt(idx, out l0, out r0);
                    SampleAt(idx + 1, out l1, out r1);
                    outBuf[o++] = (float)((l0 + (l1 - l0) * frac) / 32768.0);
                    outBuf[o++] = (float)((r0 + (r1 - r0) * frac) / 32768.0);
                    _phase += step;
                }
                _phase -= frames; // rebase into the next batch (stays in [-1, step))

                lock (_lock)
                {
                    for (int i = 0; i < o; i++)
                    {
                        // Drop OLDEST on overflow: bounded latency, no stutter.
                        while (_queue.Count >= _capacitySamples)
                            _queue.Dequeue();
                        _queue.Enqueue(outBuf[i]);
                    }
                }

                // Carry the last input frame for the next batch's edge.
                _prevL = _scratch[(frames - 1) * 2];
                _prevR = _scratch[(frames - 1) * 2 + 1];
                _havePrev = true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[GambatteAudio] batch dropped: " + e.Message);
            }
        }

        void SampleAt(int idx, out short l, out short r)
        {
            if (idx < 0)
            {
                l = _havePrev ? _prevL : (short)0;
                r = _havePrev ? _prevR : (short)0;
                return;
            }
            int maxFrame = Math.Max(0, _batchFrames - 1);
            int clamped = Math.Min(idx, maxFrame);
            l = _scratch[clamped * 2];
            r = _scratch[clamped * 2 + 1];
        }

        void OnAudioFilterRead(float[] data, int channels)
        {
            float vol = _adapter != null ? _adapter.Volume : 1f;
            int n;
            lock (_lock)
            {
                n = Math.Min(data.Length, _queue.Count);
                for (int i = 0; i < n; i++)
                    data[i] = vol * _queue.Dequeue();
            }
            for (int i = n; i < data.Length; i++)
                data[i] = 0f;
        }
    }
}
