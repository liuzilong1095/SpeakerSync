using NAudio.CoreAudioApi;
using NAudio.Wave;
using SpeakerSync.Core.Audio;
using SpeakerSync.Core.Sources;

internal static class LoopSelfTest
{
    public static void Run(string defaultId, string defaultName)
    {
        using var loop = new LoopbackSource(defaultId, defaultName);
        Console.WriteLine($"Loopback source rate={loop.SourceSampleRate} ch={loop.SourceChannels} detail={loop.Detail}");
        loop.Failed += e => Console.WriteLine("LOOP FAILED: " + e);

        // 用普通 WasapiOut 直接在默认设备上播放 440Hz 正弦波
        using var enumerator = new MMDeviceEnumerator();
        using var device = enumerator.GetDevice(defaultId);
        var fmt = new WaveFormat(48000, 16, 2);
        var tone = new ToneProvider(fmt);
        using var player = new WasapiOut(device, AudioClientShareMode.Shared, true, 50);
        player.Init(tone);
        loop.Start();
        player.Play();
        var buf = new short[4800 * 2];
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 3000)
        {
            int got = loop.Read(buf, 0, 4800); // 100ms
            int peak = 0; double sum = 0;
            for (int i = 0; i < got * 2; i++) { int a = Math.Abs((int)buf[i]); if (a > peak) peak = a; sum += (double)buf[i] * buf[i]; }
            double rms = Math.Sqrt(sum / Math.Max(1, got * 2));
            Console.WriteLine($"t={sw.ElapsedMilliseconds,4}ms got={got} peak={peak} rms={rms:0.0}");
            Thread.Sleep(100);
        }
        player.Stop();
        loop.Stop();
    }

    private sealed class ToneProvider : IWaveProvider
    {
        private readonly WaveFormat _fmt;
        private double _phase;
        public ToneProvider(WaveFormat fmt) => _fmt = fmt;
        public WaveFormat WaveFormat => _fmt;
        public int Read(byte[] buffer, int offset, int count)
        {
            int frames = count / 4;
            for (int i = 0; i < frames; i++)
            {
                short s = (short)(Math.Sin(_phase) * 0.22 * 0.4 * 32767);
                _phase += 2 * Math.PI * 440 / 48000;
                buffer[offset + i * 4] = (byte)(s & 0xff); buffer[offset + i * 4 + 1] = (byte)(s >> 8);
                buffer[offset + i * 4 + 2] = (byte)(s & 0xff); buffer[offset + i * 4 + 3] = (byte)(s >> 8);
            }
            return count;
        }
    }
}
