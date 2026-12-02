using UnityEngine;

namespace PokemonYellowMR.MR
{
    /// <summary>
    /// Spawn-in-front math for the cartridge shell. Pure functions of head
    /// pose: boot and recenter share them so the cartridge always appears
    /// in front of the user. A saved placement is only restored when it is
    /// still in front of the headset and within reach; anything behind,
    /// far away, or invalid falls back to a fresh front placement.
    /// </summary>
    public static class WindowPlacement
    {
        // Cartridge spawn: within easy arm's reach (was 0.55m / 0.12m).
        public const float Distance = 0.40f;
        public const float Drop = 0.15f;
        public const float MaxRestoreAngleDeg = 60f;
        public const float MinRestoreDist = 0.2f;
        public const float MaxRestoreDist = 2.5f;

        public static void ComputeFrontPlacement(Vector3 headPos, Vector3 headForward,
            out Vector3 pos, out Quaternion rot)
        {
            Vector3 fwd = headForward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f)
                fwd = Vector3.forward;
            fwd.Normalize();
            pos = headPos + fwd * Distance - Vector3.up * Drop;
            rot = Quaternion.LookRotation(fwd, Vector3.up);
        }

        /// <summary>Saved spot is a sane distance from the head (any direction).</summary>
        public static bool WithinReach(Vector3 headPos, Vector3 pos)
        {
            if (float.IsNaN(pos.x) || float.IsNaN(pos.y) || float.IsNaN(pos.z))
                return false;
            Vector3 to = pos - headPos;
            to.y = 0f;
            float dist = to.magnitude;
            return dist >= MinRestoreDist && dist <= MaxRestoreDist;
        }

        public static bool IsInFrontOfUser(Vector3 headPos, Vector3 headForward, Vector3 pos)
        {
            if (float.IsNaN(pos.x) || float.IsNaN(pos.y) || float.IsNaN(pos.z))
                return false;
            Vector3 to = pos - headPos;
            to.y = 0f;
            float dist = to.magnitude;
            if (dist < MinRestoreDist || dist > MaxRestoreDist)
                return false;
            Vector3 fwd = headForward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f)
                return true;
            return Vector3.Angle(fwd, to) <= MaxRestoreAngleDeg;
        }
    }
}
