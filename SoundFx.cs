// Zero-dependency 8-bit procedural chiptune sound synthesizer via in-memory PCM WAV + SoundPlayer.
// C# 5 / .NET Framework 4.x.
using System;
using System.Collections.Generic;
using System.IO;
using System.Media;

namespace ClawdPet
{
    enum SoundKind
    {
        Happy,
        Hop,
        Coffee,
        Alert,
        Success,
        Bounce,
        LevelUp
    }

    static class SoundFx
    {
        const int SampleRate = 22050;
        static readonly object gate = new object();
        static readonly Dictionary<SoundKind, byte[]> cache = new Dictionary<SoundKind, byte[]>();

        public static byte[] GetWav(SoundKind kind)
        {
            lock (gate)
            {
                byte[] wav;
                if (cache.TryGetValue(kind, out wav)) return wav;
                wav = Build(kind);
                cache[kind] = wav;
                return wav;
            }
        }

        public static void Play(SoundKind kind, PetSettings settings, bool forcePreview)
        {
            if (!forcePreview && (settings == null || !settings.SoundEnabled || settings.Quiet)) return;
            try
            {
                byte[] wav = GetWav(kind);
                MemoryStream ms = new MemoryStream(wav, false);
                SoundPlayer sp = new SoundPlayer(ms);
                sp.Play();
            }
            catch (Exception) { /* Audio failures must never disturb the desktop pet. */ }
        }

        public static void PlayHappy(PetSettings s) { Play(SoundKind.Happy, s, false); }
        public static void PlayHop(PetSettings s) { Play(SoundKind.Hop, s, false); }
        public static void PlayCoffee(PetSettings s) { Play(SoundKind.Coffee, s, false); }
        public static void PlayAlert(PetSettings s) { Play(SoundKind.Alert, s, false); }
        public static void PlaySuccess(PetSettings s) { Play(SoundKind.Success, s, false); }
        public static void PlayBounce(PetSettings s) { Play(SoundKind.Bounce, s, false); }
        public static void PlayLevelUp(PetSettings s) { Play(SoundKind.LevelUp, s, false); }

        static byte[] Build(SoundKind kind)
        {
            List<double> buf = new List<double>();
            switch (kind)
            {
                case SoundKind.Happy:
                    AddTone(buf, 523.25, 587.33, 0.065, 0.16, true);
                    AddGap(buf, 0.015);
                    AddTone(buf, 659.25, 783.99, 0.095, 0.16, true);
                    break;
                case SoundKind.Hop:
                    AddTone(buf, 280.0, 620.0, 0.085, 0.15, false);
                    break;
                case SoundKind.Coffee:
                    AddTone(buf, 392.00, 392.00, 0.09, 0.14, false);
                    AddGap(buf, 0.02);
                    AddTone(buf, 493.88, 523.25, 0.12, 0.13, false);
                    break;
                case SoundKind.Alert:
                    AddTone(buf, 659.25, 659.25, 0.075, 0.15, true);
                    AddGap(buf, 0.035);
                    AddTone(buf, 880.00, 880.00, 0.10, 0.14, false);
                    break;
                case SoundKind.Success:
                    AddTone(buf, 523.25, 523.25, 0.07, 0.15, true);
                    AddGap(buf, 0.015);
                    AddTone(buf, 659.25, 659.25, 0.07, 0.15, true);
                    AddGap(buf, 0.015);
                    AddTone(buf, 783.99, 1046.50, 0.15, 0.16, false);
                    break;
                case SoundKind.Bounce:
                    AddTone(buf, 220.0, 440.0, 0.055, 0.13, false);
                    break;
                case SoundKind.LevelUp:
                    AddTone(buf, 523.25, 523.25, 0.06, 0.15, true);
                    AddGap(buf, 0.01);
                    AddTone(buf, 659.25, 659.25, 0.06, 0.15, true);
                    AddGap(buf, 0.01);
                    AddTone(buf, 783.99, 783.99, 0.06, 0.15, true);
                    AddGap(buf, 0.01);
                    AddTone(buf, 1046.50, 1046.50, 0.18, 0.17, false);
                    break;
            }
            return EncodeWav(buf);
        }

        static void AddGap(List<double> buf, double seconds)
        {
            int count = (int)(SampleRate * seconds);
            for (int i = 0; i < count; i++) buf.Add(0.0);
        }

        static void AddTone(List<double> buf, double fStart, double fEnd, double seconds, double amp, bool softSquare)
        {
            int count = Math.Max(1, (int)(SampleRate * seconds));
            double phase = 0.0;
            int attack = Math.Max(1, (int)(SampleRate * 0.008));
            int release = Math.Max(1, (int)(SampleRate * 0.025));
            for (int i = 0; i < count; i++)
            {
                double t = (double)i / count;
                double freq = fStart + (fEnd - fStart) * t;
                phase += 2.0 * Math.PI * freq / SampleRate;
                double wave;
                if (softSquare)
                {
                    // Blended triangle + gentle odd harmonic for warm chiptune timbre.
                    wave = 0.72 * Math.Sin(phase) + 0.22 * Math.Sin(phase * 3.0) + 0.06 * Math.Sin(phase * 5.0);
                }
                else
                {
                    wave = 0.85 * Math.Sin(phase) + 0.15 * Math.Sin(phase * 2.0);
                }
                double env = 1.0;
                if (i < attack) env = (double)i / attack;
                else if (i > count - release) env = (double)(count - i) / release;
                buf.Add(wave * amp * env);
            }
        }

        static byte[] EncodeWav(List<double> samples)
        {
            int dataBytes = samples.Count * 2;
            using (MemoryStream ms = new MemoryStream(44 + dataBytes))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(new char[] { 'R', 'I', 'F', 'F' });
                w.Write(36 + dataBytes);
                w.Write(new char[] { 'W', 'A', 'V', 'E' });
                w.Write(new char[] { 'f', 'm', 't', ' ' });
                w.Write(16);                 // PCM chunk size
                w.Write((short)1);           // AudioFormat = PCM
                w.Write((short)1);           // Channels = Mono
                w.Write(SampleRate);         // SampleRate
                w.Write(SampleRate * 2);     // ByteRate
                w.Write((short)2);           // BlockAlign
                w.Write((short)16);          // BitsPerSample
                w.Write(new char[] { 'd', 'a', 't', 'a' });
                w.Write(dataBytes);
                for (int i = 0; i < samples.Count; i++)
                {
                    double clamped = Math.Max(-1.0, Math.Min(1.0, samples[i]));
                    w.Write((short)Math.Round(clamped * 32767.0));
                }
                w.Flush();
                return ms.ToArray();
            }
        }
    }
}
