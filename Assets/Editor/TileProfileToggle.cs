using UnityEditor;
using UnityEngine;
using PokemonYellowMR.MR;

/// <summary>
/// Editor toggle for the phase-2 tile-profile switch
/// (AppSettings.UseTileProfile, a PlayerPrefs key). ON makes MapMode build
/// categories from TileProfile; OFF is the original code path. The setting
/// is read once per MapMode build, so flip it before entering Play mode or
/// rebuilding a map. This file lives in the Editor assembly only and never
/// ships in a build — on the headset the switch keeps whatever default the
/// build carries (off, unless changed in AppSettings).
/// </summary>
public static class TileProfileToggle
{
    [MenuItem("Tools/TileProfile/Turn Switch ON")]
    static void On()
    {
        AppSettings.UseTileProfile = true;
        Debug.Log("[TileProfileToggle] UseTileProfile = ON (profile drives trees, water/shore, grass).");
    }

    [MenuItem("Tools/TileProfile/Turn Switch OFF")]
    static void Off()
    {
        AppSettings.UseTileProfile = false;
        Debug.Log("[TileProfileToggle] UseTileProfile = OFF (original code path).");
    }

    [MenuItem("Tools/TileProfile/Show State")]
    static void State()
    {
        Debug.Log("[TileProfileToggle] UseTileProfile is currently " +
                  (AppSettings.UseTileProfile ? "ON" : "OFF") + ".");
    }
}
