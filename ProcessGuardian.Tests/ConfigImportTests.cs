using ProcessGuardian;
using Xunit;

namespace ProcessGuardian.Tests;

public class ConfigImportTests
{
    [Fact]
    public void ParsesExportedFormat()
    {
        const string json = """
        {
          "version": "1.6.1",
          "slots": [ { "path": "C:\\a.exe", "args": "-x" }, { "path": "C:\\b.exe" } ],
          "monitoringInterval": 5,
          "memoryThresholdMB": 4096,
          "webhookUrl": "https://example.invalid/hook",
          "useWindowsEventLog": true,
          "useHangDetection": false
        }
        """;

        var config = ConfigImport.Parse(json);

        Assert.NotNull(config.Slots);
        Assert.Equal(2, config.Slots!.Count);
        Assert.Equal(@"C:\a.exe", config.Slots[0].Path);
        Assert.Equal("-x", config.Slots[0].Args);
        Assert.Equal("", config.Slots[1].Args);
        Assert.Equal(5, config.MonitoringIntervalSec);
        Assert.Equal(4096, config.MemoryThresholdMB);
        Assert.Equal("https://example.invalid/hook", config.WebhookUrl);
        Assert.True(config.UseWindowsEventLog);
        Assert.False(config.UseHangDetection);
    }

    [Fact]
    public void MissingKeys_AreNull_SoCurrentValuesAreKept()
    {
        var config = ConfigImport.Parse("{}");
        Assert.Null(config.Slots);
        Assert.Null(config.MonitoringIntervalSec);
        Assert.Null(config.MemoryThresholdMB);
        Assert.Null(config.WebhookUrl);
        Assert.Null(config.UseWindowsEventLog);
        Assert.Null(config.UseHangDetection);
    }

    [Theory]
    [InlineData(0, 1)]     // Task.Delay(0) → 바쁜 루프
    [InlineData(-1, 1)]    // Task.Delay(-1) → 무한 대기(감시 정지)
    [InlineData(-5, 1)]    // Task.Delay(음수) → 예외로 감시 루프 종료
    [InlineData(3600, 60)]
    public void Interval_IsClampedToUiRange(int input, int expected)
    {
        var config = ConfigImport.Parse($$"""{ "monitoringInterval": {{input}} }""");
        Assert.Equal(expected, config.MonitoringIntervalSec);
    }

    [Theory]
    [InlineData(100, 512)]
    [InlineData(999999, 16384)]
    public void MemoryThreshold_IsClampedToUiRange(int input, int expected)
    {
        var config = ConfigImport.Parse($$"""{ "memoryThresholdMB": {{input}} }""");
        Assert.Equal(expected, config.MemoryThresholdMB);
    }

    [Theory]
    [InlineData("""{ "slots": [ { "path": "C:\\a.exe" }, { "args": "-x" } ] }""")]   // 두 번째 슬롯 path 누락
    [InlineData("""{ "slots": [ { "path": 3 } ] }""")]
    [InlineData("""{ "slots": [ { "path": "C:\\a.exe", "args": 1 } ] }""")]
    [InlineData("""{ "slots": {} }""")]
    [InlineData("""{ "monitoringInterval": "5" }""")]
    [InlineData("""{ "monitoringInterval": 1.5 }""")]
    [InlineData("""{ "useHangDetection": "yes" }""")]
    [InlineData("""{ "webhookUrl": 1 }""")]
    [InlineData("""[]""")]
    [InlineData("""not json""")]
    public void InvalidFile_ThrowsFormatException_BeforeAnyStateChange(string json)
    {
        // 회귀: 예전에는 기존 슬롯을 지운 뒤 항목을 읽다가 KeyNotFoundException 등으로 중단돼
        // 슬롯이 일부만 남았다. 이제 파일 전체를 먼저 검증한다.
        Assert.Throws<FormatException>(() => ConfigImport.Parse(json));
    }

    [Fact]
    public void NullWebhookAndArgs_AreTreatedAsEmpty()
    {
        var config = ConfigImport.Parse("""{ "webhookUrl": null, "slots": [ { "path": "C:\\a.exe", "args": null } ] }""");
        Assert.Equal("", config.WebhookUrl);
        Assert.Equal("", config.Slots![0].Args);
    }
}
