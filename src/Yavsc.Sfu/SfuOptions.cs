namespace Yavsc.Sfu;

public sealed class SfuOptions
{
    public const string SectionName = "Sfu";
    public string SharedSecret { get; set; } = "";
    public int MaxRooms { get; set; } = 128;
    public int MaxParticipantsPerRoom { get; set; } = 8;
    public string[] StunUrls { get; set; } = [];
    public int SessionTimeoutSeconds { get; set; } = 3600;
    public string[] AllowedOrigins { get; set; } = [];
    public int IcePortStart { get; set; } = 20000;
    public int IcePortEnd { get; set; } = 20100;

    public IReadOnlyList<string> GetValidationFailures()
    {
        List<string> failures = [];
        if (SharedSecret is not { Length: >= 32 })
            failures.Add(
                $"Sfu:SharedSecret has {SharedSecret?.Length ?? 0} characters; " +
                "at least 32 are required. Set Sfu__SharedSecret or use the VS Code input 'yavscSfuSecret'.");
        if (MaxRooms is not (> 0 and <= 10000))
            failures.Add($"Sfu:MaxRooms is {MaxRooms}; expected a value from 1 to 10000.");
        if (MaxParticipantsPerRoom is not (>= 3 and <= 16))
            failures.Add(
                $"Sfu:MaxParticipantsPerRoom is {MaxParticipantsPerRoom}; expected a value from 3 to 16.");
        if (SessionTimeoutSeconds is not (>= 60 and <= 86400))
            failures.Add(
                $"Sfu:SessionTimeoutSeconds is {SessionTimeoutSeconds}; expected a value from 60 to 86400.");
        if (IcePortStart <= 0 || IcePortEnd > 65535 || IcePortStart % 2 != 0 ||
            IcePortEnd - IcePortStart < 2)
            failures.Add(
                $"Sfu ICE port range is {IcePortStart}-{IcePortEnd}; expected an even start and a range of at least two valid UDP ports.");
        return failures;
    }
}

public static class SfuConstants
{
    public const int MaximumSdpBytes = 64 * 1024;
}
