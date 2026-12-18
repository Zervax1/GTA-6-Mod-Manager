namespace Gta6ModManager.App;

internal enum UiSound
{
    Tick, On, Off, Snap, Open, Close, Lift, Drop, Remove, Success, Error, Update, Installed,
    // Extra sounds: only with Settings > Extra sounds.
    Whoosh, WhooshBack, Count, Scan, Startup
}

internal enum Timbre { Glass, Bell, Wood, Chip }

// Each theme has its own instrument and key. Pitched sounds take their notes from one major pentatonic
// scale, so sounds that overlap still sound good together.
internal readonly record struct SoundVoice(Timbre Timbre, int Key)
{
    public static SoundVoice For(string themeId, bool light) => themeId switch
    {
        "neon" => new(Timbre.Chip, 2),
        "nightfall" or "midnight" or "obsidian" => new(Timbre.Wood, -3),
        "gta6" or "sunset" or "rose" => new(Timbre.Glass, 0),
        _ => light ? new(Timbre.Bell, 4) : new(Timbre.Glass, 0)
    };
}

// Builds every UI sound from oscillators and filtered noise. All are made at startup or on a theme change,
// so no audio files ship with the app.
internal static class UiSounds
{
    public const int Rate = 48000;

    // Returns interleaved stereo samples. speed is the Animation speed setting (1 = 100%): note spacing follows it.
    public static float[] Render(UiSound sound, SoundVoice voice, double speed = 1)
    {
        var data = Build(sound, voice, speed);
        var gain = (float)Math.Pow(10, Trim(sound) / 20);
        for (var i = 0; i < data.Length; i++) data[i] *= gain;
        return data;
    }

    // Measured trims (dB), so loudness follows how much each event matters: an install is the loudest,
    // frequent sounds like clicks and the counter sit lower.
    private static double Trim(UiSound sound) => sound switch
    {
        UiSound.Tick => -1.5,
        UiSound.Drop => -3,
        UiSound.Error or UiSound.Update => -1,
        UiSound.Startup => -1.5,
        UiSound.Whoosh or UiSound.WhooshBack => 9,
        UiSound.Count => 4,
        UiSound.Scan => 3,
        _ => 0
    };

    private static float[] Build(UiSound sound, SoundVoice voice, double speed)
    {
        var s = new Synth(voice, Math.Clamp(speed, .5, 2));
        switch (sound)
        {
            case UiSound.Tick:
                s.Thock(0, 1);
                return s.Finish(.12);

            case UiSound.On:
                s.Thock(0, .7, 1.1);
                s.Note(0, 2, .07, .4, -.15);
                s.Note(s.T(.045), 4, .1, .48, .15);
                return s.Finish(.4);

            case UiSound.Off:
                s.Thock(0, .75, .8);
                s.Tone(0, s.Pitch(-1), .05, .42, glideTo: s.Pitch(-1) * .92, glideTime: .05);
                return s.Finish(.3);

            case UiSound.Snap:
                s.Thock(0, .8, 1.25);
                // Starts sharp and drops into the note, like the pin icon's bounce.
                s.Tone(0, s.Pitch(4) * 1.15, .06, .4, glideTo: s.Pitch(4), glideTime: .012, timbre: voice.Timbre);
                return s.Finish(.3);

            case UiSound.Open:
            case UiSound.Close:
                var open = sound == UiSound.Open;
                s.Thock(0, .5, open ? 1.15 : .9);
                s.Tone(0, s.Pitch(open ? 0 : 2), .07, .36, glideTo: s.Pitch(open ? 2 : 0), glideTime: .014, timbre: voice.Timbre);
                s.Noise(0, .07, .07, open ? 2000 : 5000, open ? 5000 : 2000, q: 1.4);
                return s.Finish(.3);

            case UiSound.Lift:
                s.Tone(0, s.Pitch(0), .13, .32, glideTo: s.Pitch(3), glideTime: .035, attack: .018, timbre: voice.Timbre);
                s.Noise(0, .15, .13, 700, 3200, q: 1.1, panFrom: -.3, panTo: .3);
                return s.Finish(.45);

            case UiSound.Drop:
                // A low thunk, then a latch clicking shut a moment later.
                s.Tone(0, 175, .055, .9, glideTo: 50, glideTime: .028);
                s.Noise(0, .006, .55, 2600, mode: Filter.High, decay: .0018);
                s.Thock(s.T(.04), .55, 1.35);
                s.Note(s.T(.04), 5, .09, .2);
                return s.Finish(.45);

            case UiSound.Remove:
                s.Tone(0, 820, .035, .55, glideTo: 170, glideTime: .016);
                s.Tone(0, 150, .03, .4, glideTo: 70, glideTime: .02);
                s.Noise(0, .004, .45, 4200, mode: Filter.High, decay: .0012);
                s.Noise(s.T(.012), .1, .1, 1900, 450, q: 1.2, panFrom: .2, panTo: -.2);
                return s.Finish(.3);

            case UiSound.Success:
                s.Thock(0, .45, 1.2);
                s.Note(0, 7, .17, .42);
                s.Note(0, 2, .12, .15);
                s.Note(s.T(.065), 9, .13, .17, .25);
                s.Space(.16, .55);
                return s.Finish(.9);

            case UiSound.Error:
                // Two dull knocks. A slightly sharp partial adds some grit without buzzing.
                for (var i = 0; i < 2; i++)
                {
                    var at = s.T(.115) * i;
                    var f = i == 0 ? 215 : 190;
                    s.Tone(at, f, .05, .72, glideTo: f * .62, glideTime: .03);
                    s.Tone(at, f * 1.06, .03, .12);
                    s.Noise(at, .025, .35, 900, mode: Filter.Low, decay: .008);
                }
                return s.Finish(.42);

            case UiSound.Update:
                s.Thock(0, .35, 1.2);
                s.Note(0, 3, .2, .45, -.2);
                s.Note(s.T(.11), 6, .3, .5, .2);
                s.Space(.22, .7);
                return s.Finish(1.2);

            case UiSound.Installed:
            {
                // A low boom for weight, then a fast arpeggio that lands on a sparkling chord.
                s.Tone(0, 150, .11, .8, glideTo: 46, glideTime: .04);
                s.Noise(0, .008, .5, 2200, mode: Filter.High, decay: .0025);
                int[] degrees = [0, 2, 3, 5];
                double[] pans = [-.3, -.1, .1, .3];
                for (var i = 0; i < 4; i++)
                    s.Note(s.T(.055) * i, degrees[i], i == 3 ? .45 : .14, i == 3 ? .5 : .42, pans[i]);
                var land = s.T(.055) * 3;
                s.Note(land, 7, .35, .2, -.35);
                s.Note(land, 8, .3, .14, .35);
                s.Noise(land, .4, .06, 6500, mode: Filter.High, decay: .12);
                s.Space(.28, .8);
                return s.Finish(1.7);
            }

            case UiSound.Whoosh:
            case UiSound.WhooshBack:
                var forward = sound == UiSound.Whoosh;
                s.Noise(0, s.T(.17), .34, forward ? 500 : 2600, forward ? 2600 : 500, q: 1.2,
                    panFrom: forward ? -.6 : .6, panTo: forward ? .6 : -.6);
                return s.Finish(.3);

            case UiSound.Count:
                s.Noise(0, .0015, .3, 5000, mode: Filter.High, decay: .0005);
                s.Tone(0, 2400, .006, .32);
                return s.Finish(.05);

            case UiSound.Scan:
                s.Noise(0, s.T(.32), .2, 400, 4500, q: 2, panFrom: -.4, panTo: .4);
                s.Note(s.T(.3), 5, .07, .18);
                s.Space(.12, .5);
                return s.Finish(.8);

            case UiSound.Startup:
            {
                s.Tone(0, 110, .2, .6, glideTo: 44, glideTime: .06);
                int[] degrees = [0, 3, 5];
                for (var i = 0; i < 3; i++)
                    s.Note(s.T(.12) * i, degrees[i], i == 2 ? .55 : .2, .45, (i - 1) * .25);
                var land = s.T(.24);
                s.Note(land, 7, .45, .18, -.35);
                s.Note(land, 8, .4, .13, .35);
                s.Noise(land, .5, .05, 7000, mode: Filter.High, decay: .15);
                s.Space(.35, .9);
                return s.Finish(2.3);
            }

            default:
                return [];
        }
    }

    internal enum Filter { Band, High, Low }

    private sealed class Synth(SoundVoice voice, double speed)
    {
        private readonly float[] _l = new float[Rate * 3];
        private readonly float[] _r = new float[Rate * 3];
        private readonly Random _random = new(7);

        // Spacing between notes follows the Animation speed setting.
        public double T(double seconds) => seconds / speed;

        // A step of the theme's pentatonic scale: 0 is the root (C5 in the default key), 5 the octave above.
        public double Pitch(int degree)
        {
            int[] steps = [0, 2, 4, 7, 9];
            var octave = (int)Math.Floor(degree / 5d);
            var semitones = steps[degree - octave * 5] + 12 * octave + voice.Key;
            return 523.25 * Math.Pow(2, semitones / 12d);
        }

        public void Note(double at, int degree, double decay, double amp, double pan = 0) =>
            Tone(at, Pitch(degree), decay, amp, pan, timbre: voice.Timbre);

        // The key-press "thock" under every click: a noise transient, a falling click and a low thump.
        public void Thock(double at, double amp, double pitch = 1)
        {
            Noise(at, .004, .55 * amp, 3500 * pitch, mode: Filter.High, decay: .0012);
            Tone(at, 1500 * pitch, .011, .42 * amp, glideTo: 780 * pitch, glideTime: .008);
            Tone(at, 260 * pitch, .02, .6 * amp, glideTo: 105 * pitch, glideTime: .012);
        }

        // A tone with an exponential decay. With glideTo it starts at freq and slides there, as in a drum hit.
        public void Tone(double at, double freq, double decay, double amp, double pan = 0, double glideTo = 0,
            double glideTime = .02, double attack = .0015, Timbre? timbre = null)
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
                var x = (float)(amp * env * Wave(timbre, phase, t, decay));
                _l[start + i] += x * gl;
                _r[start + i] += x * gr;
            }
        }

        private static double Wave(Timbre? timbre, double p, double t, double d) => timbre switch
        {
            Timbre.Glass => Math.Sin(p) + .35 * Math.Sin(2 * p) * Math.Exp(-t / (d * .5)) + .12 * Math.Sin(3 * p) * Math.Exp(-t / (d * .3)),
            // Inharmonic partials, like a struck metal bar.
            Timbre.Bell => Math.Sin(p) + .45 * Math.Sin(2.76 * p) * Math.Exp(-t / (d * .45)) +
                           .22 * Math.Sin(5.4 * p) * Math.Exp(-t / (d * .25)) + .08 * Math.Sin(8.93 * p) * Math.Exp(-t / (d * .12)),
            Timbre.Wood => Math.Sin(p) + .3 * Math.Sin(4 * p) * Math.Exp(-t / (d * .15)) + .1 * Math.Sin(10 * p) * Math.Exp(-t / (d * .05)),
            Timbre.Chip => .8 * (Math.Sin(p) + Math.Sin(3 * p) / 3 + Math.Sin(5 * p) / 5 + Math.Sin(7 * p) / 7),
            _ => Math.Sin(p)
        };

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

        // A small room: parallel comb filters into allpass filters, with different lengths for each ear.
        public void Space(double wet, double size)
        {
            var dryL = (float[])_l.Clone();
            var dryR = (float[])_r.Clone();
            Room(dryL, _l, wet, size, 0);
            Room(dryR, _r, wet, size, 23);
        }

        private static void Room(float[] dry, float[] output, double wet, double size, int spread)
        {
            int[] combs = [1116, 1188, 1277, 1356];
            int[] allpasses = [556, 441];
            var feedback = .7 + .14 * size;
            var sum = new float[dry.Length];
            foreach (var length in combs)
            {
                var line = new float[length + spread];
                float low = 0;
                for (int i = 0, j = 0; i < dry.Length; i++, j = (j + 1) % line.Length)
                {
                    var y = line[j];
                    low = y * .75f + low * .25f; // damping: highs die away first
                    line[j] = dry[i] * .25f + low * (float)feedback;
                    sum[i] += y;
                }
            }
            foreach (var length in allpasses)
            {
                var line = new float[length + spread];
                for (int i = 0, j = 0; i < sum.Length; i++, j = (j + 1) % line.Length)
                {
                    var y = line[j];
                    line[j] = sum[i] + y * .5f;
                    sum[i] = y - sum[i] * .5f;
                }
            }
            for (var i = 0; i < output.Length; i++)
                output[i] += (float)(sum[i] * wet);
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
