using WinDesign.Contracts.SpecTemplates;

namespace WinDesign.UnitTests;

/// <summary>
/// 设计端模板匹配只做纯排序：精确匹配优先，其次仅专业、仅类型、通用；
/// 不适用的模板（专业或类型冲突）直接排除。
/// </summary>
public class SpecTemplateMatcherTests
{
    [Fact]
    public void Match_OrdersExactThenDisciplineThenTypeThenGeneric()
    {
        var templates = new[]
        {
            Template("TPL-GENERIC", null, null, sort: 1),
            Template("TPL-DISCIPLINE", "Instrument", null, sort: 2),
            Template("TPL-TYPE", null, "PT", sort: 3),
            Template("TPL-EXACT", "Instrument", "PT", sort: 4),
            Template("TPL-OTHER-DISCIPLINE", "Telecom", "PT"),
            Template("TPL-OTHER-TYPE", "Instrument", "TT")
        };

        var matched = SpecTemplateMatcher.Match(templates, "Instrument", "PT");

        Assert.Equal(
            new[] { "TPL-EXACT", "TPL-DISCIPLINE", "TPL-TYPE", "TPL-GENERIC" },
            matched.Select(x => x.Code));
    }

    [Fact]
    public void Match_WithoutEquipmentScope_ReturnsOnlyGeneric()
    {
        var templates = new[]
        {
            Template("TPL-GENERIC", null, null),
            Template("TPL-DISCIPLINE", "Instrument", null),
            Template("TPL-TYPE", null, "PT"),
            Template("TPL-EXACT", "Instrument", "PT")
        };

        var matched = SpecTemplateMatcher.Match(templates, null, null);

        Assert.Equal("TPL-GENERIC", Assert.Single(matched).Code);
    }

    [Fact]
    public void Match_SameRank_SortsBySortOrderThenCode()
    {
        var templates = new[]
        {
            Template("TPL-B", "Instrument", "PT", sort: 20),
            Template("TPL-C", "Instrument", "PT", sort: 10),
            Template("TPL-A", "Instrument", "PT", sort: 10)
        };

        var matched = SpecTemplateMatcher.Match(templates, "Instrument", "PT");

        Assert.Equal(new[] { "TPL-A", "TPL-C", "TPL-B" }, matched.Select(x => x.Code));
    }

    [Fact]
    public void Rank_ReturnsMinusOneForConflictingScope()
    {
        var template = Template("TPL-A", "Instrument", "PT");

        Assert.Equal(-1, SpecTemplateMatcher.Rank(template, "Telecom", "PT"));
        Assert.Equal(-1, SpecTemplateMatcher.Rank(template, "Instrument", "TT"));
        Assert.Equal(0, SpecTemplateMatcher.Rank(template, "instrument", "pt"));
    }

    private static SpecTemplateDto Template(
        string code,
        string? discipline,
        string? typeCode,
        int sort = 0) => new()
    {
        Id = Guid.NewGuid(),
        Code = code,
        Name = code,
        Discipline = discipline,
        EquipmentTypeCode = typeCode,
        IsActive = true,
        SortOrder = sort
    };
}
