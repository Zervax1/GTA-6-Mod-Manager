using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Gta6ModManager.App;

// One stream that stays open for the life of the app. Writes are 16-bit stereo at 48 kHz.
// The mixer paces its writes, so a stream that runs dry while idle just goes quiet.
internal abstract class AudioOutput : IDisposable
{
    public const int Rate = UiSounds.Rate;

    public abstract void Write(short[] samples);
    public abstract void Dispose();

    public static AudioOutput? Open()
    {
        try
        {
            if (OperatingSystem.IsWindows()) return WaveOut.Start();
            if (OperatingSystem.IsLinux()) return PipeOutput.Start();
        }
        catch (Exception ex) { Debug.WriteLine(ex.Message); }
        return null;
    }

    // Linux: feeds raw samples to a sound server client. pacat is part of PulseAudio's utilities and also
    // works with pipewire-pulse. No event or notification role: desktops mute those with "System sounds",
    // and these are the app's own sounds, turned on in its settings.
    private sealed class PipeOutput(Process process) : AudioOutput
    {
        private readonly Stream _input = process.StandardInput.BaseStream;
        private byte[] _bytes = [];

        public static PipeOutput? Start()
        {
            (string File, string Args)[] players =
            [
                ("/usr/bin/pacat", $"--playback --raw --format=s16le --rate={Rate} --channels=2 --latency-msec=25 " +
                                   "--client-name=\"GTA6 Mod Manager\" --stream-name=\"UI sounds\""),
                ("/usr/bin/pw-cat", $"--playback --raw --format=s16 --rate={Rate} --channels=2 --latency=25ms -"),
                ("/usr/bin/aplay", $"-q -t raw -f S16_LE -r {Rate} -c 2 --buffer-time=40000 -")
            ];
            foreach (var (file, args) in players)
            {
                if (!File.Exists(file)) continue;
                var process = Process.Start(new ProcessStartInfo(file, args)
                {
                    RedirectStandardInput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                if (process == null) continue;
                // Underrun notices go to stderr. Read them so the pipe never fills up.
                process.ErrorDataReceived += (_, _) => { };
                process.BeginErrorReadLine();
                if (process.WaitForExit(60)) { process.Dispose(); continue; } // no server, bad flags
                return new PipeOutput(process);
            }
            return null;
        }

        public override void Write(short[] samples)
        {
            if (_bytes.Length != samples.Length * 2) _bytes = new byte[samples.Length * 2];
            Buffer.BlockCopy(samples, 0, _bytes, 0, _bytes.Length);
            _input.Write(_bytes);
            _input.Flush();
        }

        public override void Dispose()
        {
            try
            {
                _input.Dispose();
                if (!process.WaitForExit(200)) process.Kill();
            }
            catch (Exception ex) { Debug.WriteLine(ex.Message); }
            process.Dispose();
        }
    }

    // Windows: waveOut queues buffers and plays them in order. PlaySound cannot overlap two sounds.
    private sealed class WaveOut(IntPtr device) : AudioOutput
    {
        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        private struct WaveFormat
        {
            public ushort Tag, Channels;
            public uint SamplesPerSec, BytesPerSec;
            public ushort BlockAlign, BitsPerSample, Size;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WaveHeader
        {
            public IntPtr Data;
            public uint BufferLength, BytesRecorded;
            public IntPtr User;
            public uint Flags, Loops;
            public IntPtr Next, Reserved;
        }

        [DllImport("winmm.dll")] private static extern int waveOutOpen(out IntPtr device, uint id, ref WaveFormat format, IntPtr callback, IntPtr instance, uint flags);
        [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(IntPtr device, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(IntPtr device, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveOutWrite(IntPtr device, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveOutReset(IntPtr device);
        [DllImport("winmm.dll")] private static extern int waveOutClose(IntPtr device);

        private const uint Done = 1;
        private static readonly int HeaderSize = Marshal.SizeOf<WaveHeader>();
        private static readonly int FlagsOffset = (int)Marshal.OffsetOf<WaveHeader>(nameof(WaveHeader.Flags));
        private readonly Queue<IntPtr> _queued = new();

        public static WaveOut? Start()
        {
            var format = new WaveFormat
            {
                Tag = 1, Channels = 2, SamplesPerSec = Rate, BytesPerSec = Rate * 4, BlockAlign = 4, BitsPerSample = 16
            };
            return waveOutOpen(out var device, uint.MaxValue, ref format, IntPtr.Zero, IntPtr.Zero, 0) == 0
                ? new WaveOut(device) : null;
        }

        public override void Write(short[] samples)
        {
            Reclaim(false);
            // One allocation per chunk: the header, then the samples it points at.
            var bytes = samples.Length * 2;
            var block = Marshal.AllocHGlobal(HeaderSize + bytes);
            Marshal.Copy(samples, 0, block + HeaderSize, samples.Length);
            Marshal.StructureToPtr(new WaveHeader { Data = block + HeaderSize, BufferLength = (uint)bytes }, block, false);
            if (waveOutPrepareHeader(device, block, HeaderSize) != 0 || waveOutWrite(device, block, HeaderSize) != 0)
            {
                waveOutUnprepareHeader(device, block, HeaderSize);
                Marshal.FreeHGlobal(block);
                throw new IOException("waveOut rejected a buffer");
            }
            _queued.Enqueue(block);
        }

        // Buffers finish in order, so only the front of the queue needs checking.
        private void Reclaim(bool all)
        {
            while (_queued.TryPeek(out var block) && (all || (Marshal.ReadInt32(block, FlagsOffset) & Done) != 0))
            {
                waveOutUnprepareHeader(device, block, HeaderSize);
                Marshal.FreeHGlobal(_queued.Dequeue());
            }
        }

        public override void Dispose()
        {
            waveOutReset(device); // marks every queued buffer done
            Reclaim(true);
            waveOutClose(device);
        }
    }
}
