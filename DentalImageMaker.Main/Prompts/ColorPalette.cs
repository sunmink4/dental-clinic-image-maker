namespace DentalImageMaker.Main.Prompts;

/// <summary>공용 팔레트의 색 하나. English 는 프롬프트에 들어갈 색 이름, Hex 는 선택 창의 색 견본.</summary>
public sealed record PaletteColor(string Id, string Name, string English, string Hex);

/// <summary>
/// 칸에서 쓸 색 하나. 문자열(색 id)을 그대로 넣을 수 있다.
/// Key: 저장 키 꼬리(기본은 색 id). 예전 키를 지켜야 할 때만 쓴다(예: scrubs.gray 는 차콜).
/// Name · English: 이 칸에서만 다르게 부를 때. Text: 문장 틀 대신 통째로 쓸 문장.
/// </summary>
public sealed record ColorChoice(string ColorId)
{
    public string? Key { get; init; }
    public string? Name { get; init; }
    public string? English { get; init; }
    public string? Text { get; init; }

    public static implicit operator ColorChoice(string colorId) => new(colorId);
}

/// <summary>
/// 색은 팩(Packs/*.json)의 palette 한 곳에만 정의하고, 가운 · 스크럽 · 체어 같은 칸은 "무엇의 색인가" 문장 틀과 쓸 색 목록만 정한다.
/// 색을 더하려면 palette 에 한 줄, 쓰고 싶은 칸의 choices 에 id 하나를 넣으면 된다.
/// </summary>
public static class ColorPalette
{
    /// <summary>
    /// 색 칸의 선택지를 만든다. 키는 "{keyPrefix}.{색 id}".
    /// text 의 {color} 는 영어 색 이름, name 의 {name} 은 한국어 색 이름으로 바뀐다({who} 는 그대로 둔다).
    /// </summary>
    public static IReadOnlyList<PromptOption> Build(
        IReadOnlyDictionary<string, PaletteColor> palette, string keyPrefix, string text, IEnumerable<ColorChoice> choices, string name = "{name}")
    {
        var options = new List<PromptOption>();
        foreach (var choice in choices)
        {
            if (!palette.TryGetValue(choice.ColorId, out var color))
                throw new KeyNotFoundException($"팔레트에 없는 색입니다: {choice.ColorId}");
            options.Add(new(
                $"{keyPrefix}.{choice.Key ?? color.Id}",
                choice.Name ?? name.Replace("{name}", color.Name),
                choice.Text ?? text.Replace("{color}", choice.English ?? color.English))
            {
                Hex = color.Hex,
            });
        }
        return options;
    }
}
