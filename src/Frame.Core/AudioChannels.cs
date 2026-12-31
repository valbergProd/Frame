namespace Frame.Core;

public static class AudioChannels
{
    // Center one stereo source. Averaging keeps identical left/right samples at their original level.
    public static void Center(Span<float> samples)
    {
        if (samples.Length % 2 != 0) throw new ArgumentException("Expected interleaved stereo pairs.", nameof(samples));
        for (int i = 0; i < samples.Length; i += 2)
        {
            float value = (samples[i] + samples[i + 1]) * .5f;
            samples[i] = samples[i + 1] = value;
        }
    }
}
