using SpeakerSync.Core.Audio;

namespace SpeakerSync.Tests;

public class PcmRingBufferTests
{
    [Fact]
    public void WriteAndRead_PreserveFramesAcrossWrapAround()
    {
        var ring = new PcmRingBuffer(10);
        short[] first = Enumerable.Range(0, 8 * 2).Select(i => (short)i).ToArray();
        short[] second = Enumerable.Range(100, 6 * 2).Select(i => (short)i).ToArray();

        Assert.Equal(8, ring.Write(first, 8));
        Assert.Equal(8, ring.CountFrames);

        var read1 = new short[5 * 2];
        Assert.Equal(5, ring.Read(read1, 5));
        Assert.Equal(first.AsSpan(0, 10).ToArray(), read1);

        // 此时写指针在尾部且空间足够；继续写使数据跨越缓冲区末尾
        Assert.Equal(6, ring.Write(second, 6));
        Assert.Equal(9, ring.CountFrames);

        var read2 = new short[9 * 2];
        Assert.Equal(9, ring.Read(read2, 9));
        Assert.Equal(first.AsSpan(10, 6).ToArray(), read2.AsSpan(0, 6).ToArray());
        Assert.Equal(second, read2.AsSpan(6, 12).ToArray());
        Assert.Equal(0, ring.CountFrames);
    }

    [Fact]
    public void Write_DropsNewFramesWhenFullByDefault()
    {
        var ring = new PcmRingBuffer(4);
        var data = Enumerable.Range(0, 6 * 2).Select(i => (short)i).ToArray();

        Assert.Equal(4, ring.Write(data, 6));
        Assert.Equal(2, ring.DroppedFrames);
        var dest = new short[4 * 2];
        Assert.Equal(4, ring.Read(dest, 4));
        Assert.Equal(data.AsSpan(0, 8).ToArray(), dest);
    }

    [Fact]
    public void OverwriteOldest_KeepsMostRecentFrames()
    {
        var ring = new PcmRingBuffer(4, overwriteOldest: true);
        var data = Enumerable.Range(0, 6 * 2).Select(i => (short)i).ToArray();

        Assert.Equal(4, ring.Write(data, 6));
        var dest = new short[4 * 2];
        Assert.Equal(4, ring.Read(dest, 4));
        Assert.Equal(data.AsSpan(4, 8).ToArray(), dest);
    }

    [Fact]
    public void CopyLatest_ReturnsLastFramesWithoutConsuming()
    {
        var ring = new PcmRingBuffer(8);
        var data = Enumerable.Range(0, 6 * 2).Select(i => (short)i).ToArray();
        ring.Write(data, 6);

        var latest = new short[3 * 2];
        Assert.True(ring.CopyLatest(latest, 3));
        Assert.Equal(data.AsSpan(6, 6).ToArray(), latest);
        Assert.Equal(6, ring.CountFrames);

        var tooMany = new short[7 * 2];
        Assert.False(ring.CopyLatest(tooMany, 7));
    }
}
