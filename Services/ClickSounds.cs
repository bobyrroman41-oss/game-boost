using System.Runtime.InteropServices;

namespace GameBoost.Services;

public static class ClickSounds
{
    private static byte[]? _alive;

    public static void Play(string? id)
    {
        var wav = id switch
        {
            "tone" => Tone(740, 70, 0.22),
            "pulse" => Join(Tone(520, 40, 0.2), Silence(18), Tone(880, 50, 0.18)),
            "click" => Noise(36, 0.28),
            _ => null
        };

        if (wav is null)
        {
            return;
        }

        _alive = wav;
        PlaySound(_alive, IntPtr.Zero, SndAsync | SndMemory | SndNoDefault);
    }

    private static byte[] Noise(int ms, double amp)
    {
        const int rate = 22050;
        var count = rate * ms / 1000;
        var pcm = new byte[count * 2];
        var random = new Random(7);
        for (var i = 0; i < count; i++)
        {
            var env = 1d - (i / (double)count);
            var sample = (short)((random.NextDouble() * 2 - 1) * amp * env * env * short.MaxValue);
            Write(pcm, i, sample);
        }

        return Wrap(pcm, rate);
    }

    private static byte[] Tone(double freq, int ms, double amp)
    {
        const int rate = 22050;
        var count = Math.Max(1, rate * ms / 1000);
        var pcm = new byte[count * 2];
        for (var i = 0; i < count; i++)
        {
            var env = 1d - (i / (double)count);
            var sample = (short)(Math.Sin(2 * Math.PI * freq * i / rate) * amp * env * env * short.MaxValue);
            Write(pcm, i, sample);
        }

        return Wrap(pcm, rate);
    }

    private static byte[] Silence(int ms)
    {
        const int rate = 22050;
        var count = Math.Max(1, rate * ms / 1000);
        return Wrap(new byte[count * 2], rate);
    }

    private static byte[] Join(params byte[][] parts)
    {
        var pcm = new List<byte>();
        foreach (var part in parts)
        {
            pcm.AddRange(part.AsSpan(44).ToArray());
        }

        return Wrap(pcm.ToArray(), 22050);
    }

    private static void Write(byte[] pcm, int index, short sample)
    {
        pcm[index * 2] = (byte)(sample & 0xFF);
        pcm[index * 2 + 1] = (byte)((sample >> 8) & 0xFF);
    }

    private static byte[] Wrap(byte[] pcm, int rate)
    {
        var wav = new byte[44 + pcm.Length];
        wav[0] = (byte)'R';
        wav[1] = (byte)'I';
        wav[2] = (byte)'F';
        wav[3] = (byte)'F';
        WriteInt(wav, 4, wav.Length - 8);
        wav[8] = (byte)'W';
        wav[9] = (byte)'A';
        wav[10] = (byte)'V';
        wav[11] = (byte)'E';
        wav[12] = (byte)'f';
        wav[13] = (byte)'m';
        wav[14] = (byte)'t';
        wav[15] = (byte)' ';
        WriteInt(wav, 16, 16);
        wav[20] = 1;
        wav[22] = 1;
        WriteInt(wav, 24, rate);
        WriteInt(wav, 28, rate * 2);
        wav[32] = 2;
        wav[34] = 16;
        wav[36] = (byte)'d';
        wav[37] = (byte)'a';
        wav[38] = (byte)'t';
        wav[39] = (byte)'a';
        WriteInt(wav, 40, pcm.Length);
        Buffer.BlockCopy(pcm, 0, wav, 44, pcm.Length);
        return wav;
    }

    private static void WriteInt(byte[] buffer, int offset, int value)
    {
        buffer[offset] = (byte)value;
        buffer[offset + 1] = (byte)(value >> 8);
        buffer[offset + 2] = (byte)(value >> 16);
        buffer[offset + 3] = (byte)(value >> 24);
    }

    private const uint SndAsync = 0x0001;
    private const uint SndNoDefault = 0x0002;
    private const uint SndMemory = 0x0004;

    [DllImport("winmm.dll", SetLastError = true)]
    private static extern bool PlaySound(byte[] sound, IntPtr module, uint flags);
}
