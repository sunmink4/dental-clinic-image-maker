using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DentalImageMaker.Main.Prompts;

/// <summary>AI 가 추천한 선택지 하나. 키는 붙이는 쪽(목록 편집 창)이 만든다.</summary>
public sealed record SuggestedOption(string Name, string Text, string? Hex);

/// <summary>선택지 목록에 더할 만한 항목을 AI 에게 묻는 질문을 만들고, 답(JSON 배열)을 읽는다.</summary>
public static class OptionSuggestions
{
    /// <summary>
    /// 목록 이름 · 주어 · 지금 있는 선택지를 보여 주고, 같은 말투의 새 선택지를 JSON 배열로만 달라고 한다.
    /// request 는 사용자가 덧붙인 바람("더 화려하게" 등).
    /// </summary>
    public static string BuildPrompt(string listLabel, string subject, IReadOnlyList<PromptOption> existing, bool withColors, int count, string? request)
    {
        var sb = new StringBuilder();
        sb.AppendLine("I am editing an option list in an app that writes image-generation prompts for dental clinic illustrations (webtoon / photo style).");
        sb.AppendLine($"List: \"{listLabel}\"");
        if (!string.IsNullOrWhiteSpace(subject))
            sb.AppendLine($"In each prompt sentence, {{who}} is replaced by: \"{subject}\".");
        sb.AppendLine();
        sb.AppendLine("Existing options (display name | prompt sentence):");
        foreach (var o in existing.Where(o => !string.IsNullOrWhiteSpace(o.Name)).Take(60))
        {
            var text = o.Text.Length > 240 ? o.Text[..240] + "…" : o.Text;
            sb.AppendLine($"- {o.Name} | {(string.IsNullOrWhiteSpace(text) ? "(empty: adds nothing to the prompt)" : text)}" +
                          (o.Hex is null ? "" : $" | {o.Hex}"));
        }
        sb.AppendLine();
        sb.AppendLine($"Suggest {count} NEW options that fit this list and do not duplicate the existing ones. Make them varied and realistic for a dental clinic scene.");
        if (!string.IsNullOrWhiteSpace(request))
            sb.AppendLine($"Extra wish from the user (may be in Korean): {request.Trim()}");
        sb.AppendLine("Rules:");
        sb.AppendLine("- \"name\": short Korean display name, like the existing names.");
        sb.AppendLine("- \"text\": one English prompt sentence in the same style and length as the existing sentences" +
                      (string.IsNullOrWhiteSpace(subject) ? "." : ", using {who} the same way they do."));
        if (withColors)
            sb.AppendLine("- \"hex\": a #RRGGBB swatch color that matches the option.");
        sb.AppendLine("Reply ONLY with a JSON array inside one ```json code block, no other text. Example:");
        sb.AppendLine(withColors
            ? "[{\"name\": \"…\", \"text\": \"…\", \"hex\": \"#AABBCC\"}]"
            : "[{\"name\": \"…\", \"text\": \"…\"}]");
        return sb.ToString();
    }

    /// <summary>답에서 첫 '[' 부터 마지막 ']' 까지를 JSON 배열로 읽는다. 이름이 이미 있는 것은 뺀다.</summary>
    public static IReadOnlyList<SuggestedOption> Parse(string answer, IEnumerable<string> existingNames, out string? error)
    {
        error = null;
        var start = answer.IndexOf('[');
        var end = answer.LastIndexOf(']');
        if (start < 0 || end <= start)
        {
            error = "답에서 목록(JSON)을 찾지 못했습니다: " + Shorten(answer);
            return [];
        }

        JsonArray? array;
        try
        {
            array = JsonNode.Parse(answer[start..(end + 1)]) as JsonArray;
        }
        catch (JsonException ex)
        {
            error = "답의 JSON 을 읽지 못했습니다: " + ex.Message;
            return [];
        }

        var seen = new HashSet<string>(existingNames.Select(n => n.Trim()), StringComparer.OrdinalIgnoreCase);
        var result = new List<SuggestedOption>();
        foreach (var node in array ?? [])
        {
            if (node is not JsonObject obj)
                continue;
            var name = Str(obj, "name");
            var text = Str(obj, "text");
            if (string.IsNullOrWhiteSpace(name) || !seen.Add(name))
                continue;
            var hex = Str(obj, "hex");
            result.Add(new SuggestedOption(name, text, IsHex(hex) ? hex.ToUpperInvariant() : null));
        }
        if (result.Count == 0)
            error = "새로 더할 만한 추천이 없었습니다.";
        return result;
    }

    private static string Str(JsonObject obj, string name)
        => obj[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "";

    private static bool IsHex(string s)
        => s.Length == 7 && s[0] == '#' && s.Skip(1).All(Uri.IsHexDigit);

    private static string Shorten(string s)
    {
        s = s.Replace('\n', ' ').Trim();
        return s.Length > 120 ? s[..120] + "…" : s;
    }
}
