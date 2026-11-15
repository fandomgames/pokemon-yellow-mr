namespace PokemonYellowMR.Emulator
{
    /// <summary>
    /// Fast-forward mute: while the core steps multiple frames per Unity
    /// frame, incoming audio is dropped (never pitched up) and the queue
    /// is cleared so unmuting starts clean.
    /// </summary>
    public interface IMuteAudio
    {
        bool Muted { set; }
    }
}
