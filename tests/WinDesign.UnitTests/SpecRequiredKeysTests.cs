using WinDesign.Contracts.Equipment;

namespace WinDesign.UnitTests;

/// <summary>必填参数名快照的序列化容错：只保留非空、去重、坏 JSON 不抛异常。</summary>
public class SpecRequiredKeysTests
{
    [Fact]
    public void SerializeAndParse_RoundTripsTrimmedDistinctKeys()
    {
        var json = SpecRequiredKeys.Serialize(new[] { " 量程 ", "量程", "输出信号", "", null! });

        Assert.NotNull(json);
        Assert.Equal(new[] { "量程", "输出信号" }, SpecRequiredKeys.Parse(json));
    }

    [Fact]
    public void Parse_InvalidOrNonArray_ReturnsEmpty()
    {
        Assert.Empty(SpecRequiredKeys.Parse(null));
        Assert.Empty(SpecRequiredKeys.Parse("not-json"));
        Assert.Empty(SpecRequiredKeys.Parse("{\"key\":\"value\"}"));
        Assert.Equal(new[] { "ok" }, SpecRequiredKeys.Parse("[\"ok\", 1, null]"));
    }

    [Fact]
    public void Serialize_EmptyOrNull_ReturnsNull()
    {
        Assert.Null(SpecRequiredKeys.Serialize(null));
        Assert.Null(SpecRequiredKeys.Serialize(Array.Empty<string>()));
        Assert.Null(SpecRequiredKeys.Serialize(new[] { " ", "" }));
    }
}
