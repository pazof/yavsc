#nullable enable

namespace Yavsc.Settings;

public sealed class AudioVideoCallOptions
{
    public const string SectionName = "AudioVideoCalls";

    public bool Enabled { get; set; }
    public bool EnableLanCalls { get; set; }
    public bool EnableGroupCalls { get; set; }
    public int MaxGroupParticipants { get; set; } = 8;
    public string? SfuServiceUrl { get; set; }
    public string? SfuSharedSecret { get; set; }
    public int SfuAccessLifetimeMinutes { get; set; } = 5;
    public string[] StunUrls { get; set; } = [];
    public string[] TurnUrls { get; set; } = [];
    public string? TurnSharedSecret { get; set; }
}
