namespace Gta6ModManager.App;

internal enum UiSound
{
    // The only two sounds: a click and the lighter hover tick.
    Tick, Hover
}

// Each theme has its own key; the hover tick's pitch follows it.
internal readonly record struct SoundVoice(int Key)
{
    public static SoundVoice For(string themeId, bool light) => themeId switch
    {
        "neon" => new(2),
        "nightfall" or "midnight" or "obsidian" => new(-3),
        "gta6" or "sunset" or "rose" => new(0),
        _ => light ? new(4) : new(0)
    };
}

// Builds every UI sound from oscillators and filtered noise. All are made at startup or on a theme change,
// so no audio files ship with the app.
internal static class UiSounds
{
    public const int Rate = 48000;

    // Returns interleaved stereo samples. speed is accepted for the cache key but no longer changes the sound.
    public static float[] Render(UiSound sound, SoundVoice voice, double speed = 1)
    {
        var data = Build(sound, voice);
        var gain = (float)Math.Pow(10, Trim(sound) / 20);
        for (var i = 0; i < data.Length; i++) data[i] *= gain;
        return data;
    }

    // Measured trims (dB): the hover sits below the click.
    private static double Trim(UiSound sound) => sound switch
    {
        UiSound.Tick => -1.5,
        UiSound.Hover => -2,
        _ => 0
    };

    private static float[] Build(UiSound sound, SoundVoice voice)
    {
        var s = new Synth(voice);
        switch (sound)
        {
            case UiSound.Tick:
                s.Thock(0, 1);
                return s.Finish(.12);

            case UiSound.Hover:
                // A light, airy tick: much quieter and shorter than a click, so sweeping across buttons is gentle.
                s.Noise(0, .002, .14, 6000, mode: Filter.High, decay: .0007);
                s.Tone(0, s.Pitch(10) * 1.02, .009, .2, glideTo: s.Pitch(10), glideTime: .004);
                return s.Finish(.06);

            default:
                return [];
        }
    }

    internal enum Filter { Band, High, Low }

    private sealed class Synth(SoundVoice voice)
    {
        private readonly float[] _l = new float[Rate * 3];
        private readonly float[] _r = new float[Rate * 3];
        private readonly Random _random = new(7);

        // A step of the theme's pentatonic scale: 0 is the root (C5 in the default key), 5 the octave above.
        public double Pitch(int degree)
        {
            int[] steps = [0, 2, 4, 7, 9];
            var octave = (int)Math.Floor(degree / 5d);
            var semitones = steps[degree - octave * 5] + 12 * octave + voice.Key;
            return 523.25 * Math.Pow(2, semitones / 12d);
        }

        // The key-press "thock" under every click: a noise transient, a falling click and a low thump.
        public void Thock(double at, double amp, double pitch = 1)
        {
            Noise(at, .004, .55 * amp, 3500 * pitch, mode: Filter.High, decay: .0012);
            Tone(at, 1500 * pitch, .011, .42 * amp, glideTo: 780 * pitch, glideTime: .008);
            Tone(at, 260 * pitch, .02, .6 * amp, glideTo: 105 * pitch, glideTime: .012);
        }

        // A tone with an exponential decay. With glideTo it starts at freq and slides there, as in a drum hit.
        public void Tone(double at, double freq, double decay, double amp, double pan = 0, double glideTo = 0,
            double glideTime = .02, double attack = .0015)
        {
            var start = (int)(at * Rate);
            var length = Math.Min((int)(decay * 7 * Rate), _l.Length - start);
            var (gl, gr) = Pan(pan);
            double phase = 0;
            for (var i = 0; i < length; i++)
            {
                var t = (double)i / Rate;
                var f = glideTo > 0 ? glideTo + (freq - glideTo) * Math.Exp(-t / glideTime) : freq;
                phase += Math.Tau * f / Rate;
                var env = Math.Min(1, t / attack) * Math.Exp(-t / decay) * Math.Min(1, (length - i) / (Rate * .004));
                var x = (float)(amp * env * Math.Sin(phase));
                _l[start + i] += x * gl;
                _r[start + i] += x * gr;
            }
        }

        // Filtered noise. With decay it is a hit; without, it swells and fades over its length.
        // The filter frequency moves from freq to sweepTo, and the sound pans from panFrom to panTo.
        public void Noise(double at, double length, double amp, double freq, double sweepTo = 0, double q = .7,
            Filter mode = Filter.Band, double decay = 0, double panFrom = 0, double panTo = 0)
        {
            var start = (int)(at * Rate);
            var n = Math.Min((int)(length * Rate), _l.Length - start);
            if (decay > 0) n = Math.Min((int)(decay * 7 * Rate), _l.Length - start);
            double ic1 = 0, ic2 = 0, k = 1 / q;
            for (var i = 0; i < n; i++)
            {
                var u = (double)i / Math.Max(1, n);
                var fc = sweepTo > 0 ? freq * Math.Pow(sweepTo / freq, u) : freq;
                // Topology-preserving state variable filter: stays stable while the frequency moves.
                var g = Math.Tan(Math.PI * Math.Min(fc, Rate * .45) / Rate);
                var a1 = 1 / (1 + g * (g + k));
                var a2 = g * a1;
                var a3 = g * a2;
                var input = _random.NextDouble() * 2 - 1;
                var v3 = input - ic2;
                var v1 = a1 * ic1 + a2 * v3;
                var v2 = ic2 + a2 * ic1 + a3 * v3;
                ic1 = 2 * v1 - ic1;
                ic2 = 2 * v2 - ic2;
                var y = mode switch { Filter.Low => v2, Filter.High => input - k * v1 - v2, _ => v1 * k };
                var env = decay > 0 ? Math.Exp(-(double)i / Rate / decay) : Math.Pow(Math.Sin(Math.PI * u), 2);
                var (gl, gr) = Pan(panFrom + (panTo - panFrom) * u);
                var x = (float)(amp * env * y);
                _l[start + i] += x * gl;
                _r[start + i] += x * gr;
            }
        }

        // Soft-clips, cuts the sound to length with a short fade, and interleaves the two channels.
        public float[] Finish(double seconds)
        {
            var n = Math.Min((int)(seconds * Rate), _l.Length);
            while (n > 1 && Math.Abs(_l[n - 1]) < 1e-4 && Math.Abs(_r[n - 1]) < 1e-4) n--;
            var fade = Math.Min(n, Rate / 100);
            var output = new float[n * 2];
            for (var i = 0; i < n; i++)
            {
                var g = i >= n - fade ? (float)(n - i) / fade : 1f;
                output[2 * i] = MathF.Tanh(_l[i]) * g;
                output[2 * i + 1] = MathF.Tanh(_r[i]) * g;
            }
            return output;
        }

        private static (float, float) Pan(double pan)
        {
            var a = (Math.Clamp(pan, -1, 1) + 1) * Math.PI / 4;
            return ((float)(Math.Cos(a) * Math.Sqrt(2)), (float)(Math.Sin(a) * Math.Sqrt(2)));
        }
    }
}
