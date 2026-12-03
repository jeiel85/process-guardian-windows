using ProcessGuardian;
using Xunit;

namespace ProcessGuardian.Tests;

public class SettingsLimitsTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(3, 3)]
    [InlineData(61, 60)]
    public void Interval(int input, int expected) => Assert.Equal(expected, SettingsLimits.ClampIntervalSec(input));

    [Theory]
    [InlineData(-10, 0)]
    [InlineData(301, 300)]
    public void StartupDelay(int input, int expected) => Assert.Equal(expected, SettingsLimits.ClampStartupDelaySec(input));

    [Theory]
    [InlineData(0, 5)]
    [InlineData(1000, 300)]
    public void HangTimeout(int input, int expected) => Assert.Equal(expected, SettingsLimits.ClampHangTimeoutSec(input));

    [Theory]
    [InlineData(0, 512)]
    [InlineData(2048, 2048)]
    public void Memory(int input, int expected) => Assert.Equal(expected, SettingsLimits.ClampMemoryMB(input));
}
