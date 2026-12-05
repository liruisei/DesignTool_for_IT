using System.Text.Encodings.Web;
using System.Text.Json;

namespace WinDesign.Contracts.Equipment;

/// <summary>
/// 规格书模板必填参数名快照。创建规格书时写入，后续编辑按快照校验，
/// 因此模板以后调整必填项不会改变历史规格书的保存条件。
/// 读取容错：坏 JSON / 非字符串 / 重复项一律跳过。
/// </summary>
public static class SpecRequiredKeys
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static IReadOnlyList<string> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<string>();
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return Array.Empty<string>();
            }

            var result = new List<string>();
            foreach (var element in document.RootElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var value = (element.GetString() ?? string.Empty).Trim();
                if (value.Length == 0 ||
                    result.Contains(value, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                result.Add(value);
            }

            return result;
        }
        catch (JsonException)
        {
            return Array.Empty<string>();
        }
    }

    public static string? Serialize(IEnumerable<string>? keys)
    {
        if (keys is null)
        {
            return null;
        }

        var cleaned = new List<string>();
        foreach (var raw in keys)
        {
            var value = (raw ?? string.Empty).Trim();
            if (value.Length == 0 ||
                cleaned.Contains(value, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            cleaned.Add(value);
        }

        return cleaned.Count == 0 ? null : JsonSerializer.Serialize(cleaned, SerializerOptions);
    }
}
