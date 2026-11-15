using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using PokemonYellowMR.Emulator;
using PokemonYellowMR.UI;

namespace PokemonYellowMR.Saves
{
    /// <summary>
    /// SRAM in the app's files folder (persistentDataPath/pokemon_yellow.sav).
    /// The Route 2 PyBoy .sav is raw 32KB SRAM and loads as-is. A present
    /// but invalid save is REPORTED loudly, never silently replaced.
    /// Manual export to Downloads from day one; autosave every 60s + pause/quit.
    ///
    /// Phase 5: auto-backup (the SproutVision lesson — an uninstall must
    /// never strand data with no copy). Every SRAM pull is hash-compared;
    /// when the bytes actually changed (an in-game save happened), a
    /// timestamped copy goes to Downloads on a background thread. Backups
    /// are best-effort and never block gameplay. Timestamped names never
    /// collide, and a sequence guard means a stale/older backup can never
    /// overwrite a newer one — only the latest request writes.
    /// </summary>
    public class SaveManager : MonoBehaviour
    {
        public const int SramSize = 32768;
        public const string SaveFileName = "pokemon_yellow.sav";
        // Phase 6: the custom ROM's save is a separate file, always.
        public const string CustomSaveFileName = "pokemon_yellow_custom.sav";
        const float AutosaveInterval = 60f;

        bool _isCustomSlot;

        public string SavePath => Path.Combine(Application.persistentDataPath,
            _isCustomSlot ? CustomSaveFileName : SaveFileName);

        public bool IsCustomSlot => _isCustomSlot;

        /// <summary>Selects which save file this boot uses. Called before LoadSram.</summary>
        public void SetSlot(bool isCustom)
        {
            _isCustomSlot = isCustom;
            _haveHash = false;
            LastSaveTime = null;
        }

        /// <summary>When the newest known SRAM content was written. Null = no save yet.</summary>
        public DateTime? LastSaveTime { get; private set; }

        IEmulatorCore _core;
        UnityGBAdapter _boundAdapter;
        MessagePanel _messages;
        float _autosaveT;
        int _lastSramHash;
        bool _haveHash;
        int _backupSeq;
        readonly Queue<Action> _mainThread = new Queue<Action>();
        readonly object _queueLock = new object();

        public void Initialize(MessagePanel messages)
        {
            _messages = messages;
            Debug.Log("[SaveManager] files folder: " + Application.persistentDataPath);
        }

        public void BindCore(IEmulatorCore core)
        {
            UnbindCore();
            _core = core;
            _boundAdapter = core as UnityGBAdapter;
            if (_boundAdapter != null)
                _boundAdapter.OnSavePushed += StoreSram;
        }

        /// <summary>
        /// Detaches the current core (ROM switch): its finalizer-pushed SRAM
        /// must never land in the other slot's file.
        /// </summary>
        public void UnbindCore()
        {
            if (_boundAdapter != null)
            {
                _boundAdapter.OnSavePushed -= StoreSram;
                _boundAdapter = null;
            }
            _core = null;
        }

        /// <summary>Flushes current SRAM to its own file (+ backup if changed).</summary>
        public void Flush()
        {
            AutosaveNow("switch");
        }

        /// <summary>Returns validated 32KB SRAM, or null for a new game (with reasons).</summary>
        public byte[] LoadSram()
        {
            Debug.Log("[SaveManager] looking for " + SavePath);
            if (!File.Exists(SavePath))
            {
                Debug.Log("[SaveManager] no save file; new game.");
                _messages.Show("No save file found \u2014 starting a new game.", persistent: false);
                return null;
            }
            try
            {
                byte[] data = File.ReadAllBytes(SavePath);
                if (data.Length != SramSize)
                {
                    string msg = $"Save file is {data.Length} bytes, expected {SramSize}.\n" +
                                 "Starting a new game; your file was left untouched.";
                    Debug.LogError("[SaveManager] " + msg);
                    _messages.Show(msg, persistent: true, isError: true);
                    return null;
                }
                _lastSramHash = Hash(data);
                _haveHash = true;
                LastSaveTime = File.GetLastWriteTime(SavePath);
                Debug.Log("[SaveManager] save loaded (32768 bytes).");
                _messages.Show("Save file loaded (32KB SRAM).", persistent: false);
                return data;
            }
            catch (Exception e)
            {
                string msg = "Could not read the save file:\n" + e.Message +
                             "\nStarting a new game; your file was left untouched.";
                Debug.LogError("[SaveManager] " + msg);
                _messages.Show(msg, persistent: true, isError: true);
                return null;
            }
        }

        public void StoreSram(byte[] data)
        {
            if (data == null || data.Length == 0)
                return;
            try
            {
                File.WriteAllBytes(SavePath, data);
                NoteSram(data);
                Debug.Log($"[SaveManager] SRAM stored ({data.Length} bytes).");
            }
            catch (Exception e)
            {
                Debug.LogError("[SaveManager] store failed: " + e.Message);
                _messages.Show("Save failed:\n" + e.Message, persistent: true, isError: true);
            }
        }

        public void ExportSram()
        {
            if (_core == null)
            {
                _messages.Show("Nothing to export \u2014 the emulator isn't running.",
                    persistent: false, isError: true);
                return;
            }
            byte[] data = _core.GetSaveData();
            if (data == null || data.Length == 0)
            {
                _messages.Show("SRAM unavailable \u2014 cannot export.", persistent: true, isError: true);
                return;
            }
            StoreSram(data);
            string err;
            if (ExportToDownloads(data, ExportFileName(), out err))
            {
                Debug.Log("[SaveManager] exported to Downloads.");
                _messages.Show("Save exported to Downloads.", persistent: false);
            }
            else
            {
                _messages.Show("Export failed:\n" + err, persistent: true, isError: true);
            }
        }

        /// <summary>Pause-menu "Back up now": timestamped backup on a background thread.</summary>
        public void BackupNow()
        {
            if (_core == null)
            {
                _messages.Show("Nothing to back up \u2014 the emulator isn't running.",
                    persistent: false, isError: true);
                return;
            }
            byte[] data = _core.GetSaveData();
            if (data == null || data.Length == 0)
            {
                _messages.Show("SRAM unavailable \u2014 cannot back up.", persistent: true, isError: true);
                return;
            }
            StoreSram(data);
            int seq = ++_backupSeq;
            string name = BackupFileName();
            Task.Run(() => BackupWorker(data, name, seq, announce: true));
            Debug.Log("[SaveManager] manual backup queued: " + name);
        }

        string ExportFileName() =>
            _isCustomSlot
                ? $"pokemon_yellow_custom_{DateTime.Now:yyyyMMdd_HHmmss}.sav"
                : $"pokemon_yellow_{DateTime.Now:yyyyMMdd_HHmmss}.sav";

        string BackupFileName() =>
            _isCustomSlot
                ? $"pokemon_yellow_custom_backup_{DateTime.Now:yyyy-MM-dd_HH-mm}.sav"
                : $"pokemon_yellow_backup_{DateTime.Now:yyyy-MM-dd_HH-mm}.sav";

        static int Hash(byte[] data)
        {
            // FNV-1a 32-bit: fast change detection over 32KB.
            unchecked
            {
                int h = (int)2166136261;
                for (int i = 0; i < data.Length; i++)
                    h = (h ^ data[i]) * 16777619;
                return h;
            }
        }

        void NoteSram(byte[] data)
        {
            _lastSramHash = Hash(data);
            _haveHash = true;
            LastSaveTime = DateTime.Now;
        }

        bool CheckChanged(byte[] data)
        {
            int h = Hash(data);
            if (_haveHash && h == _lastSramHash)
                return false;
            _lastSramHash = h;
            _haveHash = true;
            LastSaveTime = DateTime.Now;
            return true;
        }

        void BackupWorker(byte[] data, string fileName, int seq, bool announce)
        {
            // Only the latest request writes: an older backup can never
            // overwrite (or out-announce) a newer one.
            if (seq != _backupSeq)
                return;
            // ExportToDownloads attaches the worker thread to JNI itself.
            string err;
            bool ok = ExportToDownloads(data, fileName, out err);
            if (seq != _backupSeq)
                return; // superseded while writing: stay silent
            if (announce || !ok)
            {
                string msg = ok ? $"Backup written:\n{fileName}" : $"Backup failed:\n{err}";
                bool isError = !ok;
                lock (_queueLock)
                {
                    _mainThread.Enqueue(() =>
                    {
                        Debug.Log("[SaveManager] " + msg.Replace("\n", " "));
                        _messages.Show(msg, persistent: isError, isError: isError);
                    });
                }
            }
            else
            {
                Debug.Log("[SaveManager] auto-backup written: " + fileName);
            }
        }

        bool ExportToDownloads(byte[] data, string fileName, out string err)
        {
            err = "";
#if UNITY_ANDROID && !UNITY_EDITOR
            // May run on a worker thread: attach it to JNI first.
            bool attachedHere = false;
            try
            {
                try
                {
                    AndroidJNI.AttachCurrentThread();
                    attachedHere = true;
                }
                catch
                {
                    // Already attached (main thread) — proceed.
                }
                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var resolver = activity.Call<AndroidJavaObject>("getContentResolver"))
                using (var downloads = new AndroidJavaClass("android.provider.MediaStore$Downloads"))
                {
                    AndroidJavaObject collection =
                        downloads.GetStatic<AndroidJavaObject>("EXTERNAL_CONTENT_URI");
                    using (var values = new AndroidJavaObject("android.content.ContentValues"))
                    {
                        values.Call("put", "_display_name", fileName);
                        values.Call("put", "mime_type", "application/octet-stream");
                        values.Call("put", "relative_path", "Download");
                        using (var uri = resolver.Call<AndroidJavaObject>("insert", collection, values))
                        {
                            if (uri == null)
                            {
                                err = "MediaStore refused the insert.";
                                return false;
                            }
                            using (var stream =
                                resolver.Call<AndroidJavaObject>("openOutputStream", uri))
                            {
                                if (stream == null)
                                {
                                    err = "Could not open Downloads for writing.";
                                    return false;
                                }
                                stream.Call("write", data);
                                stream.Call("close");
                            }
                        }
                    }
                }
                return true;
            }
            catch (Exception e)
            {
                err = e.Message;
                Debug.LogError("[SaveManager] export exception: " + e);
                return false;
            }
            finally
            {
                if (attachedHere)
                {
                    try
                    {
                        AndroidJNI.DetachCurrentThread();
                    }
                    catch
                    {
                    }
                }
            }
#else
            try
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                string path = Path.Combine(desktop, fileName);
                File.WriteAllBytes(path, data);
                return true;
            }
            catch (Exception e)
            {
                err = e.Message;
                return false;
            }
#endif
        }

        void Update()
        {
            lock (_queueLock)
            {
                while (_mainThread.Count > 0)
                    _mainThread.Dequeue()();
            }
            _autosaveT += Time.unscaledDeltaTime;
            if (_autosaveT >= AutosaveInterval)
            {
                _autosaveT = 0f;
                AutosaveNow("interval");
            }
        }

        void OnApplicationPause(bool paused)
        {
            if (paused)
                AutosaveNow("pause");
        }

        void OnApplicationQuit()
        {
            // Synchronous: background threads may not survive quit, and
            // there is no UI left to block. This is the SproutVision lesson.
            AutosaveNow("quit", backgroundBackup: false);
        }

        void AutosaveNow(string why, bool backgroundBackup = true)
        {
            if (_core == null)
                return;
            byte[] data = _core.GetSaveData();
            if (data == null || data.Length == 0)
                return;
            try
            {
                File.WriteAllBytes(SavePath, data);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SaveManager] autosave failed: " + e.Message);
                return;
            }
            if (!CheckChanged(data))
            {
                Debug.Log($"[SaveManager] autosaved ({why}, unchanged, no backup).");
                return;
            }
            Debug.Log($"[SaveManager] autosaved ({why}, changed — backing up).");
            int seq = ++_backupSeq;
            string name = BackupFileName();
            if (backgroundBackup)
            {
                Task.Run(() => BackupWorker(data, name, seq, announce: false));
            }
            else
            {
                string err;
                if (ExportToDownloads(data, name, out err))
                    Debug.Log("[SaveManager] quit backup written: " + name);
                else
                    Debug.LogWarning("[SaveManager] quit backup failed: " + err);
            }
        }
    }
}
