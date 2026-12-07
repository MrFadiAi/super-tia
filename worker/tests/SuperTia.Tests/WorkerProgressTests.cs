using System.Text.Json;
using SuperTia.Contracts;
using Xunit;

public class WorkerProgressTests
{
    private static readonly JsonSerializerOptions Camel = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    [Fact]
    public void IsProgressLine_Matches_The_Wire_Prefix()
    {
        Assert.True(WorkerProgress.IsProgressLine("{\"type\":\"progress\",\"done\":1}"));
        Assert.False(WorkerProgress.IsProgressLine("{\"success\":true,\"payload\":\"{}\"}"));
        Assert.False(WorkerProgress.IsProgressLine(null));
        Assert.False(WorkerProgress.IsProgressLine(""));
        // a response payload that merely CONTAINS the text is not a progress line
        Assert.False(WorkerProgress.IsProgressLine("{\"payload\":\"{\\\"type\\\":\\\"progress\\\"}\"}"));
    }

    [Fact]
    public void Wire_Line_Round_Trips_With_CamelCase_Options()
    {
        var line = WorkerProgressWire.Line(47, 162, "block 47/162: FC_VERWERK_RTC");
        Assert.StartsWith(WorkerProgress.LinePrefix, line);
        Assert.True(WorkerProgress.IsProgressLine(line));

        var back = JsonSerializer.Deserialize<WorkerProgress>(line, Camel);
        Assert.NotNull(back);
        Assert.Equal("progress", back!.Type);
        Assert.Equal(47, back.Done);
        Assert.Equal(162, back.Total);
        Assert.Equal("block 47/162: FC_VERWERK_RTC", back.Message);
    }

    [Fact]
    public void Wire_Line_Omits_Null_Fields()
    {
        var line = WorkerProgressWire.Line(3, null, null);
        Assert.DoesNotContain("total", line);
        Assert.DoesNotContain("message", line);
        Assert.Contains("\"done\":3", line);
    }

    [Fact]
    public void JsonString_Escapes_Quotes_And_Controls()
    {
        Assert.Equal("\"say \\\"hi\\\"\"", WorkerProgressWire.JsonString("say \"hi\""));
        Assert.Equal("\"a\\nb\"", WorkerProgressWire.JsonString("a\nb"));
        Assert.Equal("\"tab\\there\"", WorkerProgressWire.JsonString("tab\there"));
        Assert.Contains("\\u0001", WorkerProgressWire.JsonString("x\u0001y"));
        Assert.Equal("\"plain\"", WorkerProgressWire.JsonString("plain"));
    }

    [Fact]
    public void Throttle_First_Always_Then_EveryN()
    {
        var t = new WorkerProgressThrottle(everyN: 10, minInterval: TimeSpan.FromHours(1), now: () => new DateTime(2026, 1, 1));
        Assert.True(t.ShouldEmit(1));   // first always
        Assert.False(t.ShouldEmit(2));  // below gap
        Assert.False(t.ShouldEmit(9));
        Assert.True(t.ShouldEmit(11));  // gap of 10 reached
        Assert.False(t.ShouldEmit(12));
        Assert.False(t.ShouldEmit(1));  // regression ignored
        Assert.True(t.ShouldEmit(21));  // next gap
    }

    [Fact]
    public void Throttle_Time_Interval_Emits_Even_Below_Gap()
    {
        var now = new DateTime(2026, 1, 1);
        var t = new WorkerProgressThrottle(everyN: 100, minInterval: TimeSpan.FromMilliseconds(500), now: () => now);
        Assert.True(t.ShouldEmit(1));
        now += TimeSpan.FromMilliseconds(400);
        Assert.False(t.ShouldEmit(2));  // too soon
        now += TimeSpan.FromMilliseconds(200); // 600 ms since last emit
        Assert.True(t.ShouldEmit(3));   // interval reached
    }
}
