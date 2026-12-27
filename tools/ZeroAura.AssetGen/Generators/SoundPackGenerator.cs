using System.IO;
using System.Text;
using ZeroAura.Core.Models;
using ZeroAura.Core.Serialization;

namespace ZeroAura.AssetGen.Generators;

/// <summary>
/// Synthesizes 6 studio-grade, soft, non-intrusive 44.1 kHz 16-bit Stereo PCM WAV system sounds.
/// Uses warm Rhodes/marimba harmonic layering, subtle celesta shimmer, ±1.2 Hz stereo width detune,
/// algorithmic Schroeder stereo reverb (4 parallel comb filters + 2 all-pass diffusers), and a soft-knee
/// limiter normalized gently around -4 dBFS.
/// </summary>
internal static class SoundPackGenerator
{
    private const int SampleRate = 44100;
    private const short Channels = 2;
    private const short BitsPerSample = 16;

    private sealed record ToneNote(double StartSec, double DurationSec, double FreqHz, double Gain, double Pan, double Brightness = 1.0);

    public static void Generate(string assetsRoot)
    {
        string soundDir = Path.Combine(assetsRoot, "sounds");
        Directory.CreateDirectory(soundDir);

        var specs = new (string WindowsEvent, string DisplayName, string FileName, double TotalSec, ToneNote[] Notes)[]
        {
            // Open Cmaj9 warm bloom
            ("WindowsLogon", "Aura Welcome", "aura-welcome.wav", 0.85,
            [
                new(0.00, 0.78, 261.63, 0.28, -0.25, 0.75), // C4 warm root
                new(0.07, 0.72, 392.00, 0.26, -0.05, 0.85), // G4 fifth
                new(0.14, 0.66, 493.88, 0.22,  0.15, 1.00), // B4 major seventh
                new(0.21, 0.60, 587.33, 0.20,  0.28, 1.15), // D5 airy ninth
                new(0.27, 0.54, 783.99, 0.11,  0.10, 1.25)  // G5 celesta shimmer
            ]),
            // Gentle waterdrop marimba fifth
            ("Notification.Default", "Notification", "aura-notify.wav", 0.38,
            [
                new(0.00, 0.30, 659.25, 0.30, -0.14, 1.05), // E5
                new(0.08, 0.28, 987.77, 0.22,  0.16, 1.10)  // B5
            ]),
            // Soft felt low-passed descending fourth (never jarring!)
            ("SystemHand", "Error Alert", "aura-error.wav", 0.32,
            [
                new(0.00, 0.20, 293.66, 0.34, -0.08, 0.45), // D4 felt
                new(0.09, 0.22, 220.00, 0.32,  0.08, 0.40)  // A3 warm low
            ]),
            // Warm D major gentle reminder arpeggio
            ("Notification.Reminder", "Reminder", "aura-reminder.wav", 0.48,
            [
                new(0.00, 0.32, 587.33, 0.26, -0.18, 0.90), // D5
                new(0.09, 0.30, 739.99, 0.23,  0.00, 1.00), // F#5
                new(0.18, 0.28, 880.00, 0.24,  0.18, 1.10)  // A5
            ]),
            // Tactile ascending G4 -> D5 plug-in chime
            ("DeviceConnect", "Device Connected", "aura-device-connect.wav", 0.32,
            [
                new(0.00, 0.18, 392.00, 0.26, -0.12, 0.85), // G4
                new(0.07, 0.24, 587.33, 0.28,  0.12, 1.05)  // D5
            ]),
            // Tactile descending D5 -> G4 unplug chime
            ("DeviceDisconnect", "Device Disconnected", "aura-device-disconnect.wav", 0.32,
            [
                new(0.00, 0.18, 587.33, 0.26,  0.12, 0.95), // D5
                new(0.07, 0.24, 392.00, 0.28, -0.12, 0.75)  // G4
            ])
        };

        var manifest = new SoundPackManifest
        {
            SchemaVersion = "2.0",
            SchemeName = "ZeroAura",
            DisplayName = "Zero Aura",
            Version = "2.0.0",
            SampleRateHz = SampleRate,
            BitDepth = BitsPerSample,
            Channels = Channels
        };

        foreach (var spec in specs)
        {
            byte[] wav = SynthesizeStereoWav(spec.TotalSec, spec.Notes);
            File.WriteAllBytes(Path.Combine(soundDir, spec.FileName), wav);

            manifest.Events.Add(new SoundEventEntry
            {
                WindowsEvent = spec.WindowsEvent,
                DisplayName = spec.DisplayName,
                FileName = spec.FileName,
                DurationMs = (int)Math.Round(spec.TotalSec * 1000)
            });
        }

        AuraJson.WriteFile(Path.Combine(soundDir, "soundpack.json"), manifest);
    }

    private static byte[] SynthesizeStereoWav(double totalSec, ToneNote[] notes)
    {
        int totalSamples = (int)Math.Ceiling((totalSec + 0.14) * SampleRate); // extra tail for reverb bloom
        var dryL = new double[totalSamples];
        var dryR = new double[totalSamples];

        foreach (var note in notes)
        {
            int startIdx = (int)(note.StartSec * SampleRate);
            int noteLen = (int)(note.DurationSec * SampleRate);
            double attackSamples = Math.Max(1.0, SampleRate * 0.008); // 8 ms felt mallet transient

            double leftGain = Math.Cos((note.Pan + 1.0) * Math.PI * 0.25);
            double rightGain = Math.Sin((note.Pan + 1.0) * Math.PI * 0.25);

            for (int i = 0; i < noteLen && startIdx + i < totalSamples; i++)
            {
                double t = i / (double)SampleRate;
                double progress = i / (double)noteLen;

                double env = i < attackSamples
                    ? 0.5 * (1.0 - Math.Cos(Math.PI * i / attackSamples))
                    : Math.Exp(-4.6 * (i - attackSamples) / Math.Max(1.0, noteLen - attackSamples));

                if (progress > 0.88) env *= (1.0 - progress) / 0.12;

                // Subtle ±1.2 Hz stereo detune for silky spaciousness
                double wL = 2.0 * Math.PI * (note.FreqHz - 1.2) * t;
                double wR = 2.0 * Math.PI * (note.FreqHz + 1.2) * t;

                // Rhodes/marimba body + decaying celesta overtones
                double b = note.Brightness;
                double sL = (Math.Sin(wL)
                    + 0.22 * b * Math.Sin(wL * 2.0) * Math.Exp(-6.0 * t)
                    + 0.08 * b * Math.Sin(wL * 3.0) * Math.Exp(-10.0 * t)
                    + 0.04 * b * Math.Sin(wL * 4.0) * Math.Exp(-16.0 * t)) * env * note.Gain;

                double sR = (Math.Sin(wR)
                    + 0.22 * b * Math.Sin(wR * 2.0) * Math.Exp(-6.0 * t)
                    + 0.08 * b * Math.Sin(wR * 3.0) * Math.Exp(-10.0 * t)
                    + 0.04 * b * Math.Sin(wR * 4.0) * Math.Exp(-16.0 * t)) * env * note.Gain;

                dryL[startIdx + i] += sL * leftGain;
                dryR[startIdx + i] += sR * rightGain;
            }
        }

        // Algorithmic Schroeder stereo reverb (4 parallel comb filters + 2 all-pass diffusers)
        var wetL = ApplySchroederReverb(dryL, [1116, 1188, 1277, 1356], [225, 341]);
        var wetR = ApplySchroederReverb(dryR, [1139, 1211, 1300, 1379], [248, 364]);

        var outL = new double[totalSamples];
        var outR = new double[totalSamples];
        const double wetMix = 0.18;

        for (int i = 0; i < totalSamples; i++)
        {
            double fadeOut = i > totalSamples - 1200 ? Math.Max(0.0, (totalSamples - i) / 1200.0) : 1.0;
            outL[i] = SoftKnee((dryL[i] * (1.0 - wetMix) + wetL[i] * wetMix)) * fadeOut;
            outR[i] = SoftKnee((dryR[i] * (1.0 - wetMix) + wetR[i] * wetMix)) * fadeOut;
        }

        // Normalize gently to peak ~0.63 (-4 dBFS)
        double peak = 0.0001;
        for (int i = 0; i < totalSamples; i++)
        {
            double m = Math.Max(Math.Abs(outL[i]), Math.Abs(outR[i]));
            if (m > peak) peak = m;
        }
        double norm = 0.63 / peak;

        int dataBytes = totalSamples * Channels * (BitsPerSample / 8);
        using var ms = new MemoryStream(44 + dataBytes);
        using var bw = new BinaryWriter(ms, Encoding.ASCII);

        bw.Write(Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(36 + dataBytes);
        bw.Write(Encoding.ASCII.GetBytes("WAVE"));
        bw.Write(Encoding.ASCII.GetBytes("fmt "));
        bw.Write(16);
        bw.Write((short)1);
        bw.Write(Channels);
        bw.Write(SampleRate);
        bw.Write(SampleRate * Channels * (BitsPerSample / 8));
        bw.Write((short)(Channels * (BitsPerSample / 8)));
        bw.Write(BitsPerSample);
        bw.Write(Encoding.ASCII.GetBytes("data"));
        bw.Write(dataBytes);

        for (int i = 0; i < totalSamples; i++)
        {
            short sL = (short)Math.Clamp((int)Math.Round(outL[i] * norm * short.MaxValue), short.MinValue, short.MaxValue);
            short sR = (short)Math.Clamp((int)Math.Round(outR[i] * norm * short.MaxValue), short.MinValue, short.MaxValue);
            bw.Write(sL);
            bw.Write(sR);
        }

        return ms.ToArray();
    }

    private static double[] ApplySchroederReverb(double[] input, int[] combDelays, int[] allPassDelays)
    {
        var combSum = new double[input.Length];
        double[] feedback = [0.68, 0.66, 0.64, 0.62];

        for (int c = 0; c < combDelays.Length; c++)
        {
            var buf = new double[combDelays[c]];
            int idx = 0;
            double lp = 0.0;
            double fb = feedback[c];
            for (int i = 0; i < input.Length; i++)
            {
                double delayed = buf[idx];
                lp = lp * 0.35 + delayed * 0.65; // gentle high-frequency damping
                buf[idx] = input[i] + lp * fb;
                combSum[i] += delayed * 0.25;
                if (++idx >= buf.Length) idx = 0;
            }
        }

        double[] cur = combSum;
        for (int a = 0; a < allPassDelays.Length; a++)
        {
            var next = new double[cur.Length];
            var buf = new double[allPassDelays[a]];
            int idx = 0;
            const double g = 0.5;
            for (int i = 0; i < cur.Length; i++)
            {
                double delayed = buf[idx];
                double v = cur[i] + delayed * g;
                next[i] = delayed - g * v;
                buf[idx] = v;
                if (++idx >= buf.Length) idx = 0;
            }
            cur = next;
        }
        return cur;
    }

    private static double SoftKnee(double x) => Math.Tanh(x * 1.15) / 1.15;
}
