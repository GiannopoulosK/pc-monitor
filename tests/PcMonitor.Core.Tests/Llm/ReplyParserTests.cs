using PcMonitor.Core.Hardware;
using PcMonitor.Core.Llm;

namespace PcMonitor.Core.Tests.Llm;

public class ReplyParserTests
{
    static readonly FanChannel[] Fans =
    {
        new("cpu_fan", "CPU Fan", FanKind.Motherboard, true),
        new("case1", "Case", FanKind.Motherboard, true),
    };

    static string Load(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Llm", "replies", name));

    [Fact]
    public void GoodReplyParses()
    {
        var o = ReplyParser.Parse(Load("good.json"), Fans);
        Assert.NotNull(o.Reply);
        Assert.Equal(2, o.Reply!.Curves.Count);
        Assert.Empty(o.Errors);
        Assert.Equal(3, o.Reply.Curves[0].Curve.Points.Count);
    }

    [Fact]
    public void UnknownFanDroppedRestKept()
    {
        var o = ReplyParser.Parse(Load("unknown-fan.json"), Fans);
        Assert.Single(o.Reply!.Curves);
        Assert.Contains(o.Errors, e => e.Contains("ghost"));
    }

    [Theory]
    [InlineData("duty-over-100.json")]
    [InlineData("zero-one-scale.json")]
    [InlineData("fahrenheit.json")]
    public void NonsenseRejected(string file)
    {
        var o = ReplyParser.Parse(Load(file), Fans);
        Assert.Null(o.Reply);
        Assert.NotEmpty(o.Errors);
    }

    [Fact]
    public void MalformedJsonRejected()
    {
        var o = ReplyParser.Parse("not json {", Fans);
        Assert.Null(o.Reply);
        Assert.NotEmpty(o.Errors);
    }

    [Fact]
    public void SingleCurveWithOnePointDropped()
    {
        var o = ReplyParser.Parse("""{"curves":[{"fanId":"cpu_fan","points":[{"tempC":40,"dutyPct":50}],"reason":"x"}]}""", Fans);
        Assert.Empty(o.Reply!.Curves);
        Assert.NotEmpty(o.Errors);
    }

    [Fact]
    public void SavedRealGemmaReplyParses()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Llm", "replies", "real-gemma.json");
        var o = ReplyParser.Parse(File.ReadAllText(path), LiveFans.Fans);
        Assert.NotNull(o.Reply);
    }
}
