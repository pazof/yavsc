using Yavsc.Abstract.Updates;

namespace Yavsc.Api.Test;

[Trait("Category", "non-reg")]
public sealed class ApplicationSemanticVersionTests
{
    [Theory]
    [InlineData("1.0.8-rc38", "1.0.8", -1)]
    [InlineData("1.0.8-rc10", "1.0.8-rc2", 1)]
    [InlineData("1.0.9", "1.0.8", 1)]
    [InlineData("1.1.0-feat-calls.1+hash", "1.1.0-feat-calls.1", 0)]
    public void Compares_semantic_versions(string left, string right, int expected)
    {
        Assert.True(ApplicationSemanticVersion.TryParse(left, out var leftVersion));
        Assert.True(ApplicationSemanticVersion.TryParse(right, out var rightVersion));

        Assert.Equal(expected, leftVersion.CompareTo(rightVersion) switch
        {
            < 0 => -1,
            > 0 => 1,
            _ => 0
        });
    }
}
