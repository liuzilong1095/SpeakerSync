using SpeakerSync.Core.Audio;

namespace SpeakerSync.Tests;

public class SinkWaveProviderTests
{
    private const int Rate = PcmFormat.SampleRate;
    private const int TargetFrames = 4800; // 100 ms

    [Fact]
    public void Read_OutputsInputWithGainAndMetersPeak()
    {
        var ring = new PcmRingBuffer(48000);
        var input = new short[TargetFrames * 2];
        for (int f = 0; f < TargetFrames; f++)
        {
            short v = (short)(10000 * Math.Sin(2 * Math.PI * 440 * f / Rate));
            input[f * 2] = v;
            input[f * 2 + 1] = v;
        }
        ring.Write(input, TargetFrames);

        var provider = new SinkWaveProvider(ring, TargetFrames, gainLinear: 0.5f);
        var bytes = new byte[480 * 4];
        int totalRead = 0;
        int peak = 0;
        for (int i = 0; i < 10; i++)
        {
            Assert.Equal(bytes.Length, provider.Read(bytes, 0, bytes.Length));
            totalRead += 480;
            peak = Math.Max(peak, provider.ConsumePeak());
        }

        Assert.Equal(4800, totalRead);
        Assert.InRange(peak, 4900, 5050); // 10000 * 0.5
        Assert.Equal(0, provider.UnderrunFrames);
        Assert.Equal(0, provider.ConsumePeak()); // 读取后清零
    }

    [Fact]
    public void Read_ZeroFillsOnUnderrunAndRecovers()
    {
        var ring = new PcmRingBuffer(48000);
        var provider = new SinkWaveProvider(ring, TargetFrames);
        var bytes = new byte[480 * 4];

        Assert.Equal(bytes.Length, provider.Read(bytes, 0, bytes.Length));
        Assert.True(provider.UnderrunFrames > 0);
        Assert.All(bytes, b => Assert.Equal(0, b));

        var input = Enumerable.Repeat((short)5000, TargetFrames * 2).ToArray();
        ring.Write(input, TargetFrames);
        for (int i = 0; i < 10; i++) provider.Read(bytes, 0, bytes.Length);
        Assert.True(provider.ConsumePeak() > 4000);
    }

    [Theory]
    [InlineData(500.0)]   // 设备时钟快 500 ppm
    [InlineData(-400.0)]  // 设备时钟慢 400 ppm
    [InlineData(1500.0)]  // 明显偏快
    [InlineData(-1500.0)] // 明显偏慢
    public void Servo_KeepsBufferBoundedUnderClockDrift(double devicePpm)
    {
        const int seconds = 90;
        double deviceRate = Rate * (1.0 + devicePpm / 1_000_000.0);
        var ring = new PcmRingBuffer(TargetFrames + Rate);
        var provider = new SinkWaveProvider(ring, TargetFrames);

        // 预填充目标水位，并生成连续正弦波作为源数据
        int phaseIndex = 0;
        var prefill = new short[TargetFrames * 2];
        FillSine(prefill, ref phaseIndex);
        ring.Write(prefill, TargetFrames);

        var readBytes = new byte[64 * 4];
        double deviceFrameCredit = 0;
        double bufferSum = 0;
        int bufferSamples = 0;
        double ratioSum = 0;
        int ratioSamples = 0;

        for (int ms = 0; ms < seconds * 1000; ms++)
        {
            // 主时钟每毫秒喂入 48 帧
            var feed = new short[48 * 2];
            FillSine(feed, ref phaseIndex);
            ring.Write(feed, 48);

            // 设备每毫秒按自身时钟取走若干帧
            deviceFrameCredit += deviceRate / 1000.0;
            int want = (int)deviceFrameCredit;
            deviceFrameCredit -= want;
            while (want > 0)
            {
                int n = Math.Min(want, 64);
                provider.Read(readBytes, 0, n * 4);
                want -= n;
            }

            if (ms >= 15_000)
            {
                bufferSum += provider.BufferedFrames;
                bufferSamples++;
                ratioSum += provider.Ratio;
                ratioSamples++;
            }
        }

        double avgBufferMs = bufferSum / bufferSamples * 1000.0 / Rate;
        double avgRatio = ratioSum / ratioSamples;

        Assert.Equal(0, provider.UnderrunFrames);
        Assert.InRange(avgBufferMs, 80.0, 112.0); // 目标 100 ms，允许馈送节拍造成的约 ±10 ms 波动
        // ratio = 源帧/输出帧 ≈ 1 / (1 + drift)
        double expectedRatio = 1.0 / (1.0 + devicePpm / 1_000_000.0);
        Assert.InRange(avgRatio, expectedRatio - 0.00035, expectedRatio + 0.00035);
    }

    [Theory]
    [InlineData(OutputChannelMode.Stereo, 10000, -5000)]
    [InlineData(OutputChannelMode.Left, 10000, 10000)]
    [InlineData(OutputChannelMode.Right, -5000, -5000)]
    [InlineData(OutputChannelMode.Mono, 2500, 2500)]
    public void Read_MapsChannelsAccordingToChannelMode(OutputChannelMode mode, short expectedL, short expectedR)
    {
        var ring = new PcmRingBuffer(48000);
        var input = new short[TargetFrames * 2];
        for (int f = 0; f < TargetFrames; f++)
        {
            input[f * 2] = 10000;   // 左声道恒定 +10000
            input[f * 2 + 1] = -5000; // 右声道恒定 -5000
        }
        ring.Write(input, TargetFrames);

        var provider = new SinkWaveProvider(ring, TargetFrames) { Channel = mode };
        const int framesToRead = 4500; // 留出余量，避免读空环形缓冲触发欠载
        short[] output = ReadFrames(provider, framesToRead);

        // 跳过开头 240 帧淡入，检查中后段输出
        for (int f = 300; f < framesToRead; f++)
        {
            Assert.InRange(output[f * 2], expectedL - 30, expectedL + 30);
            Assert.InRange(output[f * 2 + 1], expectedR - 30, expectedR + 30);
        }
        Assert.Equal(0, provider.UnderrunFrames);
    }

    [Fact]
    public void Channel_CanSwitchLiveWithoutReopening()
    {
        var ring = new PcmRingBuffer(48000);
        var input = new short[TargetFrames * 2];
        for (int f = 0; f < TargetFrames; f++)
        {
            input[f * 2] = 10000;
            input[f * 2 + 1] = -5000;
        }
        ring.Write(input, TargetFrames);

        var provider = new SinkWaveProvider(ring, TargetFrames);
        short[] stereo = ReadFrames(provider, 480);
        Assert.InRange(stereo[400 * 2], 9970, 10030);
        Assert.InRange(stereo[400 * 2 + 1], -5030, -4970);

        provider.Channel = OutputChannelMode.Left;
        short[] left = ReadFrames(provider, 480);
        Assert.InRange(left[400 * 2], 9970, 10030);
        Assert.InRange(left[400 * 2 + 1], 9970, 10030);

        provider.Channel = OutputChannelMode.Right;
        short[] right = ReadFrames(provider, 480);
        Assert.InRange(right[400 * 2], -5030, -4970);
        Assert.InRange(right[400 * 2 + 1], -5030, -4970);
    }

    private static short[] ReadFrames(SinkWaveProvider provider, int frames)
    {
        const int chunkFrames = 480;
        var result = new short[frames * 2];
        var bytes = new byte[chunkFrames * PcmFormat.BytesPerFrame];
        int written = 0;
        while (written < frames)
        {
            int want = Math.Min(chunkFrames, frames - written);
            int byteCount = want * PcmFormat.BytesPerFrame;
            Assert.Equal(byteCount, provider.Read(bytes, 0, byteCount));
            for (int f = 0; f < want; f++)
            {
                result[(written + f) * 2] = BitConverter.ToInt16(bytes, f * 4);
                result[(written + f) * 2 + 1] = BitConverter.ToInt16(bytes, f * 4 + 2);
            }
            written += want;
        }
        return result;
    }

    private static void FillSine(short[] buffer, ref int phaseIndex)
    {
        int frames = buffer.Length / 2;
        for (int i = 0; i < frames; i++)
        {
            short v = (short)(8000 * Math.Sin(2 * Math.PI * 440 * phaseIndex / Rate));
            buffer[i * 2] = v;
            buffer[i * 2 + 1] = v;
            phaseIndex++;
        }
    }
}
