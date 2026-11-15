using System;
using System.Runtime.InteropServices;

namespace PokemonYellowMR.Emulator
{
    /// <summary>
    /// SameBoy native bindings. Same libretro ABI shape as the gambatte
    /// bridge (shared structs/delegates from Libretro), different library
    /// and pixel format: SameBoy delivers XRGB8888 and renders audio at
    /// whatever rate the frontend names via GET_TARGET_SAMPLE_RATE.
    /// Values verified against Native/sameboy/libretro/libretro.h.
    /// </summary>
    internal static class SameBoyNative
    {
        public const string Dll = "sameboy_libretro";

        public const int PixelFormatXRGB8888 = 1;

        // 81 | RETRO_ENVIRONMENT_EXPERIMENTAL(0x10000).
        public const uint EnvGetTargetSampleRate = 65617;

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool retro_load_game(ref Libretro.GameInfo game);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void retro_unload_game();

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void retro_init();

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void retro_run();

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void retro_set_environment(Libretro.EnvironmentCb cb);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void retro_set_video_refresh(Libretro.VideoRefreshCb cb);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void retro_set_audio_sample_batch(Libretro.AudioBatchCb cb);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void retro_set_input_poll(Libretro.InputPollCb cb);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void retro_set_input_state(Libretro.InputStateCb cb);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void retro_get_system_av_info(out Libretro.SystemAvInfo info);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr retro_get_memory_data(uint id);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern UIntPtr retro_get_memory_size(uint id);
    }
}
