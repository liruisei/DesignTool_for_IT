using System.Text;

namespace WinDesign.Contracts.Numbering;

/// <summary>编号规定可引用的段来源。存字符串常量，与数据库/JSON 兼容。</summary>
public static class NumberingFields
{
    public const string UnitCode = "UnitCode";
    public const string EquipmentTypeCode = "EquipmentTypeCode";
    public const string Discipline = "Discipline";
    public const string Area = "Area";
    public const string FixedText = "FixedText";
    public const string Manual = "Manual";
    public const string Sequence = "Sequence";
    public const string Suffix = "Suffix";

    public static IReadOnlyList<NumberingFieldOption> Options { get; } = new[]
    {
        new NumberingFieldOption(UnitCode, "装置编号", "{装置编号}"),
        new NumberingFieldOption(EquipmentTypeCode, "设备类型编码", "{设备类型编码}"),
        new NumberingFieldOption(Discipline, "专业", "{专业}"),
        new NumberingFieldOption(Area, "区域", "{区域}"),
        new NumberingFieldOption(FixedText, "固定文本", string.Empty),
        new NumberingFieldOption(Manual, "手动输入", "{手动}"),
        new NumberingFieldOption(Sequence, "顺序号", string.Empty),
        new NumberingFieldOption(Suffix, "后缀", "{后缀}")
    };

    public static string DisplayName(string? source) =>
        Options.FirstOrDefault(x => string.Equals(x.Code, source, StringComparison.Ordinal))?.Name
        ?? "（未设置）";

    /// <summary>预览占位符；顺序号由调用方按长度生成 X。</summary>
    public static string Placeholder(string? source) =>
        Options.FirstOrDefault(x => string.Equals(x.Code, source, StringComparison.Ordinal))?.Placeholder
        ?? string.Empty;

    public static bool IsKnown(string? source) =>
        Options.Any(x => string.Equals(x.Code, source, StringComparison.Ordinal));

    /// <summary>由设备上下文自动取值、只读展示的段。</summary>
    public static bool IsAutoSource(string? source) =>
        source is UnitCode or EquipmentTypeCode or Discipline or Area;

    /// <summary>由用户输入、可以在行内编辑的段。</summary>
    public static bool IsVariableSource(string? source) =>
        source is Manual or Sequence or Suffix;
}

public sealed record NumberingFieldOption(string Code, string Name, string Placeholder);

/// <summary>编号规定的一段。</summary>
public sealed record NumberingSegmentDto(
    Guid Id,
    int SortOrder,
    string Source,
    string Separator,
    int Length,
    string? FixedText);

/// <summary>项目级设备位号编号规定；未保存时 Id 为空。</summary>
public sealed record NumberingRuleDto(
    Guid Id,
    Guid ProjectId,
    IReadOnlyList<NumberingSegmentDto> Segments);

public sealed record UpsertNumberingSegmentRequest(
    Guid? Id,
    int SortOrder,
    string Source,
    string Separator,
    int Length,
    string? FixedText);

public sealed record UpsertNumberingRuleRequest(IReadOnlyList<UpsertNumberingSegmentRequest> Segments);

/// <summary>
/// 设备位号格式引擎：按有序段拼装、解析与校验。
/// 客户端和 API 共用，保证同一套口径。
/// </summary>
public static class EquipmentTagFormat
{
    public const int DefaultPrefixLength = 4;
    public const int DefaultTypeLength = 5;
    public const int DefaultSequenceLength = 4;
    public const int DefaultSuffixLength = 1;
    public const int MaxLength = 64;
    public const int MaxSegments = 8;
    public const int MaxSequenceLength = 12;

    public static int ClampLength(int length, int minimum = 1) =>
        Math.Clamp(length, minimum, MaxLength);

    /// <summary>按指定长度截断；不足长度时原样返回，不补空格。</summary>
    public static string Fit(string? value, int length)
    {
        if (string.IsNullOrWhiteSpace(value) || length <= 0)
        {
            return string.Empty;
        }

        var trimmed = value.Trim();
        return trimmed.Length > length ? trimmed[..length] : trimmed;
    }

    /// <summary>顺序号按位数左补零；超长时保留原值，由校验指出错误。</summary>
    public static string FormatSequence(string? value, int length)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var trimmed = value.Trim();
        if (length <= 0 || trimmed.Length >= length)
        {
            return trimmed;
        }

        return trimmed.PadLeft(length, '0');
    }

    public static string SequencePlaceholder(int sequenceLength) =>
        new('X', ClampLength(sequenceLength));

    /// <summary>默认四段：装置编号、设备类型、顺序号、后缀。</summary>
    public static IReadOnlyList<NumberingSegmentDto> CreateDefaultSegments() => new[]
    {
        new NumberingSegmentDto(Guid.Empty, 1, NumberingFields.UnitCode, "-", DefaultPrefixLength, null),
        new NumberingSegmentDto(Guid.Empty, 2, NumberingFields.EquipmentTypeCode, "-", DefaultTypeLength, null),
        new NumberingSegmentDto(Guid.Empty, 3, NumberingFields.Sequence, string.Empty, DefaultSequenceLength, null),
        new NumberingSegmentDto(Guid.Empty, 4, NumberingFields.Suffix, string.Empty, DefaultSuffixLength, null)
    };

    /// <summary>按段拼装位号；顺序号补零，其他段截断，最后一段的分隔符忽略。</summary>
    public static string Compose(
        IReadOnlyList<NumberingSegmentDto> segments,
        Func<NumberingSegmentDto, string?> valueOf)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            var raw = ResolveValue(segment, valueOf);
            var value = segment.Source == NumberingFields.Sequence
                ? FormatSequence(raw, segment.Length)
                : Fit(raw, segment.Length);

            sb.Append(value);
            if (i < segments.Count - 1)
            {
                sb.Append(segment.Separator ?? string.Empty);
            }
        }

        return sb.ToString();
    }

    /// <summary>管理端预览：自动段用字段名占位，顺序号用 X，固定文本显示原文。</summary>
    public static string ComposePreview(IReadOnlyList<NumberingSegmentDto> segments)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            var placeholder = segment.Source switch
            {
                NumberingFields.Sequence => SequencePlaceholder(segment.Length),
                NumberingFields.FixedText => segment.FixedText ?? string.Empty,
                _ => NumberingFields.Placeholder(segment.Source)
            };

            sb.Append(placeholder);
            if (i < segments.Count - 1)
            {
                sb.Append(segment.Separator ?? string.Empty);
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// 拆出顺序号前后的部分，供自动取号接口匹配已有位号。
    /// 顺序号段不存在时返回 false。
    /// </summary>
    public static bool TrySplitAroundSequence(
        IReadOnlyList<NumberingSegmentDto> segments,
        Func<NumberingSegmentDto, string?> valueOf,
        out string prefix,
        out string suffix)
    {
        prefix = string.Empty;
        suffix = string.Empty;

        var index = -1;
        for (var i = 0; i < segments.Count; i++)
        {
            if (segments[i].Source == NumberingFields.Sequence)
            {
                index = i;
                break;
            }
        }

        if (index < 0)
        {
            return false;
        }

        var prefixBuilder = new StringBuilder();
        for (var i = 0; i < index; i++)
        {
            var segment = segments[i];
            var raw = ResolveValue(segment, valueOf);
            prefixBuilder.Append(Fit(raw, segment.Length));
            prefixBuilder.Append(segment.Separator ?? string.Empty);
        }

        var suffixBuilder = new StringBuilder();
        if (index < segments.Count - 1)
        {
            suffixBuilder.Append(segments[index].Separator ?? string.Empty);
            for (var i = index + 1; i < segments.Count; i++)
            {
                var segment = segments[i];
                var raw = ResolveValue(segment, valueOf);
                suffixBuilder.Append(Fit(raw, segment.Length));
                if (i < segments.Count - 1)
                {
                    suffixBuilder.Append(segment.Separator ?? string.Empty);
                }
            }
        }

        prefix = prefixBuilder.ToString();
        suffix = suffixBuilder.ToString();
        return true;
    }

    /// <summary>
    /// 解析位号。自动/固定段用 <paramref name="expectedValueOf"/> 的期望值匹配
    /// （兼容 SW-ACC 这类类型编码本身含分隔符的情况）；Manual/Suffix 按分隔符取段。
    /// </summary>
    public static EquipmentTagParseResult Parse(
        string? tag,
        IReadOnlyList<NumberingSegmentDto> segments,
        Func<NumberingSegmentDto, string?> expectedValueOf)
    {
        var values = new string?[segments.Count];
        var text = tag?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return new EquipmentTagParseResult(values, "位号不能为空");
        }
        if (text.Length > MaxLength)
        {
            return new EquipmentTagParseResult(values, $"位号不能超过 {MaxLength} 个字符");
        }

        var position = 0;
        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            var isLast = i == segments.Count - 1;
            string value;

            if (NumberingFields.IsAutoSource(segment.Source) ||
                segment.Source == NumberingFields.FixedText)
            {
                var expected = Fit(ResolveValue(segment, expectedValueOf), segment.Length);
                if (string.IsNullOrEmpty(expected))
                {
                    return Error(values, i, segment, "缺少值");
                }
                if (!text.AsSpan(position).StartsWith(expected, StringComparison.OrdinalIgnoreCase))
                {
                    return Error(values, i, segment, $"期望「{expected}」");
                }

                value = expected;
                position += expected.Length;
            }
            else if (segment.Source == NumberingFields.Sequence)
            {
                if (position + segment.Length > text.Length)
                {
                    return Error(values, i, segment, $"顺序号需要 {segment.Length} 位数字");
                }

                value = text.Substring(position, segment.Length);
                if (!value.All(char.IsDigit))
                {
                    return Error(values, i, segment, "顺序号必须为数字");
                }
                position += segment.Length;
            }
            else
            {
                // Manual / Suffix
                if (isLast)
                {
                    value = text[position..];
                    position = text.Length;
                }
                else if (!string.IsNullOrEmpty(segment.Separator))
                {
                    var index = text.IndexOf(segment.Separator, position, StringComparison.Ordinal);
                    if (index < 0)
                    {
                        return Error(values, i, segment, $"缺少分隔符「{segment.Separator}」");
                    }

                    value = text[position..index];
                    position = index;
                }
                else
                {
                    return Error(values, i, segment, "该段之后必须配置分隔符");
                }

                if (segment.Source == NumberingFields.Manual && string.IsNullOrWhiteSpace(value))
                {
                    return Error(values, i, segment, "不能为空");
                }
                if (value.Length > segment.Length)
                {
                    return Error(values, i, segment, $"不能超过 {segment.Length} 个字符");
                }
                if (!string.IsNullOrEmpty(segment.Separator) &&
                    value.Contains(segment.Separator, StringComparison.Ordinal))
                {
                    return Error(values, i, segment, "不能包含配置的分隔符");
                }
            }

            values[i] = value;

            if (!isLast)
            {
                var separator = segment.Separator ?? string.Empty;
                if (!text.AsSpan(position).StartsWith(separator, StringComparison.Ordinal))
                {
                    return Error(values, i, segment, $"缺少分隔符「{separator}」");
                }
                position += separator.Length;
            }
        }

        if (position != text.Length)
        {
            return new EquipmentTagParseResult(values, "位号存在多余内容");
        }

        return new EquipmentTagParseResult(values, null);
    }

    /// <summary>校验位号；返回 null 表示通过。</summary>
    public static string? Validate(
        string? tag,
        IReadOnlyList<NumberingSegmentDto> segments,
        Func<NumberingSegmentDto, string?> expectedValueOf) =>
        Parse(tag, segments, expectedValueOf).Error;

    /// <summary>校验段配置本身（管理端保存与 API PUT 共用）。</summary>
    public static string? ValidateRule(IReadOnlyList<NumberingSegmentDto>? segments)
    {
        if (segments is null || segments.Count == 0)
        {
            return "至少配置一段";
        }
        if (segments.Count > MaxSegments)
        {
            return $"最多配置 {MaxSegments} 段";
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var totalLength = 0;

        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            var label = $"第 {i + 1} 段";
            if (!NumberingFields.IsKnown(segment.Source))
            {
                return $"{label}来源无效";
            }

            // 除 FixedText/Manual 外，特殊来源各最多一段。
            if (segment.Source is not (NumberingFields.FixedText or NumberingFields.Manual) &&
                !seen.Add(segment.Source))
            {
                return $"{label}（{NumberingFields.DisplayName(segment.Source)}）重复";
            }

            if (segment.Separator is not ("" or "-"))
            {
                return $"{label}分隔符只能是空或「-」";
            }

            if (segment.Source == NumberingFields.Sequence)
            {
                if (segment.Length is < 1 or > MaxSequenceLength)
                {
                    return $"{label}顺序号长度必须在 1 到 {MaxSequenceLength} 之间";
                }
            }
            else if (segment.Source == NumberingFields.Suffix)
            {
                if (segment.Length is < 1 or > 16)
                {
                    return $"{label}后缀长度必须在 1 到 16 之间";
                }
            }
            else if (segment.Length is < 1 or > MaxLength)
            {
                return $"{label}长度必须在 1 到 {MaxLength} 之间";
            }

            if (segment.Source == NumberingFields.FixedText)
            {
                var fixedText = segment.FixedText?.Trim() ?? string.Empty;
                if (fixedText.Length == 0)
                {
                    return $"{label}固定文本不能为空";
                }
                if (fixedText.Length > segment.Length)
                {
                    return $"{label}固定文本超过配置长度";
                }
                if (!string.IsNullOrEmpty(segment.Separator) &&
                    fixedText.Contains(segment.Separator, StringComparison.Ordinal))
                {
                    return $"{label}固定文本不能包含配置的分隔符";
                }
            }

            if (i < segments.Count - 1 &&
                segment.Source is NumberingFields.Manual or NumberingFields.Suffix &&
                string.IsNullOrEmpty(segment.Separator))
            {
                return $"{label}之后必须配置分隔符，否则无法拆段";
            }

            totalLength += segment.Length;
            if (i < segments.Count - 1)
            {
                totalLength += segment.Separator?.Length ?? 0;
            }
        }

        return totalLength > MaxLength
            ? $"位号最长 {MaxLength} 个字符，当前段配置最长 {totalLength} 个字符"
            : null;
    }

    private static string ResolveValue(
        NumberingSegmentDto segment,
        Func<NumberingSegmentDto, string?> valueOf) =>
        segment.Source == NumberingFields.FixedText
            ? segment.FixedText ?? string.Empty
            : valueOf(segment) ?? string.Empty;

    private static EquipmentTagParseResult Error(
        string?[] values,
        int index,
        NumberingSegmentDto segment,
        string reason)
    {
        var name = NumberingFields.DisplayName(segment.Source);
        return new EquipmentTagParseResult(values, $"第 {index + 1} 段（{name}）{reason}");
    }
}

public sealed record EquipmentTagParseResult(
    IReadOnlyList<string?> Values,
    string? Error)
{
    public bool IsValid => Error is null;
}
