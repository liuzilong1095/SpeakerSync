namespace SpeakerSync.Core.Audio;

/// <summary>
/// 单个扬声器的声道输出模式：决定该设备最终播放立体声源的哪一路内容。
/// 输出始终是 48 kHz / 16-bit / 立体声（两路物理输出口都会发声），只是内容做声道映射。
/// </summary>
public enum OutputChannelMode
{
    /// <summary>原样输出立体声左右声道。</summary>
    Stereo = 0,

    /// <summary>两路输出口都播放左声道。</summary>
    Left = 1,

    /// <summary>两路输出口都播放右声道。</summary>
    Right = 2,

    /// <summary>左右声道按 0.5 混合为单声道，两路输出口同时播放。</summary>
    Mono = 3,
}
