using System.IO;
using System.Text.Json;
using DentalImageMaker.Main.Automation;

namespace DentalImageMaker.Forms;

/// <summary>
/// 사용자 설정. %AppData%\DentalImageMaker\settings.json 에 저장해 다음 실행에도 유지한다.
/// (사이트 선택자는 따로 sites.json, 로그인 정보는 WebView2 사용자 폴더에 있다.)
/// </summary>
public sealed class AppSettings
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DentalImageMaker", "settings.json");

    public static string DefaultOutputFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "DentalImageMaker");

    /// <summary>받은 그림·영상을 날짜별 하위 폴더로 저장하는 곳.</summary>
    public string OutputFolder { get; set; } = DefaultOutputFolder;

    /// <summary>
    /// 날짜 폴더(yyyyMMdd)를 저장 폴더로 골랐으면 그 위 폴더로 바꾼다.
    /// 그대로 두면 날짜 폴더 안에 날짜 폴더가 또 생겨(…\20261216\20261216) 그림이 엉뚱한 곳에 쌓인다.
    /// </summary>
    public static string OutputRoot(string folder)
    {
        var trimmed = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        var parent = Path.GetDirectoryName(trimmed);
        return name.Length == 8 && name.All(char.IsAsciiDigit) && !string.IsNullOrEmpty(parent) ? parent : folder;
    }

    public AiProvider LastProvider { get; set; } = AiProvider.Gemini;

    /// <summary>프롬프트에 주인공 치과의사 묘사를 넣을지.</summary>
    public bool IncludeDentist { get; set; } = true;

    /// <summary>프롬프트에 치과위생사 묘사를 넣을지. 위생사가 안 나오는 장면도 많아서 기본은 끈다.</summary>
    public bool IncludeHygienist { get; set; }

    /// <summary>프롬프트에 환자 설정을 넣을지. 칸마다 기본이 '지정 안 함'이라 켜 둬도 고른 것만 붙는다.</summary>
    public bool IncludePatient { get; set; } = true;

    /// <summary>사용자가 만든 묶음(칸 구성 편집)을 프롬프트에 넣을지(묶음 Id → 켬). 없으면 켠다.</summary>
    public Dictionary<string, bool> IncludeGroups { get; set; } = [];

    /// <summary>만들 장면: false = 치과 상황(진료실 장면), true = 환자 입안(입안 클로즈업).</summary>
    public bool MouthMode { get; set; }

    /// <summary>만들 장면이 치과 내부(사람 없는 공간)인지. 켜져 있으면 MouthMode 보다 앞선다.</summary>
    public bool InteriorMode { get; set; }

    /// <summary>인물 설정 칸에서 고른 값(칸 Id → 선택지 Key). 다음 실행에도 같은 주인공으로 시작한다.</summary>
    public Dictionary<string, string> SlotSelections { get; set; } = [];

    /// <summary>치식 차트(FDI 번호 → 상태 Key). 정상인 치아는 저장하지 않는다.</summary>
    public Dictionary<int, string> ToothChart { get; set; } = [];

    /// <summary>'내용' 칸에서 규칙으로 추가한 사용자 규칙. 기본 규칙 뒤에 붙는다.</summary>
    public List<CustomRule> CustomRules { get; set; } = [];

    /// <summary>마지막으로 고른 화풍 이름. 다음 실행에도 같은 화풍으로 시작한다.</summary>
    public string StyleName { get; set; } = "";

    /// <summary>손으로 적어 '이어서 보내기'로 보낸 수정 요청. 새것이 앞, 칩으로 다시 쓴다.</summary>
    public List<string> EditRequests { get; set; } = [];

    /// <summary>대기열이 연속으로 이만큼 실패하면 한도에 걸린 것으로 보고 멈춘다.</summary>
    public int MaxConsecutiveFailures { get; set; } = 3;

    /// <summary>랜덤 생성 장 수(아래 장면 비율로 나눠 번갈아 만든다). 화면에서 바꾼다.</summary>
    public int DailyCount { get; set; } = 10;

    /// <summary>랜덤 생성 장면 비율(치과 상황 : 환자 입안 : 치과 내부, 칸마다 0~10). 장 수를 이 비율로 나눈다.</summary>
    public int DailyRatioScene { get; set; } = 1;

    public int DailyRatioMouth { get; set; } = 1;

    public int DailyRatioInterior { get; set; } = 1;

    /// <summary>왼쪽 상세 설정 패널을 펴 둘지(타이틀바 ☰ 로 접는다).</summary>
    public bool SettingsPanelOpen { get; set; } = true;

    /// <summary>아래 결과 줄을 펴 둘지(머리글의 ▾ 로 접는다).</summary>
    public bool ResultsPanelOpen { get; set; } = true;

    /// <summary>랜덤 · 직접 생성으로 받은 그림과 그 조합, 좋아요 · 삭제 여부. 좋아요 · 직접 생성은 올리고 삭제는 내리는 가중치가 된다.</summary>
    public List<TasteEntry> DailyHistory { get; set; } = [];

    /// <summary>연속 장면 창의 장면 순서 · 켬 · 고친 글 · 구도 그림. 비어 있으면 팩의 기본 장면을 쓴다.</summary>
    public List<StorySceneSetting> StoryScenes { get; set; } = [];

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath));
                if (loaded is not null)
                {
                    if (string.IsNullOrWhiteSpace(loaded.OutputFolder))
                        loaded.OutputFolder = DefaultOutputFolder;
                    loaded.OutputFolder = OutputRoot(loaded.OutputFolder);
                    if (loaded.MaxConsecutiveFailures < 1)
                        loaded.MaxConsecutiveFailures = 3;
                    if (loaded.DailyCount < 1)
                        loaded.DailyCount = 10;
                    loaded.DailyRatioScene = Math.Clamp(loaded.DailyRatioScene, 0, 10);
                    loaded.DailyRatioMouth = Math.Clamp(loaded.DailyRatioMouth, 0, 10);
                    loaded.DailyRatioInterior = Math.Clamp(loaded.DailyRatioInterior, 0, 10);
                    return loaded;
                }
            }
        }
        catch
        {
            // 설정 파일이 없거나 깨졌으면 기본값으로 시작한다.
        }

        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(
                SettingsPath,
                JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // 저장 실패는 무시(이번 실행에만 적용된다).
        }
    }
}

/// <summary>사용자가 직접 추가한 규칙 한 줄(켜짐 여부까지 저장).</summary>
public sealed class CustomRule
{
    public string Text { get; set; } = "";
    public bool IsOn { get; set; } = true;
}

/// <summary>연속 장면 한 컷의 설정. Text 가 null 이면 팩의 글을 그대로 쓴다(팩이 바뀌면 따라간다).</summary>
public sealed class StorySceneSetting
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Text { get; set; }
    public bool IsOn { get; set; } = true;

    /// <summary>구도 · 포즈만 따라 할 그림 경로. 없으면 빈 값.</summary>
    public string Composition { get; set; } = "";
}

/// <summary>랜덤 조합 그림 한 장: 파일, 칸 Id → 선택지 Key(화풍은 "style" → 이름), 좋아요.</summary>
public sealed class TasteEntry
{
    public string Path { get; set; } = "";
    public string Date { get; set; } = "";
    public Dictionary<string, string> Picks { get; set; } = [];
    public bool Liked { get; set; }

    /// <summary>이 그림을 만든 프롬프트(결과 칸 '프롬프트 보기'). 이 기록이 생기기 전 그림은 빈 값.</summary>
    public string Prompt { get; set; } = "";

    /// <summary>랜덤이 아니라 내가 직접 골라 생성한 그림. 좋아요와 거의 같게 친다(직접 고른 것이 곧 취향).</summary>
    public bool Manual { get; set; }

    /// <summary>사용자가 결과 칸에서 지운 그림. 이 조합의 선택지는 다음 랜덤에서 덜 뽑힌다.</summary>
    public bool Deleted { get; set; }

    /// <summary>지운 때(yyyy-MM-dd HH:mm). 지우지 않았으면 빈 값.</summary>
    public string DeletedAt { get; set; } = "";
}
