using Microsoft.Extensions.Options;
using Yavsc.Sfu;

namespace Yavsc.Sfu.Tests;

[Trait("Category", "non-reg")]
public sealed class SfuOptionsTests
{
    [Fact]
    public void Defaults_are_valid_except_for_the_required_shared_secret()
    {
        var defaults = new SfuOptions();
        Assert.Empty(defaults.SharedSecret);
        Assert.InRange(defaults.MaxRooms, 1, 10000);
        Assert.InRange(defaults.MaxParticipantsPerRoom, 3, 16);
        Assert.InRange(defaults.SessionTimeoutSeconds, 60, 86400);
        Assert.True(defaults.IcePortStart > 0);
        Assert.True(defaults.IcePortStart % 2 == 0);
        Assert.True(defaults.IcePortEnd <= 65535);
        Assert.True(defaults.IcePortEnd - defaults.IcePortStart >= 2);
        var failures = defaults.GetValidationFailures();
        Assert.Single(failures);
        Assert.Contains("Sfu:SharedSecret has 0 characters", failures[0]);
    }

    [Theory]
    [InlineData(31)]
    [InlineData(32)]
    public void Shared_secret_validation_reports_only_invalid_length(int length)
    {
        var options = new SfuOptions { SharedSecret = new string('x', length) };
        Assert.Equal(length < 32, options.GetValidationFailures().Any(
            failure => failure.StartsWith("Sfu:SharedSecret")));
    }
}
