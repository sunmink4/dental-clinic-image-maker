using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DentalImageMaker.Main.Prompts;

/// <summary>"이 칸에서 이 값(또는 이 접두어로 시작하는 값)을 골랐을 때".</summary>
public sealed record SlotCondition(string Slot, string? Key, string? KeyPrefix)
{
    public bool Matches(string selectedKey) =>
        Key is not null ? selectedKey == Key
        : KeyPrefix is not null && selectedKey.StartsWith(KeyPrefix, StringComparison.Ordinal);
}

/// <summary>다른 칸의 값에 따라 바뀌는 선택지 목록(예: 남성을 고르면 남성 헤어). ListId 는 팩의 lists 이름, Label 은 편집 창에 보일 이름.</summary>
public sealed record SlotVariant(SlotCondition When, string ListId, IReadOnlyList<PromptOption> Options, string Label);

/// <summary>
/// 칸 하나의 정의. Subject 는 문장 속 {who} 를 바꿀 주어, Group 은 선택 창 제목 앞에 붙는 묶음 이름.
/// KeepWhenFacesHidden: 의료진 얼굴이 화면 밖인 구도에서도 남기는 칸(몸에 보이는 가운·스크럽).
/// OmitWhen: 이 조건이면 문장을 빼고 화면에서도 숨기는 칸(가운 없음 → 가운 색상).
/// </summary>
public sealed record SlotDefinition(string Id, string Title, string Group, string Subject, IReadOnlyList<PromptOption> Options)
{
    /// <summary>기본 목록의 팩 lists 이름.</summary>
    public string ListId { get; init; } = "";

    /// <summary>변형 목록이 있을 때 기본 목록을 부를 이름(예: "여성"). 편집 창에만 쓴다.</summary>
    public string OptionsLabel { get; init; } = "";

    /// <summary>묶음 안의 하위 묶음 이름(예: 치과의사 → "복장"). 화면에서 같은 이름끼리 모아 소제목을 붙인다. 비면 소제목 없이 둔다.</summary>
    public string Section { get; init; } = "";

    /// <summary>팩에 적힌 하위 묶음(칸 구성 편집으로 고치기 전). 편집 창이 바뀐 칸만 저장하는 데 쓴다.</summary>
    public string PackSection { get; init; } = "";

    public bool VideoOnly { get; init; }

    /// <summary>환자 입안 장면에서 숨기는 칸(입안의 '보는 방향 · 범위'와 겹치는 카메라 시점 · 앵글 · 샷).</summary>
    public bool HiddenInMouthMode { get; init; }

    /// <summary>치과 내부(공간) 장면에서 숨기는 칸(환자를 기준으로 한 카메라 시점 · 앵글 · 샷).</summary>
    public bool HiddenInInterior { get; init; }

    public bool KeepWhenFacesHidden { get; init; }
    public SlotCondition? OmitWhen { get; init; }
    public IReadOnlyList<SlotVariant> Variants { get; init; } = [];

    /// <summary>칸 구성 편집에서 숨긴 칸(화면 · 프롬프트에서 빠진다).</summary>
    public bool Hidden { get; init; }

    /// <summary>사용자가 만든 칸(지울 수 있다).</summary>
    public bool IsCustom { get; init; }

    /// <summary>기본 목록과 모든 변형 목록의 선택지(취향 기록에서 이름을 찾을 때).</summary>
    public IEnumerable<PromptOption> AllOptions => Options.Concat(Variants.SelectMany(v => v.Options));
}

/// <summary>만들 장면: 치과 상황(진료실 장면) / 환자 입안(입안 클로즈업) / 치과 내부(사람 없는 공간 · 인테리어).</summary>
public enum SceneTarget { Scene, Mouth, Interior }

/// <summary>
/// 묶음이 어느 장면에서 보이는지(여럿을 겹칠 수 있다). 팩에 mode 가 없으면 Both = 치과 상황 · 환자 입안.
/// 팩의 mode 는 "scene" · "mouth" · "interior" · "both" · "all" 이나 그 배열.
/// </summary>
[Flags]
public enum GroupMode
{
    Scene = 1,
    Mouth = 2,
    Interior = 4,
    Both = Scene | Mouth,
    All = Scene | Mouth | Interior,
}

public static class GroupModeExtensions
{
    public static bool Shows(this GroupMode mode, SceneTarget target) => target switch
    {
        SceneTarget.Mouth => mode.HasFlag(GroupMode.Mouth),
        SceneTarget.Interior => mode.HasFlag(GroupMode.Interior),
        _ => mode.HasFlag(GroupMode.Scene),
    };
}

/// <summary>
/// 묶음 하나. 화면도 이 정의대로 그린다(팩 순서대로, 머리글 · 도움말 · '프롬프트에 넣기' · 초기화 · 아래 설명).
/// </summary>
public sealed record SlotGroup(string Id, string Title, string Subject, IReadOnlyList<SlotDefinition> Slots)
{
    /// <summary>화면 머리글(비면 Title). 예: "치과의사 (주인공)".</summary>
    public string Header { get; init; } = "";

    /// <summary>머리글에 마우스를 올리면 뜨는 도움말.</summary>
    public string Hint { get; init; } = "";

    /// <summary>칸 아래에 늘 보이는 설명.</summary>
    public string Footer { get; init; } = "";

    /// <summary>'프롬프트에 넣기' 체크를 둘지(인물 묶음). 끄면 칸이 흐려지고 문장이 빠진다.</summary>
    public bool Toggle { get; init; }

    /// <summary>'프롬프트에 넣기'의 처음 값.</summary>
    public bool IncludedByDefault { get; init; } = true;

    /// <summary>초기화 버튼을 둘지.</summary>
    public bool Reset { get; init; } = true;

    public GroupMode Mode { get; init; } = GroupMode.Both;

    /// <summary>이 묶음이 보이는 장면에서 칸 문장보다 먼저 붙는 문장(예: 치과 내부 → "치과 실내 공간을 보여 준다").</summary>
    public string Lead { get; init; } = "";

    /// <summary>위쪽(만들 장면 바로 아래, 참고 이미지 위)에 그릴지. 아니면 화풍 아래 본문에 그린다.</summary>
    public bool Top { get; init; }

    /// <summary>칸 아래에 붙는 앱 고유 화면(지금은 "toothChart" = 치식 차트). 없으면 빈 문자열.</summary>
    public string Extra { get; init; } = "";

    /// <summary>칸 구성 편집에서 숨긴 묶음.</summary>
    public bool Hidden { get; init; }

    /// <summary>사용자가 만든 묶음(인물처럼 '치과 상황' 장면에 붙는다).</summary>
    public bool IsCustom { get; init; }
}

/// <summary>
/// 프롬프트 팩: 칸 구성 · 선택지 목록 · 팔레트 · 화풍 · 규칙을 한 JSON 에 담는다(Packs/dental.json).
/// 코드는 팩을 읽어 칸을 만들 뿐이라, 선택지를 더하거나 문장을 고치는 일은 JSON 만 고치면 된다.
/// 목록 항목은 다섯 꼴이다:
///   "none"                                     → 지정 안 함
///   {"key","name","text","hex"?}               → 선택지 하나(hex 가 있으면 색 견본)
///   {"colors": {keyPrefix, text, name?, choices}} → 팔레트 색마다 하나(ColorPalette)
///   {"clock": N, "label"}                      → 치과 시계 N시 입안 방향(AngleOptions)
///   {"headTurn": "straight"|"right"|"left", "degrees": [..]} → 고개 돌림(AngleOptions)
/// </summary>
public sealed class PromptPack
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required IReadOnlyList<PaletteColor> Palette { get; init; }
    public required IReadOnlyDictionary<string, IReadOnlyList<PromptOption>> Lists { get; init; }
    public required IReadOnlyList<SlotGroup> Groups { get; init; }

    /// <summary>상황 키 → 그 상황에서 숨길 칸 Id(묶음 이름 @… 은 풀어 둔다).</summary>
    public required IReadOnlyDictionary<string, string[]> SituationHides { get; init; }

    /// <summary>첨부 이미지 쓰임 키 → 첨부가 대신 정하므로 숨길 칸 Id. 예전 사용자 팩에는 없어 빈 표가 된다.</summary>
    public required IReadOnlyDictionary<string, string[]> ReferenceHides { get; init; }

    /// <summary>고르면 의료진 얼굴이 화면 밖으로 나가는 선택지 키.</summary>
    public required IReadOnlySet<string> FacesHiddenKeys { get; init; }

    /// <summary>고르면 입안 클로즈업으로 보는 선택지 키(얼굴·복장 묘사를 뺀다).</summary>
    public required IReadOnlySet<string> CloseUpKeys { get; init; }

    public required IReadOnlyList<PromptPreset> Styles { get; init; }
    public required IReadOnlyList<PromptRule> Rules { get; init; }
    public required IReadOnlyList<AspectRatio> AspectRatios { get; init; }

    /// <summary>연속 장면(방문 → 진료 → 귀가)의 기본 장면. 예전 사용자 팩에는 없어 빈 목록이 된다.</summary>
    public required IReadOnlyList<StoryScene> Story { get; init; }

    public SlotGroup Group(string id) =>
        Groups.FirstOrDefault(g => g.Id == id) ?? throw new KeyNotFoundException($"팩에 없는 묶음입니다: {id}");

    // ---------- 읽기 ----------

    public const string EmbeddedName = "DentalImageMaker.Main.Packs.dental.json";

    /// <summary>앱에 들어 있는 기본 팩 JSON.</summary>
    public static string EmbeddedJson()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedName)
            ?? throw new InvalidOperationException($"기본 팩이 없습니다: {EmbeddedName}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// userPath 에 파일이 있으면 그걸 읽고, 없거나 잘못됐으면 기본 팩을 쓴다. 잘못됐을 때는 error 에 까닭을 남긴다.
    /// </summary>
    public static PromptPack Load(string? userPath, out string? error) => Load(userPath, null, null, out error);

    /// <summary>
    /// 팩을 읽고, listOverrides(목록 이름 → 선택지 배열, 앱의 '목록 편집'이 저장한 것)가 있으면 그 목록만 바꿔 끼운다.
    /// 덮어쓴 목록만 따로 두므로, 고치지 않은 목록은 앱이 업데이트되면 새 기본값을 따라간다.
    /// </summary>
    public static PromptPack Load(string? userPath, JsonObject? listOverrides, PackLayout? layout, out string? error)
    {
        error = null;
        if (!string.IsNullOrEmpty(userPath) && File.Exists(userPath))
        {
            try
            {
                return Parse(File.ReadAllText(userPath), listOverrides, layout);
            }
            catch (Exception ex) when (IsPackError(ex))
            {
                error = $"{Path.GetFileName(userPath)} 을 읽지 못해 기본 팩을 씁니다: {ex.Message}";
            }
        }
        try
        {
            return Parse(EmbeddedJson(), listOverrides, layout);
        }
        catch (Exception ex) when ((listOverrides is not null || layout is not null) && IsPackError(ex))
        {
            error = $"편집한 목록 · 칸 구성을 읽지 못해 기본값을 씁니다: {ex.Message}";
            return Parse(EmbeddedJson());
        }
    }

    public static bool IsPackError(Exception ex) =>
        ex is JsonException or FormatException or KeyNotFoundException or InvalidOperationException or ArgumentException;

    public static PromptPack Parse(string json, JsonObject? listOverrides = null, PackLayout? layout = null)
    {
        var root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        })?.AsObject() ?? throw new FormatException("팩이 비어 있습니다.");

        // 사용자 칸의 목록은 처음엔 '지정 안 함' 하나다(목록 편집에서 채운다).
        if (root["lists"] is not JsonObject packLists)
            root["lists"] = packLists = [];
        foreach (var custom in layout?.CustomSlots ?? [])
            packLists[custom.ListId] = new JsonArray("none");

        // 편집한 목록은 팩에 있는 이름일 때만 바꿔 끼운다(팩에서 없어진 목록은 무시).
        if (listOverrides is not null)
            foreach (var (name, items) in listOverrides)
                if (packLists.ContainsKey(name) && items is JsonArray)
                    packLists[name] = items.DeepClone();

        var palette = Array(root, "palette")
            .Select(n => new PaletteColor(Str(n, "id"), Str(n, "name"), Str(n, "english"), Str(n, "hex")))
            .ToList();
        var paletteById = palette.ToDictionary(c => c.Id);

        var lists = new Dictionary<string, IReadOnlyList<PromptOption>>();
        foreach (var (name, node) in Obj(root, "lists"))
            lists[name] = ParseList(name, node?.AsArray() ?? throw new FormatException($"lists.{name} 은 배열이어야 합니다."), paletteById);

        IReadOnlyList<PromptOption> ListRef(string name) =>
            lists.TryGetValue(name, out var list) ? list : throw new KeyNotFoundException($"lists 에 없는 목록입니다: {name}");

        var groups = Array(root, "groups").Select(g =>
        {
            var groupTitle = Str(g, "title");
            var subject = OptStr(g, "subject") ?? "";
            var slots = Array(g, "slots").Select(s => new SlotDefinition(
                Str(s, "id"), Str(s, "title"), OptStr(s, "group") ?? groupTitle, OptStr(s, "subject") ?? subject,
                ListRef(Str(s, "options")))
            {
                ListId = Str(s, "options"),
                OptionsLabel = OptStr(s, "optionsLabel") ?? "",
                Section = OptStr(s, "section") ?? "",
                PackSection = OptStr(s, "section") ?? "",
                VideoOnly = Bool(s, "videoOnly"),
                HiddenInMouthMode = Bool(s, "hiddenInMouthMode"),
                HiddenInInterior = Bool(s, "hiddenInInterior"),
                KeepWhenFacesHidden = Bool(s, "keepWhenFacesHidden"),
                OmitWhen = s?["omitWhen"] is { } omit ? Condition(omit) : null,
                Variants = (s?["variants"]?.AsArray() ?? [])
                    .Select(v => new SlotVariant(Condition(v?["when"]), Str(v, "options"), ListRef(Str(v, "options")), OptStr(v, "label") ?? Str(v, "options")))
                    .ToList(),
            }).ToList();
            return new SlotGroup(Str(g, "id"), groupTitle, subject, slots)
            {
                Header = OptStr(g, "header") ?? "",
                Hint = OptStr(g, "hint") ?? "",
                Footer = OptStr(g, "footer") ?? "",
                Toggle = Bool(g, "toggle"),
                IncludedByDefault = g?["includedByDefault"] is { } inc ? inc.GetValue<bool>() : true,
                Reset = g?["reset"] is { } reset ? reset.GetValue<bool>() : true,
                Mode = ModeOf(g?["mode"]),
                Lead = OptStr(g, "lead") ?? "",
                Top = Bool(g, "top"),
                Extra = OptStr(g, "extra") ?? "",
            };
        }).ToList();
        if (layout is not null)
            groups = ApplyLayout(groups, layout, ListRef);

        var sets = Obj(root, "slotSets").ToDictionary(p => p.Key, p => Strings(p.Value));
        var hides = Obj(root, "situationHides")
            .ToDictionary(p => p.Key, p => ExpandSets(Strings(p.Value), sets).Distinct().ToArray());
        var referenceHides = (root["referenceHides"]?.AsObject() ?? [])
            .ToDictionary(p => p.Key, p => ExpandSets(Strings(p.Value), sets).Distinct().ToArray());

        var snippets = (root["snippets"]?.AsObject() ?? []).ToDictionary(p => p.Key, p => p.Value?.GetValue<string>() ?? "");
        string Fill(string text) => snippets.Aggregate(text, (t, s) => t.Replace("{{" + s.Key + "}}", s.Value));

        return new PromptPack
        {
            Id = Str(root, "id"),
            Name = Str(root, "name"),
            Palette = palette,
            Lists = lists,
            Groups = groups,
            SituationHides = hides,
            ReferenceHides = referenceHides,
            FacesHiddenKeys = Strings(root["facesHiddenKeys"]).ToHashSet(),
            CloseUpKeys = Strings(root["closeUpKeys"]).ToHashSet(),
            Styles = Array(root, "styles")
                .Select(n => new PromptPreset(Str(n, "name"), Fill(OptStr(n, "text") ?? "")) { IsPhoto = Bool(n, "photo") })
                .ToList(),
            Rules = Array(root, "rules")
                .Select(n => new PromptRule(Str(n, "name"), Fill(Str(n, "text")), Bool(n, "on"), Bool(n, "treatmentOnly"), Bool(n, "skipInInterior")))
                .ToList(),
            Story = (root["story"]?.AsArray() ?? [])
                .Select(n => new StoryScene(Str(n, "key"), Str(n, "name"), Fill(Str(n, "text")), Bool(n, "treatment")))
                .ToList(),
            AspectRatios = Array(root, "aspectRatios")
                .Select(n => new AspectRatio(Str(n, "name"), OptStr(n, "text") ?? ""))
                .ToList(),
        };
    }

    /// <summary>
    /// 칸 구성 편집 결과를 얹는다: 숨긴 묶음 · 칸 표시, 사용자 묶음을 끝에 더하고, 사용자 칸을 그 묶음 끝에 더한다.
    /// 없는 묶음에 든 사용자 칸은 버린다.
    /// </summary>
    private static List<SlotGroup> ApplyLayout(List<SlotGroup> groups, PackLayout layout, Func<string, IReadOnlyList<PromptOption>> listRef)
    {
        var hiddenGroups = layout.HiddenGroups.ToHashSet();
        var hiddenSlots = layout.HiddenSlots.ToHashSet();
        var all = groups
            .Concat(layout.CustomGroups
                .Where(c => !string.IsNullOrWhiteSpace(c.Id) && groups.All(g => g.Id != c.Id))
                .Select(c => new SlotGroup(c.Id, string.IsNullOrWhiteSpace(c.Title) ? "새 묶음" : c.Title, c.Subject.Trim(), [])
                {
                    // 사용자 묶음은 인물처럼 치과 상황 장면에서 보이고 '프롬프트에 넣기'로 켜고 끈다.
                    IsCustom = true,
                    Toggle = true,
                    Mode = GroupMode.Scene,
                }))
            .ToList();

        return all.Select(g =>
        {
            var slots = g.Slots
                .Concat(layout.CustomSlots
                    .Where(c => c.Group == g.Id && !string.IsNullOrWhiteSpace(c.Id))
                    .Select(c => new SlotDefinition(c.Id, string.IsNullOrWhiteSpace(c.Title) ? "새 칸" : c.Title, g.Title, g.Subject, listRef(c.ListId))
                    {
                        ListId = c.ListId,
                        IsCustom = true,
                    }))
                .Select(d => hiddenSlots.Contains(d.Id) ? d with { Hidden = true } : d)
                .Select(d => layout.SlotSections.TryGetValue(d.Id, out var section) ? d with { Section = section.Trim() } : d)
                .ToList();
            return g with { Slots = slots, Hidden = hiddenGroups.Contains(g.Id) };
        }).ToList();
    }

    private static List<PromptOption> ParseList(string name, JsonArray items, IReadOnlyDictionary<string, PaletteColor> palette)
    {
        var options = new List<PromptOption>();
        foreach (var item in items)
        {
            if (item is JsonValue v && v.GetValue<string>() == "none")
            {
                options.Add(new("", "지정 안 함", ""));
                continue;
            }
            var o = item?.AsObject() ?? throw new FormatException($"lists.{name}: 빈 항목이 있습니다.");
            if (o["colors"] is JsonObject c)
            {
                var choices = (c["choices"]?.AsArray() ?? []).Select(ch => ch is JsonValue cv
                    ? new ColorChoice(cv.GetValue<string>())
                    : new ColorChoice(Str(ch, "color"))
                    {
                        Key = OptStr(ch, "key"),
                        Name = OptStr(ch, "name"),
                        English = OptStr(ch, "english"),
                        Text = OptStr(ch, "text"),
                    });
                options.AddRange(ColorPalette.Build(palette, Str(c, "keyPrefix"), Str(c, "text"), choices, OptStr(c, "name") ?? "{name}"));
            }
            else if (o["clock"] is { } clock)
            {
                options.Add(AngleOptions.DentalClock(clock.GetValue<int>(), Str(o, "label")));
            }
            else if (o["headTurn"] is { } turn)
            {
                var side = turn.GetValue<string>();
                if (side == "straight")
                    options.Add(AngleOptions.HeadTurnStraight());
                else
                    foreach (var degrees in o["degrees"]?.AsArray() ?? [])
                        options.Add(AngleOptions.HeadTurn(side switch
                        {
                            "right" => true,
                            "left" => false,
                            _ => throw new FormatException($"lists.{name}: headTurn 은 straight · right · left 중 하나입니다."),
                        }, degrees!.GetValue<int>()));
            }
            else
            {
                options.Add(new(Str(o, "key"), Str(o, "name"), OptStr(o, "text") ?? "") { Hex = OptStr(o, "hex") });
            }
        }
        if (options.Count == 0)
            throw new FormatException($"lists.{name} 이 비어 있습니다.");
        return options;
    }

    private static IEnumerable<string> ExpandSets(IEnumerable<string> ids, IReadOnlyDictionary<string, string[]> sets, int depth = 0)
    {
        if (depth > 8)
            throw new FormatException("slotSets 가 서로를 끝없이 부릅니다.");
        foreach (var id in ids)
        {
            if (!id.StartsWith('@'))
            {
                yield return id;
                continue;
            }
            if (!sets.TryGetValue(id[1..], out var set))
                throw new KeyNotFoundException($"slotSets 에 없는 묶음입니다: {id}");
            foreach (var inner in ExpandSets(set, sets, depth + 1))
                yield return inner;
        }
    }

    /// <summary>묶음의 mode: 없으면 Both, 문자열 하나나 배열(겹친다).</summary>
    private static GroupMode ModeOf(JsonNode? n)
    {
        static GroupMode One(string name) => name switch
        {
            "scene" => GroupMode.Scene,
            "mouth" => GroupMode.Mouth,
            "interior" => GroupMode.Interior,
            "both" => GroupMode.Both,
            "all" => GroupMode.All,
            _ => throw new FormatException($"mode 는 scene · mouth · interior · both · all 중 하나입니다: {name}"),
        };
        return n switch
        {
            null => GroupMode.Both,
            JsonArray a => a.Select(x => One(x!.GetValue<string>())).Aggregate((GroupMode)0, (m, x) => m | x),
            _ => One(n.GetValue<string>()),
        };
    }

    private static SlotCondition Condition(JsonNode? n) =>
        new(Str(n, "slot"), OptStr(n, "key"), OptStr(n, "keyPrefix"));

    private static string Str(JsonNode? n, string name) =>
        OptStr(n, name) ?? throw new FormatException($"'{name}' 이 없습니다: {n?.ToJsonString()[..Math.Min(80, n.ToJsonString().Length)]}");

    private static string? OptStr(JsonNode? n, string name) => n?[name]?.GetValue<string>();

    private static bool Bool(JsonNode? n, string name) => n?[name]?.GetValue<bool>() ?? false;

    private static JsonArray Array(JsonNode? n, string name) =>
        n?[name]?.AsArray() ?? throw new FormatException($"'{name}' 배열이 없습니다.");

    private static JsonObject Obj(JsonNode? n, string name) =>
        n?[name]?.AsObject() ?? [];

    private static string[] Strings(JsonNode? n) =>
        (n?.AsArray() ?? []).Select(x => x!.GetValue<string>()).ToArray();
}
