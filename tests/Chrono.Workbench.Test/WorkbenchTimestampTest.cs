using Chrono.Workbench.Persistence;
using FluentAssertions;
using Xunit;

namespace Chrono.Workbench.Test;

public sealed class WorkbenchTimestampTest
{
    [Theory]
    [InlineData("2024-02-29T23:59Z", "2024-02-29T23:59:00.0000000+00:00")]
    [InlineData("2024-03-01T00:00:00.0000010+01:30", "2024-02-29T22:30:00.0000010+00:00")]
    [InlineData("1969-12-31T23:59:59.999999-01:00", "1970-01-01T00:59:59.9999990+00:00")]
    public void NormalizesExplicitOffsetsWithoutLosingMicroseconds(string text, string expected)
    {
        WorkbenchTimestamp.TryParse(text, out var utc).Should().BeTrue();
        utc.ToString("O").Should().Be(expected);
    }

    [Theory]
    [InlineData("2024-02-29T23:59:00")]
    [InlineData("2024-02-29T23:59:00.Z")]
    [InlineData("2024-02-29T23:59:00.0000001Z")]
    [InlineData("2024-02-29T23:59:00.00000001+01:00")]
    [InlineData("2023-02-29T23:59:00Z")]
    [InlineData("0001-01-01T00:00:00+01:00")]
    public void RejectsInvalidAndInexactInstants(string text)
    {
        WorkbenchTimestamp.TryParse(text, out _).Should().BeFalse();
    }
}
