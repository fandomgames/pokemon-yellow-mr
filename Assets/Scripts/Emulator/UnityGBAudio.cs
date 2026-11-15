using System.Collections.Generic;
using UnityEngine;

namespace PokemonYellowMR.Emulator
{
    /// <summary>
    /// Drains emulator audio into an AudioSource via OnAudioFilterRead.
    /// Producer (emulator step, main thread) and consumer (audio thread)
    /// share a locked byte queue of interleaved stereo 8-bit samples.
    /// Requires an AudioSource on the same GameObject; source plays with
    /// no clip (filter provides the signal).
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class UnityGBAudio : MonoBehaviour
    {
        const float BaseGain = 0.2f;

        readonly Queue<byte> _queue = new Queue<byte>();
        readonly object _lock = new object();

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
        int _capacityBytes = 65536;
        UnityGBAdapter _adapter;
        AudioSource _source;

        public void Init(UnityGBAdapter adapter, int samplesPerFrame)
        {
            _adapter = adapter;
            _capacityBytes = Mathf.Max(4096, samplesPerFrame * 2 * 8);
            _source = GetComponent<AudioSource>();
            _source.clip = null;
            _source.loop = true;
            _source.spatialBlend = 0f;
            _source.volume = 1f;
            _source.Play();
        }

        public void Enqueue(byte[] data)
        {
            if (_muted)
                return;
            if (data == null || data.Length == 0)
                return;
            lock (_lock)
            {
                foreach (byte b in data)
                {
                    // Drop OLDEST on overflow: bounded latency instead of stutter.
                    while (_queue.Count >= _capacityBytes)
                        _queue.Dequeue();
                    _queue.Enqueue(b);
                }
            }
        }

        void OnAudioFilterRead(float[] data, int channels)
        {
            float vol = _adapter != null ? _adapter.Volume : 1f;
            float g = BaseGain * vol;
            int n;
            lock (_lock)
            {
                n = Mathf.Min(data.Length, _queue.Count);
                for (int i = 0; i < n; i++)
                    data[i] = g * (sbyte)_queue.Dequeue() / 127f;
            }
            for (int i = n; i < data.Length; i++)
                data[i] = 0f;
        }
    }
}
