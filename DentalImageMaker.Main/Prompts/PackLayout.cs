using System.Text.Json.Serialization;

namespace DentalImageMaker.Main.Prompts;

/// <summary>
/// 앱의 '칸 구성 편집'으로 바꾼 칸 구성(dental.layout.json). 팩 위에 얹는다.
/// 기본 묶음 · 칸은 지우지 않고 숨기기만 한다(예제 그림 · 상황표 · 저장된 선택이 Id 로 이어져 있어서).
/// 사용자가 만든 묶음 · 칸은 더하고 지울 수 있고, 칸의 선택지는 목록 편집(dental.lists.json)에 ListId 로 저장된다.
/// </summary>
public sealed class PackLayout
{
    /// <summary>사용자 묶음 · 칸 Id 와 그 목록 이름의 앞부분. 팩의 기본 Id 와 겹치지 않는다.</summary>
    public const string CustomPrefix = "custom.";

    public List<string> HiddenGroups { get; set; } = [];
    public List<string> HiddenSlots { get; set; } = [];
    public List<CustomGroup> CustomGroups { get; set; } = [];
    public List<CustomSlot> CustomSlots { get; set; } = [];

    /// <summary>칸 Id → 하위 묶음 이름(예: "dentist.coat" → "복장"). 팩의 section 과 다르게 고친 칸만 적는다(빈 문자열 = 하위 묶음 없음).</summary>
    public Dictionary<string, string> SlotSections { get; set; } = [];

    [JsonIgnore]
    public bool IsEmpty => HiddenGroups.Count == 0 && HiddenSlots.Count == 0 && CustomGroups.Count == 0 && CustomSlots.Count == 0
        && SlotSections.Count == 0;

}

/// <summary>사용자가 만든 묶음(예: 보호자, 어린이 환자). Subject 는 문장 속 {who} 를 바꿀 영어 주어.</summary>
public sealed class CustomGroup
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Subject { get; set; } = "";
}

/// <summary>사용자가 만든 칸. Group 은 넣을 묶음 Id(기본 묶음이나 사용자 묶음), 선택지는 목록 Id(=칸 Id)로 저장된다.</summary>
public sealed class CustomSlot
{
    public string Id { get; set; } = "";
    public string Group { get; set; } = "";
    public string Title { get; set; } = "";

    [JsonIgnore]
    public string ListId => Id;
}
