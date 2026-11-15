using System;
using System.Runtime.InteropServices;

namespace PokemonYellowMR.Emulator
{
    /// <summary>
    /// Minimal libretro ABI surface for the gambatte bridge. Only what
    /// GambatteAdapter needs: lifecycle, video, audio batch, input,
    /// memory, AV info. Values verified against the vendored source
    /// (Native/gambatte-libretro, libretro.h + libretro.cpp).
    ///
    /// Pixel format note: the core is compiled with VIDEO_RGB565, so it
    /// REQUIRES the frontend to accept RGB565 (load fails otherwise).
    /// Frames arrive as 160x144 RGB565 with a 256-pixel row stride.
    /// Audio note: the core renders at exactly 32768 Hz stereo int16;
    /// GambatteAudio resamples to the headset output rate.
    /// </summary>
    internal static class Libretro
    {
        public const string Dll = "gambatte_libretro";

        public const int ScreenWidth = 160;
        public const int ScreenHeight = 144;

        // RETRO_PIXEL_FORMAT_RGB565 (libretro.h). The only format our build accepts.
        public const int PixelFormatRGB565 = 2;

        // RETRO_ENVIRONMENT_SET_PIXEL_FORMAT (libretro.h).
        public const uint EnvSetPixelFormat = 10;

        // RETRO_MEMORY_* (libretro.h).
        public const uint MemorySaveRam = 0;
        public const uint MemorySystemRam = 2;

        // RETRO_DEVICE_JOYPAD (libretro.h).
        public const uint DeviceJoypad = 1;

        // RETRO_DEVICE_ID_JOYPAD_* (libretro.h).
        public const uint JoypadB = 0;
        public const uint JoypadSelect = 2;
        public const uint JoypadStart = 3;
        public const uint JoypadUp = 4;
        public const uint JoypadDown = 5;
        public const uint JoypadLeft = 6;
        public const uint JoypadRight = 7;
        public const uint JoypadA = 8;

        [StructLayout(LayoutKind.Sequential)]
        public struct GameInfo
        {
            public IntPtr path; // NULL: ROM passed as bytes (need_fullpath = false).
            public IntPtr data;
            public UIntPtr size;
            public IntPtr meta; // NULL.
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SystemGeometry
        {
            public uint base_width;
            public uint base_height;
            public uint max_width;
            public uint max_height;
            public float aspect_ratio;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SystemTiming
        {
            public double fps;
            public double sample_rate;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SystemAvInfo
        {
            public SystemGeometry geometry;
            public SystemTiming timing;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        public delegate bool EnvironmentCb(uint cmd, IntPtr data);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void VideoRefreshCb(
            IntPtr data, uint width, uint height, UIntPtr pitch);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate UIntPtr AudioBatchCb(IntPtr data, UIntPtr frames);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void InputPollCb();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate short InputStateCb(uint port, uint device, uint index, uint id);

        // NOTE: C/C++ bool is 1 byte; default marshaling is 4. I1 is required.
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool retro_load_game(ref GameInfo game);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void retro_unload_game();

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void retro_init();

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void retro_run();

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void retro_set_environment(EnvironmentCb cb);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void retro_set_video_refresh(VideoRefreshCb cb);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void retro_set_audio_sample_batch(AudioBatchCb cb);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void retro_set_input_poll(InputPollCb cb);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void retro_set_input_state(InputStateCb cb);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void retro_get_system_av_info(out SystemAvInfo info);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr retro_get_memory_data(uint id);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern UIntPtr retro_get_memory_size(uint id);
    }
}
