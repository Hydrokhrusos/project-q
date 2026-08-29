using Godot;
using System;

namespace ProjectQ.Game;

public static class Sfx
{
    public static AudioStreamWav Fire() => Tone(0.13f, 120.0f, 64.0f, 0.74f, Wave.Saw);
    public static AudioStreamWav Explosion() => NoiseBurst(0.32f, 0.88f);
    public static AudioStreamWav Hit() => Tone(0.07f, 1220.0f, 850.0f, 0.55f, Wave.Square);
    public static AudioStreamWav Death() => Tone(0.34f, 280.0f, 70.0f, 0.56f, Wave.Sine);

    private enum Wave
    {
        Sine,
        Square,
        Saw
    }

    private static AudioStreamWav Tone(float seconds, float startHz, float endHz, float volume, Wave wave)
    {
        const int rate = 44100;
        var samples = Mathf.Max(1, Mathf.RoundToInt(seconds * rate));
        var data = new byte[samples * 2];
        var phase = 0.0;

        for (var i = 0; i < samples; i++)
        {
            var t = i / (float)samples;
            var hz = Mathf.Lerp(startHz, endHz, t);
            phase += Math.Tau * hz / rate;
            var envelope = Mathf.Pow(1.0f - t, 1.8f);
            var raw = wave switch
            {
                Wave.Square => Math.Sin(phase) >= 0 ? 1.0 : -1.0,
                Wave.Saw => 2.0 * (phase / Math.Tau - Math.Floor(phase / Math.Tau + 0.5)),
                _ => Math.Sin(phase)
            };
            WriteSample(data, i, raw * envelope * volume);
        }

        return new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = rate,
            Stereo = false,
            Data = data
        };
    }

    private static AudioStreamWav NoiseBurst(float seconds, float volume)
    {
        const int rate = 44100;
        var samples = Mathf.Max(1, Mathf.RoundToInt(seconds * rate));
        var data = new byte[samples * 2];
        var rng = new Random(9823);
        var previous = 0.0;

        for (var i = 0; i < samples; i++)
        {
            var t = i / (float)samples;
            var envelope = Mathf.Pow(1.0f - t, 2.3f);
            var noise = rng.NextDouble() * 2.0 - 1.0;
            previous = previous * 0.72 + noise * 0.28;
            WriteSample(data, i, previous * envelope * volume);
        }

        return new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = rate,
            Stereo = false,
            Data = data
        };
    }

    private static void WriteSample(byte[] data, int index, double value)
    {
        var sample = (short)(Math.Clamp(value, -1.0, 1.0) * short.MaxValue);
        data[index * 2] = (byte)(sample & 0xff);
        data[index * 2 + 1] = (byte)((sample >> 8) & 0xff);
    }
}
