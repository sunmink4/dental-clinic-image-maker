using System.Text;
using DentalImageMaker.Main.Automation;

namespace DentalImageMaker.Main.Prompts;

public static class PromptBuilder
{
    /// <summary>
    /// 이미지: "Generate an image. [비율] [화풍] [장면 앞] [입력] [장면 뒤] [주인공] [카메라] [규칙]"
    /// 영상·이어서 보내기(수정 요청)는 머리말 없이 입력 위주로 만든다. 이어서 보내기라도 화풍을 골랐으면
    /// "이 화풍으로 다시 그려" 를 앞에 붙인다 — 예전에는 빼서, 이어서 보내기를 켠 채 화풍을 바꾸면 반영되지 않았다.
    /// "Generate an image." 를 붙이면 Gemini·ChatGPT 둘 다 글 대신 그림으로 답한다.
    /// </summary>
    public static string Build(
        GenerationKind kind,
        bool continuing,
        PromptPreset? style,
        PromptPreset? scene,
        AspectRatio? aspect,
        IEnumerable<PromptRule> rules,
        string freeText,
        IEnumerable<string?>? sentences = null)
    {
        var parts = new List<string>();

        if (!continuing)
        {
            if (kind == GenerationKind.Image)
                parts.Add("Generate an image.");
            else
                parts.Add("동영상을 만들어줘.");
            Add(parts, aspect?.Text);
            Add(parts, style?.Before);
        }
        else if (!string.IsNullOrWhiteSpace(style?.Before))
        {
            Add(parts, "Redraw the image in this art style: " + style.Before);
        }

        var body = new StringBuilder();
        body.Append(scene?.Before ?? "");
        body.Append(freeText.Trim());
        if (!string.IsNullOrEmpty(scene?.After))
        {
            if (body.Length > 0 && !char.IsWhiteSpace(body[^1]) && !scene.After.StartsWith('"'))
                body.Append(' ');
            body.Append(scene.After);
        }
        Add(parts, body.ToString());

        // 주인공 설정·카메라 구도는 이어서 보내기(수정 요청)에도 붙인다. "탑뷰로 바꿔줘" 같은 요청이 여기서 나온다.
        foreach (var sentence in sentences ?? [])
            Add(parts, sentence);

        foreach (var rule in rules)
            Add(parts, rule.Text);

        return string.Join(" ", parts).Trim();
    }

    /// <summary>
    /// 연속 장면 한 컷. 첫 첨부 = 기준 그림(인물 · 옷 · 공간 · 화풍), 둘째 첨부(있으면) = 구도 · 포즈만.
    /// characterNotes 는 기준 그림에 안 보이는 사람(접수 때의 치과의사 등)이 컷마다 달라지지 않게 붙이는 묘사다.
    /// </summary>
    public static string BuildStory(
        AspectRatio? aspect,
        string sceneText,
        bool hasComposition,
        string? styleText,
        string characterNotes,
        IEnumerable<PromptRule> rules)
    {
        var parts = new List<string> { "Generate an image." };
        Add(parts, aspect?.Text);
        Add(parts, "This is one scene of a continuous story about a single dental clinic visit. Draw one single full-frame picture, not a comic page and not a collage.");
        Add(parts, "The first attached image is the base: keep the same patient and the same staff (identical faces, ages, hairstyles, body types and clothing), the same clinic interior and colors, and exactly the same art style and rendering. "
            + "Draw a new moment: do not copy the base image's pose, framing or expression. Masks, gloves, bibs and drapes follow the scene below, not the base image. "
            + "Anyone or any room not visible in the base image must match the earlier images in this chat, if there are any.");
        if (hasComposition)
            Add(parts, "The second attached image is only a reference for composition and pose: match its camera angle, framing, distance, body positions, head directions and hand placement. Do not copy its people, faces, clothing, colors, room or art style. If the scene text disagrees with it about camera or pose, the second attached image wins.");
        if (!string.IsNullOrWhiteSpace(styleText))
            Add(parts, "Art style of the base image: " + styleText.Trim());
        if (!string.IsNullOrWhiteSpace(characterNotes))
            Add(parts, "Character notes, only for people whose look is not clear in the base image (the base image always wins; do not add people the scene does not mention): " + characterNotes.Trim());
        Add(parts, "Scene: " + sceneText.Trim());
        foreach (var rule in rules)
            Add(parts, rule.Text);
        return string.Join(" ", parts).Trim();
    }

    private static void Add(List<string> parts, string? text)
    {
        if (!string.IsNullOrWhiteSpace(text))
            parts.Add(text.Trim());
    }
}
