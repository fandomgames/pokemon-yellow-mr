using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace PokemonYellowMR.Emulator
{
    /// <summary>
    /// Drains SameBoy audio into an AudioSource via OnAudioFilterRead.
    /// Same locked-queue pattern as GambatteAudio, but no resampling: the
    /// core renders at the headset output rate directly (we answer
    /// GET_TARGET_SAMPLE_RATE). Requires an AudioSource on the same
    /// GameObject; source plays with no clip.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class SameBoyAudio : MonoBehaviour
    {
        readonly Queue<float> _queue = new Queue<float>();
        readonly object _lock = new object();
        int _capacitySamples = 32768;
        SameBoyAdapter _adapter;
        AudioSource _source;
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

        public void Init(SameBoyAdapter adapter, int samplesPerFrame)
        {
            _adapter = adapter;
            _capacitySamples = Mathf.Max(4096, samplesPerFrame * 2 * 8);
            _source = GetComponent<AudioSource>();
            _source.clip = null;
            _source.loop = true;
            _source.spatialBlend = 0f;
            _source.volume = 1f;
            _source.Play();
        }

        /// <summary>
        /// Copy a native stereo int16 batch into the queue. Called on the
        /// main thread from inside retro_run. Never throws.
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
                lock (_lock)
                {
                    for (int i = 0; i < need; i++)
                    {
                        while (_queue.Count >= _capacitySamples)
                            _queue.Dequeue();
                        _queue.Enqueue(_scratch[i] / 32768f);
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SameBoyAudio] batch dropped: " + e.Message);
            }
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
