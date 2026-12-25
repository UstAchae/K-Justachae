namespace UstAchae.PVS22;

// The names K-3PS-C reads (its ClipOnLink); set by Justachae's client each frame.
public static class TubeGain
{
    public static bool Arrows, ModeArrows;

    // up and down: the gain of a night-vision clip-on aimed through
    public static bool TakesArrows => Arrows;

    // left and right: the thermal clip-on's white hot and black hot
    public static bool TakesModeArrows => ModeArrows;
}
