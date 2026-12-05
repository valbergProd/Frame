namespace Frame.Core;

/// <summary>
/// The gain that gives back the level the programs really play when the sound is captured from a playback device (WASAPI loopback). Loopback records what is sent to the device AFTER Windows has applied the device's volume slider, so a device whose Windows volume is low (typical when a
/// sound card or amplifier is turned up with its own knob) gives a recording that is far too quiet: with a Windows volume of 14 % (-29.7 dB)
/// the recorded sound peaked at -51 dB. A device that controls its volume in hardware is not affected by the slider, so no gain is needed for it. Contains no Windows calls.
/// </summary>
public static class AudioGain
{
    /// <summary>The most the sound is raised (40 dB); beyond it the slider is practically at zero and the sound is not worth restoring.</summary>
    public const double MaxGainDb = 40;

    /// <param name="masterDb">The device's Windows master volume in dB (0 = full, negative = lower).</param>
    /// <param name="muted">The device is muted in Windows (loopback is silent then; nothing to restore).</param>
    /// <param name="hardwareVolume">The device implements its volume in hardware (QueryHardwareSupport volume bit): loopback is not scaled by the slider.</param>
    /// <returns>The linear factor to multiply the captured samples with (1 = unchanged).</returns>
    public static float Compensation(double masterDb, bool muted, bool hardwareVolume)
    {
        if (muted || hardwareVolume || !double.IsFinite(masterDb) || masterDb >= -.05) return 1f;
        return (float)Math.Pow(10, Math.Min(-masterDb, MaxGainDb) / 20);
    }
}
