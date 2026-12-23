using MoreCard.Core.Media;

namespace MoreCard.Core.Tests;

public sealed class AudioPulseTests
{
    [Fact]
    public void Loud_track_keeps_responding_after_warmup_instead_of_clipping_the_envelope()
    {
        var envelope = new AudioPulseEnvelope();
        for (var i = 0; i < 140; i++) envelope.Step(.75f);
        Assert.Equal(0, envelope.Step(.75f));

        var repeatedAttacks = new List<float>();
        for (var j = 0; j < 4; j++)
        {
            for (var i = 0; i < 13; i++) envelope.Step(.52f);
            repeatedAttacks.Add(envelope.Step(.94f));
            for (var i = 0; i < 13; i++) envelope.Step(.94f);
        }
        Assert.All(repeatedAttacks, pulse => Assert.True(pulse >= .20f, $"Weak loud attack: {pulse}"));
    }

    [Fact]
    public void Continuous_level_does_not_create_beat_and_silence_returns_to_rest()
    {
        var envelope = new AudioPulseEnvelope();
        var motion = new AudioPulseMotion();
        var frame = default(AudioPulseFrame);
        for (var i = 0; i < 180; i++) frame = motion.Step(envelope.Step(.71f), envelope.Level);

        Assert.True(frame.Ring > 0);
        Assert.Equal(0, frame.Halo);
        Assert.Equal(0, frame.Kick);
        Assert.Equal(1, frame.CoverScale);
        for (var i = 0; i < 100; i++) frame = motion.Step(envelope.Step(0), envelope.Level);
        Assert.Equal(default, frame);
    }
}