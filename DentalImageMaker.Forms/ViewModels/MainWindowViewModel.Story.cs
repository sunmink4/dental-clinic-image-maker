using System.IO;
using CommunityToolkit.Mvvm.Input;
using DentalImageMaker.Forms.UI.Views;
using DentalImageMaker.Main.Automation;
using DentalImageMaker.Main.Prompts;

namespace DentalImageMaker.Forms.ViewModels;

/// <summary>
/// 연속 장면: 그림 한 장을 기준으로 방문 → 진료 → 귀가를 같은 인물 · 화풍 · 공간으로 이어 만든다.
/// 한 채팅에서 차례로 보내되(기준 그림에 없던 사람도 앞 컷과 이어지게), 컷마다 기준 그림을 다시 첨부해
/// 뒤로 갈수록 얼굴이 바뀌는 것을 막고, 중간에 멈췄다 다른 채팅에서 이어 돌려도 되게 한다.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>장면마다 달라지는 칸이라 인물 묘사에서 뺀다(마스크 · bib · 자세는 장면 글이 정한다).</summary>
    private static readonly string[] StorySceneSlots = ["dentist.mask", "hygienist.mask", "patient.cover", "patient.state"];

    /// <summary>연속 장면 창을 연다. 결과 그림에서 열면 그 그림이, ☰ 에서 열면 첨부 첫 장이나 가장 최근 결과가 기준이 된다.</summary>
    [RelayCommand]
    private async Task MakeStoryAsync(ResultItem? item)
    {
        if (item is { IsImage: false })
        {
            Status = "영상은 기준 그림으로 쓸 수 없습니다.";
            return;
        }
        var basePath = item?.Path
            ?? References.FirstOrDefault(File.Exists)
            ?? Results.FirstOrDefault(r => r.IsImage && r.Exists)?.Path
            ?? "";
        var plan = new StoryPlan(Pack.Story, _settings.StoryScenes, basePath);
        var window = new StoryWindow(plan, ReadClipboardImages) { Owner = System.Windows.Application.Current.MainWindow };
        var ok = window.ShowDialog() == true;
        // 닫기만 해도 고친 순서 · 글 · 구도 그림은 남긴다.
        _settings.StoryScenes = plan.ToSettings();
        _settings.Save();
        if (!ok)
            return;

        var items = CreateStoryItems(plan);
        // 한도에 걸려 멈춰도 남은 장면을 '대기열 실행'으로 이어 갈 수 있게 먼저 모두 넣는다.
        foreach (var i in items)
            Queue.Add(i);
        if (IsBusy)
        {
            Status = $"연속 장면 {items.Count}컷을 대기열에 넣었습니다. 지금 작업이 끝나면 '대기열 실행'을 누르세요.";
            return;
        }
        await RunItemsAsync(items);
    }

    private List<QueueItem> CreateStoryItems(StoryPlan plan)
    {
        var picks = Results.FirstOrDefault(r => string.Equals(r.Path, plan.BasePath, StringComparison.OrdinalIgnoreCase))?.Picks
            ?? _settings.DailyHistory.LastOrDefault(e => string.Equals(e.Path, plan.BasePath, StringComparison.OrdinalIgnoreCase))?.Picks;
        var style = Styles.FirstOrDefault(s => s.Name == picks?.GetValueOrDefault(StyleKey))?.Before;
        var notes = StoryCharacterNotes(picks);
        var stamp = DateTime.Now.ToString("HHmm");

        return plan.Scenes.Where(s => s.IsOn && !string.IsNullOrWhiteSpace(s.Text)).Select((s, i) =>
        {
            var hasComposition = s.HasComposition && File.Exists(s.Composition);
            // 접수 · 상담처럼 진료가 아닌 컷에는 핸드피스 · 장갑 · 치아 규칙을 붙이지 않는다(필요한 것은 장면 글에 있다).
            var rules = Rules.Where(r => r.IsOn && (s.Treatment || !(r.Rule.TreatmentOnly || r.Rule.SkipInInterior))).Select(r => r.Rule);
            return new QueueItem
            {
                Name = $"story{stamp}_{i + 1:00}_{s.Name}",
                Prompt = PromptBuilder.BuildStory(SelectedAspect, s.Text, hasComposition, style, notes, rules),
                Provider = Provider,
                Kind = GenerationKind.Image,
                NewChat = i == 0,
                References = hasComposition ? [plan.BasePath, s.Composition] : [plan.BasePath],
            };
        }).ToList();
    }

    /// <summary>
    /// 의사 · 위생사 · 환자의 생김새 문장. 기준 그림이 이 앱에서 만든 것이면 그때 고른 조합을, 아니면 지금 화면의 의료진 설정을 쓴다.
    /// 환자는 화면 설정이 기준 그림과 다를 수 있어 조합 기록이 있을 때만 적는다.
    /// </summary>
    private string StoryCharacterNotes(IReadOnlyDictionary<string, string>? picks)
    {
        var sentences = new List<string>();
        foreach (var id in new[] { "dentist", "hygienist", "patient" })
        {
            if (!Groups.TryGetValue(id, out var slots))
                continue;
            var fromPicks = picks is not null && slots.Any(s => picks.ContainsKey(s.Id));
            if (!fromPicks && id == "patient")
                continue;
            string KeyOf(string slotId) => fromPicks ? picks!.GetValueOrDefault(slotId) ?? "" : SlotById(slotId).Selected.Key;

            foreach (var slot in slots.Where(s => !StorySceneSlots.Contains(s.Id) && !IsLayoutHidden(s)))
            {
                var key = KeyOf(slot.Id);
                if (key is "" or PromptLibrary.PatientFromReferenceKey
                    || slot.Definition.OmitWhen is { } omit && omit.Matches(KeyOf(omit.Slot)))
                    continue;
                if (slot.Definition.AllOptions.FirstOrDefault(o => o.Key == key) is { Text.Length: > 0 } option)
                    sentences.Add(option.Text.Replace("{who}", slot.Subject));
            }
        }
        return string.Join(" ", sentences);
    }
}
