using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DentalImageMaker.Main.Prompts;

/// <summary>
/// 프롬프트 조각. 장면 프리셋은 Before + (사용자 입력) + After 로 끼워 넣는다.
/// 출처는 docs/gemini-history.md (Gemini 대화 기록에서 다듬어진 프롬프트). 실제 문장은 Packs/dental.json 에 있다.
/// </summary>
/// <param name="StaffFacesHidden">의료진 얼굴이 화면 밖인 장면. 고르면 의사·위생사의 얼굴·머리 묘사 문장을 뺀다(가운·스크럽은 남김).</param>
public sealed record PromptPreset(string Name, string Before, string After = "", string Hint = "", bool StaffFacesHidden = false)
{
    /// <summary>실사 사진 화풍. 사진을 첨부해도 '그림체로 그려라' 문장을 붙이지 않는다.</summary>
    public bool IsPhoto { get; init; }

    public override string ToString() => Name;
}

/// <summary>
/// TreatmentOnly: 진료 중 장면에만 맞는 규칙(핸드피스·입 벌림 등). 상담·양치 같은 상황과 치과 내부 장면에서는 자동으로 빠진다.
/// SkipInInterior: 사람·치아를 다루는 규칙이라 치과 내부(공간) 장면에서 빠진다(장갑 · 치아 등).
/// </summary>
public sealed record PromptRule(string Name, string Text, bool DefaultOn, bool TreatmentOnly = false, bool SkipInInterior = false);

/// <summary>연속 장면의 한 컷. Treatment 면 진료 중 규칙(핸드피스 · 미러 등)도 붙는다.</summary>
public sealed record StoryScene(string Key, string Name, string Text, bool Treatment = false);

public sealed record AspectRatio(string Name, string Text)
{
    public override string ToString() => Name;
}

/// <summary>
/// 예제 그림 카드로 고르는 선택지 하나(카메라 구도, 주인공 설정).
/// Key 는 예제 그림 파일 이름, Text 는 프롬프트에 그대로 붙는 영어 문장(비어 있으면 지정 안 함).
/// </summary>
public sealed record PromptOption(string Key, string Name, string Text)
{
    /// <summary>색 칸 선택지의 견본 색(#RRGGBB). 색이 아닌 선택지는 null.</summary>
    public string? Hex { get; init; }

    public override string ToString() => Name;
}

public static class PromptLibrary
{
    /// <summary>사용자가 고쳐 쓰는 팩. 있으면 앱에 든 기본 팩 대신 이걸 읽는다(다음 실행부터 반영).</summary>
    public static readonly string UserPackPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DentalImageMaker", "packs", "dental.json");

    /// <summary>앱의 '목록 편집'으로 고친 목록(목록 이름 → 선택지 배열). 고친 목록만 담긴다.</summary>
    public static readonly string ListOverridesPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DentalImageMaker", "packs", "dental.lists.json");

    /// <summary>앱의 '칸 구성 편집'으로 바꾼 칸 구성(숨긴 묶음 · 칸, 사용자 묶음 · 칸).</summary>
    public static readonly string LayoutPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DentalImageMaker", "packs", "dental.layout.json");

    private static readonly JsonSerializerOptions LayoutJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static PromptPack? _pack;

    /// <summary>사용자 팩 · 편집한 목록을 읽다 실패했을 때의 까닭(기본으로 대신 시작). 없으면 null.</summary>
    public static string? LoadError { get; private set; }

    /// <summary>지금 쓰는 팩(편집한 목록까지 반영). 처음 부를 때 읽는다.</summary>
    public static PromptPack Pack
    {
        get
        {
            if (_pack is null)
            {
                var lists = ReadListOverrides(out var overrideError);
                var layout = ReadLayout(out var layoutError);
                _pack = PromptPack.Load(UserPackPath, lists, layout, out var error);
                LoadError = overrideError ?? layoutError ?? error;
            }
            return _pack;
        }
    }

    /// <summary>편집한 목록을 뺀 팩. '기본값으로 되돌리기'가 쓴다.</summary>
    /// <summary>칸 구성은 그대로 두므로 사용자 칸의 기본 목록('지정 안 함' 하나)도 들어 있다.</summary>
    public static PromptPack BasePack() => PromptPack.Load(UserPackPath, null, ReadLayout(out _), out _);

    /// <summary>지금 칸 구성. 파일이 없거나 깨졌으면 빈 구성.</summary>
    public static PackLayout CurrentLayout() => ReadLayout(out _) ?? new PackLayout();

    /// <summary>칸 구성을 저장한다. 지운 사용자 칸의 편집 목록도 함께 지운다.</summary>
    public static void SaveLayout(PackLayout layout)
    {
        var removedLists = CurrentLayout().CustomSlots.Select(s => s.ListId)
            .Except(layout.CustomSlots.Select(s => s.ListId))
            .ToList();
        Directory.CreateDirectory(Path.GetDirectoryName(LayoutPath)!);
        if (layout.IsEmpty)
            File.Delete(LayoutPath);
        else
            File.WriteAllText(LayoutPath, JsonSerializer.Serialize(layout, LayoutJson));
        if (removedLists.Count > 0)
            SaveListOverrides(removedLists.ToDictionary(id => id, _ => (IReadOnlyList<PromptOption>?)null));
    }

    private static PackLayout? ReadLayout(out string? error)
    {
        error = null;
        if (!File.Exists(LayoutPath))
            return null;
        try
        {
            return JsonSerializer.Deserialize<PackLayout>(File.ReadAllText(LayoutPath), LayoutJson);
        }
        catch (JsonException ex)
        {
            error = $"{Path.GetFileName(LayoutPath)} 을 읽지 못해 기본 칸 구성을 씁니다: {ex.Message}";
            return null;
        }
    }

    /// <summary>팩을 다시 읽는다(목록을 편집한 뒤).</summary>
    public static void Reload()
    {
        _pack = null;
        _swatchHexes = null;
        _ = Pack;
    }

    /// <summary>편집한 목록 이름들.</summary>
    public static IReadOnlySet<string> OverriddenLists() =>
        (ReadListOverrides(out _) ?? []).Select(p => p.Key).ToHashSet();

    /// <summary>
    /// 편집한 목록을 저장한다. options 가 null 이면 그 목록의 편집을 지워 기본값으로 돌린다.
    /// </summary>
    public static void SaveListOverrides(IReadOnlyDictionary<string, IReadOnlyList<PromptOption>?> changes)
    {
        var root = ReadListOverrides(out _) ?? [];
        foreach (var (name, options) in changes)
        {
            if (options is null)
            {
                root.Remove(name);
                continue;
            }
            var items = new JsonArray();
            foreach (var o in options)
            {
                var item = new JsonObject { ["key"] = o.Key, ["name"] = o.Name, ["text"] = o.Text };
                if (!string.IsNullOrEmpty(o.Hex))
                    item["hex"] = o.Hex;
                items.Add(item);
            }
            root[name] = items;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(ListOverridesPath)!);
        File.WriteAllText(ListOverridesPath, root.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }));
    }

    private static JsonObject? ReadListOverrides(out string? error)
    {
        error = null;
        if (!File.Exists(ListOverridesPath))
            return null;
        try
        {
            return JsonNode.Parse(File.ReadAllText(ListOverridesPath)) as JsonObject;
        }
        catch (JsonException ex)
        {
            error = $"{Path.GetFileName(ListOverridesPath)} 을 읽지 못해 기본 목록을 씁니다: {ex.Message}";
            return null;
        }
    }

    /// <summary>사용자 팩 파일이 없으면 기본 팩을 그 자리에 꺼내 둔다(고쳐 쓰라고). 파일 경로를 돌려준다.</summary>
    public static string ExportUserPack()
    {
        if (!File.Exists(UserPackPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(UserPackPath)!);
            File.WriteAllText(UserPackPath, PromptPack.EmbeddedJson());
        }
        return UserPackPath;
    }

    // ---------- 치과 장면 로직이 직접 쓰는 키 ----------
    // 칸 구성과 선택지는 팩에 있지만, 아래 키는 입안 모드 · 치식 차트 같은 치과 전용 로직이 쓴다.

    /// <summary>첨부 이미지의 환자를 그대로 쓰는 선택지. 고르면 헤어·옷 칸은 빠진다(팩의 omitWhen).</summary>
    public const string PatientFromReferenceKey = "patient.reference";

    /// <summary>'진료 중'이 아닌 상황(situ.* 중 이것 외)을 고르면 진료용 규칙이 빠진다.</summary>
    public const string TreatmentSituationKey = "situ.treatment";

    /// <summary>치식 차트를 숨길 때 쓰는 이름(칸 Id 가 아니라 차트 전체).</summary>
    public const string ToothChartId = "patient.chart";

    public static IReadOnlyList<PromptPreset> Styles => Pack.Styles;
    public static IReadOnlyList<PromptRule> Rules => Pack.Rules;
    public static IReadOnlyList<AspectRatio> AspectRatios => Pack.AspectRatios;
    public static IReadOnlyDictionary<string, string[]> SituationHiddenSlots => Pack.SituationHides;

    private static IReadOnlyDictionary<string, string>? _swatchHexes;

    /// <summary>색 칸 선택지의 키 → 색 견본 색(#RRGGBB). 선택 창이 예제 그림 대신 보여 준다.</summary>
    public static IReadOnlyDictionary<string, string> SwatchHexes => _swatchHexes ??=
        Pack.Lists.Values.SelectMany(list => list)
            .Where(o => o.Hex is not null)
            .GroupBy(o => o.Key)
            .ToDictionary(g => g.Key, g => g.First().Hex!);
}
