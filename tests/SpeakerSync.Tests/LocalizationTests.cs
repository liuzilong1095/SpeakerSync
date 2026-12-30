using NAudio.Wave;
using SpeakerSync.Core.Devices;
using SpeakerSync.Core.Localization;
using SpeakerSync.Core.Sources;

namespace SpeakerSync.Tests;

public class LocalizationTests
{
    [Fact]
    public void SetLanguage_SwitchesStringsAndRaisesEvent()
    {
        AppLanguage original = Loc.Current;
        int raised = 0;
        Action handler = () => raised++;
        Loc.LanguageChanged += handler;
        try
        {
            Loc.SetLanguage(AppLanguage.Chinese);
            Assert.Equal("就绪", Loc.StatusReady);
            Assert.Equal("已选 2 / 共 3", Loc.SelectedCount(2, 3));
            Assert.False(Loc.IsEnglish);

            raised = 0;
            Loc.SetLanguage(AppLanguage.English);
            Assert.Equal(1, raised);
            Assert.True(Loc.IsEnglish);
            Assert.Equal("Ready", Loc.StatusReady);
            Assert.Equal("Selected 2 / 3", Loc.SelectedCount(2, 3));
            Assert.Equal("In sync · buffer 94 ms · corr +5 ppm", Loc.CardSyncStatus(94, "+5 ppm"));
            Assert.Equal("Left channel: both output ports play the left channel — ideal for a speaker placed on the left.", Loc.HintLeft);

            // 切换到相同语言不应重复触发事件
            Loc.SetLanguage(AppLanguage.English);
            Assert.Equal(1, raised);
        }
        finally
        {
            Loc.LanguageChanged -= handler;
            Loc.SetLanguage(original);
        }
    }

    [Fact]
    public void CoreLabels_FollowCurrentLanguage()
    {
        AppLanguage original = Loc.Current;
        string? wav = null;
        try
        {
            wav = Path.Combine(Path.GetTempPath(), "SpeakerSyncLoc_" + Guid.NewGuid().ToString("N") + ".wav");
            using (var writer = new WaveFileWriter(wav, new WaveFormat(44100, 16, 2)))
            {
                writer.WriteSamples(new short[44100 * 2], 0, 4410);
            }

            Loc.SetLanguage(AppLanguage.English);
            var headphones = new DeviceInfo { Id = "d1", Name = "Test", AdapterName = "Adapter", Kind = DeviceKind.Headphones };
            Assert.Equal("Headphones", headphones.KindLabel);
            using (var tone = new TestToneSource())
            {
                Assert.Equal("Built-in Test Tone", tone.Name);
                Assert.Equal("440 Hz sine · stereo · 48 kHz", tone.Detail);
            }
            using (var file = new AudioFileSource(wav))
            {
                Assert.Contains("Stereo", file.Detail);
                Assert.DoesNotContain("立体声", file.Detail);
            }

            Loc.SetLanguage(AppLanguage.Chinese);
            Assert.Equal("耳机", headphones.KindLabel);
            using (var tone = new TestToneSource())
            {
                Assert.Equal("内置测试音", tone.Name);
            }
            using (var file = new AudioFileSource(wav))
            {
                Assert.Contains("立体声", file.Detail);
            }
        }
        finally
        {
            Loc.SetLanguage(original);
            if (wav != null)
            {
                try { File.Delete(wav); } catch { }
            }
        }
    }

    [Fact]
    public void DetectSystemLanguage_ReturnsDefinedLanguage()
    {
        AppLanguage detected = Loc.DetectSystemLanguage();
        Assert.True(Enum.IsDefined(detected));
    }
}
