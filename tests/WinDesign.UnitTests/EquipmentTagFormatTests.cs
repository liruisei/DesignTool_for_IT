using WinDesign.Contracts.Numbering;

namespace WinDesign.UnitTests;

public class EquipmentTagFormatTests
{
    private static NumberingSegmentDto Seg(
        int order,
        string source,
        string separator,
        int length,
        string? fixedText = null) =>
        new(Guid.Empty, order, source, separator, length, fixedText);

    private static readonly NumberingSegmentDto[] FourSegments =
    {
        Seg(1, NumberingFields.UnitCode, "-", 4),
        Seg(2, NumberingFields.EquipmentTypeCode, "-", 10),
        Seg(3, NumberingFields.Sequence, string.Empty, 5),
        Seg(4, NumberingFields.Suffix, string.Empty, 2)
    };

    [Fact]
    public void Compose_PadsSequence_AndJoinsFourSegments()
    {
        var values = new Dictionary<int, string?>
        {
            [1] = "1279",
            [2] = "SW-ACC",
            [3] = "7",
            [4] = "A"
        };

        var tag = EquipmentTagFormat.Compose(
            FourSegments,
            segment => values.GetValueOrDefault(segment.SortOrder));

        Assert.Equal("1279-SW-ACC-00007A", tag);
    }

    [Fact]
    public void Compose_ThreeSegments_NoSuffix()
    {
        var segments = new[]
        {
            Seg(1, NumberingFields.UnitCode, "-", 4),
            Seg(2, NumberingFields.EquipmentTypeCode, "-", 10),
            Seg(3, NumberingFields.Sequence, string.Empty, 5)
        };
        var values = new Dictionary<int, string?> { [1] = "1279", [2] = "ITC", [3] = "2" };

        var tag = EquipmentTagFormat.Compose(
            segments,
            segment => values.GetValueOrDefault(segment.SortOrder));

        Assert.Equal("1279-ITC-00002", tag);
    }

    [Fact]
    public void Compose_FiveSegments_WithAreaManualAndFixedText()
    {
        var segments = new[]
        {
            Seg(1, NumberingFields.UnitCode, "-", 4),
            Seg(2, NumberingFields.Area, "-", 4),
            Seg(3, NumberingFields.EquipmentTypeCode, "-", 10),
            Seg(4, NumberingFields.Sequence, "-", 3),
            Seg(5, NumberingFields.Suffix, string.Empty, 2)
        };
        var values = new Dictionary<int, string?>
        {
            [1] = "1279",
            [2] = "AR01",
            [3] = "ITC",
            [4] = "12",
            [5] = "B"
        };

        var tag = EquipmentTagFormat.Compose(
            segments,
            segment => values.GetValueOrDefault(segment.SortOrder));

        Assert.Equal("1279-AR01-ITC-012-B", tag);
    }

    [Fact]
    public void Parse_TypeCodeContainingSeparator_AndSequence()
    {
        var values = new Dictionary<int, string?>
        {
            [1] = "1279",
            [2] = "SW-ACC",
            [3] = "7",
            [4] = "A"
        };

        var result = EquipmentTagFormat.Parse(
            "1279-SW-ACC-00007A",
            FourSegments,
            segment => values.GetValueOrDefault(segment.SortOrder));

        Assert.True(result.IsValid, result.Error);
        Assert.Equal(new[] { "1279", "SW-ACC", "00007", "A" }, result.Values);
    }

    [Fact]
    public void Parse_WrongTypeCode_ReturnsSegmentError()
    {
        var values = new Dictionary<int, string?>
        {
            [1] = "1279",
            [2] = "SW-ACC",
            [3] = "7",
            [4] = "A"
        };

        var result = EquipmentTagFormat.Parse(
            "1279-SW-POE-00007A",
            FourSegments,
            segment => values.GetValueOrDefault(segment.SortOrder));

        Assert.False(result.IsValid);
        Assert.Contains("第 2 段", result.Error);
    }

    [Fact]
    public void Parse_NonNumericSequence_ReturnsError()
    {
        var values = new Dictionary<int, string?>
        {
            [1] = "1279",
            [2] = "SW-ACC",
            [3] = "7",
            [4] = string.Empty
        };

        var result = EquipmentTagFormat.Parse(
            "1279-SW-ACC-00A07",
            FourSegments,
            segment => values.GetValueOrDefault(segment.SortOrder));

        Assert.False(result.IsValid);
        Assert.Contains("顺序号必须为数字", result.Error);
    }

    [Fact]
    public void SplitAroundSequence_ReturnsPrefixAndSuffix()
    {
        var values = new Dictionary<int, string?>
        {
            [1] = "1279",
            [2] = "SW-ACC",
            [3] = "7",
            [4] = "A"
        };

        var ok = EquipmentTagFormat.TrySplitAroundSequence(
            FourSegments,
            segment => values.GetValueOrDefault(segment.SortOrder),
            out var prefix,
            out var suffix);

        Assert.True(ok);
        Assert.Equal("1279-SW-ACC-", prefix);
        Assert.Equal("A", suffix);
    }

    [Fact]
    public void Preview_UsesPlaceholdersAndFixedText()
    {
        var segments = new[]
        {
            Seg(1, NumberingFields.UnitCode, "-", 4),
            Seg(2, NumberingFields.FixedText, "-", 3, "ABC"),
            Seg(3, NumberingFields.Sequence, string.Empty, 4)
        };

        Assert.Equal("{装置编号}-ABC-XXXX", EquipmentTagFormat.ComposePreview(segments));
    }

    [Fact]
    public void ValidateRule_AcceptsThreeAndFiveSegments()
    {
        var three = new[]
        {
            Seg(1, NumberingFields.UnitCode, "-", 4),
            Seg(2, NumberingFields.EquipmentTypeCode, "-", 10),
            Seg(3, NumberingFields.Sequence, string.Empty, 5)
        };
        var five = new[]
        {
            Seg(1, NumberingFields.UnitCode, "-", 4),
            Seg(2, NumberingFields.Area, "-", 4),
            Seg(3, NumberingFields.EquipmentTypeCode, "-", 10),
            Seg(4, NumberingFields.Sequence, "-", 3),
            Seg(5, NumberingFields.Suffix, string.Empty, 2)
        };

        Assert.Null(EquipmentTagFormat.ValidateRule(three));
        Assert.Null(EquipmentTagFormat.ValidateRule(five));
    }

    [Fact]
    public void ValidateRule_RejectsDuplicateSequenceAndUnknownSource()
    {
        var duplicate = new[]
        {
            Seg(1, NumberingFields.Sequence, "-", 4),
            Seg(2, NumberingFields.Sequence, string.Empty, 4)
        };
        var unknown = new[] { Seg(1, "NoSuchSource", "-", 4) };

        Assert.Contains("重复", EquipmentTagFormat.ValidateRule(duplicate));
        Assert.Contains("来源无效", EquipmentTagFormat.ValidateRule(unknown));
    }

    [Fact]
    public void ValidateRule_RejectsManualWithoutSeparatorAndOverlongTotal()
    {
        var noSeparator = new[]
        {
            Seg(1, NumberingFields.Manual, string.Empty, 4),
            Seg(2, NumberingFields.Sequence, string.Empty, 4)
        };
        var overlong = new[]
        {
            Seg(1, NumberingFields.Manual, "-", 40),
            Seg(2, NumberingFields.Manual, "-", 40)
        };

        Assert.Contains("分隔符", EquipmentTagFormat.ValidateRule(noSeparator));
        Assert.Contains("最长", EquipmentTagFormat.ValidateRule(overlong));
    }

    [Fact]
    public void FormatSequence_PadsAndKeepsOverlong()
    {
        Assert.Equal("00007", EquipmentTagFormat.FormatSequence("7", 5));
        Assert.Equal("00007", EquipmentTagFormat.FormatSequence("00007", 5));
        Assert.Equal("000007", EquipmentTagFormat.FormatSequence("000007", 5));
    }
}
