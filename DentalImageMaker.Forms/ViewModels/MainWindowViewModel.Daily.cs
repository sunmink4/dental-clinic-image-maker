using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DentalImageMaker.Forms.UI.Views;
using DentalImageMaker.Main.Automation;
using DentalImageMaker.Main.Prompts;

namespace DentalImageMaker.Forms.ViewModels;

/// <summary>
/// 랜덤 생성: 버튼을 누르면 N장(기본 10, 치과 상황 · 환자 입안 · 치과 내부 돌아가며)을 랜덤 조합으로 만들고, 결과에 좋아요를 누르면
/// 그 조합의 선택지가 다음 랜덤에서 더 자주 뽑힌다. 쌓인 좋아요로 '내 취향'을 보여 주고 화면에 적용할 수 있다.
/// </summary>
public partial class MainWindowViewModel
{
    private const string StyleKey = "style";
    private const string ModeKey = "mode";
    private const int HistoryLimit = 500;
    private static readonly Random Rng = new();

    /// <summary>랜덤 조합을 고르는 중(칸 값을 잠깐 바꿨다 되돌린다). 이때는 settings.json 저장과 프롬프트 칸 갱신을 건너뛴다.</summary>
    private bool _bulkPicking;

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        // 고르는 동안 칸 하나 바뀔 때마다 전체 프롬프트를 다시 만들어 그리면 화면이 멈춘다. 끝나고 한 번만 알린다.
        if (_bulkPicking && e.PropertyName == nameof(FinalPrompt))
            return;
        base.OnPropertyChanged(e);
    }

    private const int MaxDailyCount = 50;

    /// <summary>랜덤 생성 장 수(1~50, 기본 10). 앱을 켤 때 자동으로 만들지는 않고 버튼을 누를 때만 만든다.</summary>
    public int DailyCount
    {
        get => _settings.DailyCount;
        set
        {
            value = Math.Clamp(value, 1, MaxDailyCount);
            if (value == _settings.DailyCount)
            {
                OnPropertyChanged(); // 범위를 벗어난 값을 넣었으면 칸을 바로잡는다.
                return;
            }
            _settings.DailyCount = value;
            _settings.Save();
            OnPropertyChanged();
            OnRatioChanged();
        }
    }

    [RelayCommand]
    private void IncreaseDailyCount() => DailyCount++;

    [RelayCommand]
    private void DecreaseDailyCount() => DailyCount--;

    private const int MaxRatio = 10;

    /// <summary>타이틀바 비율 창이 열려 있는지(비율 버튼 · 팝업이 함께 쓴다).</summary>
    [ObservableProperty]
    private bool _isRatioOpen;

    /// <summary>랜덤 생성 비율: 치과 상황(0~10).</summary>
    public int RatioScene
    {
        get => _settings.DailyRatioScene;
        set => SetRatio(value, _settings.DailyRatioScene, v => _settings.DailyRatioScene = v);
    }

    /// <summary>랜덤 생성 비율: 환자 입안(0~10).</summary>
    public int RatioMouth
    {
        get => _settings.DailyRatioMouth;
        set => SetRatio(value, _settings.DailyRatioMouth, v => _settings.DailyRatioMouth = v);
    }

    /// <summary>랜덤 생성 비율: 치과 내부(0~10). 팩에 치과 내부 묶음이 없으면 쓰지 않는다.</summary>
    public int RatioInterior
    {
        get => _settings.DailyRatioInterior;
        set => SetRatio(value, _settings.DailyRatioInterior, v => _settings.DailyRatioInterior = v);
    }

    private void SetRatio(int value, int current, Action<int> store, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        value = Math.Clamp(value, 0, MaxRatio);
        if (value != current)
        {
            store(value);
            _settings.Save();
        }
        OnPropertyChanged(name); // 범위를 벗어난 값을 넣었으면 칸을 바로잡는다.
        OnRatioChanged();
    }

    private void OnRatioChanged()
    {
        OnPropertyChanged(nameof(RatioLabel));
        OnPropertyChanged(nameof(RatioPreview));
    }

    /// <summary>"상황+" · "입안-" 처럼 칸 이름과 +/- 를 받아 비율을 1씩 바꾼다(▲▼ · 마우스 휠).</summary>
    [RelayCommand]
    private void AdjustRatio(string arg)
    {
        var delta = arg.EndsWith('+') ? 1 : -1;
        switch (arg.TrimEnd('+', '-'))
        {
            case "scene": RatioScene += delta; break;
            case "mouth": RatioMouth += delta; break;
            case "interior": RatioInterior += delta; break;
        }
    }

    [RelayCommand]
    private void ResetRatio()
    {
        RatioScene = 1;
        RatioMouth = 1;
        RatioInterior = 1;
    }

    /// <summary>팩에 치과 내부 묶음이 있어 랜덤에 치과 내부를 넣을 수 있는지.</summary>
    public bool HasInteriorScene => Pack.Groups.Any(g => g.Mode == GroupMode.Interior && !g.Hidden);

    /// <summary>타이틀바 비율 버튼 글자, 예: "비율 4:3:3".</summary>
    public string RatioLabel => HasInteriorScene
        ? $"비율 {RatioScene}:{RatioMouth}:{RatioInterior}"
        : $"비율 {RatioScene}:{RatioMouth}";

    /// <summary>지금 장 수 · 비율로 실제 몇 장씩 나오는지, 예: "10장 → 치과 상황 4 · 환자 입안 3 · 치과 내부 3".</summary>
    public string RatioPreview
    {
        get
        {
            var plan = DailyPlan(DailyCount);
            var parts = SceneRatios().Select(r => $"{SceneName(r.Scene)} {plan.Count(p => p == r.Scene)}");
            return $"{DailyCount}장 → {string.Join(" · ", parts)}";
        }
    }

    /// <summary>장면마다 비율. 모두 0 이면 똑같이(1:1:1) 본다.</summary>
    private List<(SceneTarget Scene, int Weight)> SceneRatios()
    {
        var list = new List<(SceneTarget, int)> { (SceneTarget.Scene, RatioScene), (SceneTarget.Mouth, RatioMouth) };
        if (HasInteriorScene)
            list.Add((SceneTarget.Interior, RatioInterior));
        if (list.All(r => r.Item2 == 0))
            list = list.Select(r => (r.Item1, 1)).ToList();
        return list;
    }

    /// <summary>
    /// count 장을 비율대로 나누고(남는 장은 나머지가 큰 장면부터, 같으면 앞 장면부터) 골고루 섞은 장면 순서.
    /// 1:1:1 이면 예전처럼 상황 → 입안 → 내부 순으로 돌아간다(10장이면 4 · 3 · 3).
    /// </summary>
    private List<SceneTarget> DailyPlan(int count)
    {
        var ratios = SceneRatios();
        var total = ratios.Sum(r => r.Weight);
        var counts = ratios.Select(r => count * r.Weight / total).ToArray();
        var order = ratios.Select((r, i) => (i, Rem: count * r.Weight % total))
            .Where(x => ratios[x.i].Weight > 0)
            .OrderByDescending(x => x.Rem).ThenBy(x => x.i).Select(x => x.i).ToList();
        for (var k = 0; counts.Sum() < count; k++)
            counts[order[k % order.Count]]++;

        // 장면마다 자기 몫을 고르게 펼쳐(j+0.5)/n 자리에 놓고 자리 순으로 줄 세운다.
        return ratios.SelectMany((r, i) => Enumerable.Range(0, counts[i]).Select(j => (Pos: (j + 0.5) / counts[i], i, r.Scene)))
            .OrderBy(x => x.Pos).ThenBy(x => x.i)
            .Select(x => x.Scene)
            .ToList();
    }

    private static string Today => DateTime.Now.ToString("yyyy-MM-dd");

    private void InitDaily()
    {
        // 지난 랜덤 그림을 결과 칸에 되살린다(껐다 켜도 좋아요를 누를 수 있게). 최근 30장, 새것이 앞.
        foreach (var entry in _settings.DailyHistory.Where(e => !e.Deleted).TakeLast(30).Where(e => File.Exists(e.Path)))
            Results.Insert(0, new ResultItem(entry.Path, AiProvider.Gemini, entry.Prompt, entry.Picks) { IsLiked = entry.Liked });
    }

    /// <summary>지금 랜덤 조합을 N장 만든다(타이틀바 · 결과 칸 버튼).</summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task MakeDailyAsync()
    {
        // 치과 상황 → 환자 입안 → 치과 내부 순으로 돌아가며 만든다(팩에 치과 내부 묶음이 없으면 둘만).
        // 조합은 화면의 칸 값을 실제로 바꿔 가며 만드므로, 그동안은 저장 · 프롬프트 다시 그리기를 멈추고(_bulkPicking)
        // 한 장마다 창에 차례를 넘겨 멈춘 것처럼 보이지 않게 한다(창을 내리거나 옮길 수 있다).
        EnsureTodayFolder();
        var count = DailyCount;
        var plan = DailyPlan(count);
        var items = new List<QueueItem>(count);
        _bulkPicking = true;
        try
        {
            var taste = TasteCounts();
            for (var i = 0; i < count; i++)
            {
                Status = $"랜덤 조합 고르는 중… {i + 1}/{count}";
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                items.Add(CreateRandomItem(i + 1, plan[i], taste));
            }
        }
        finally
        {
            _bulkPicking = false;
            OnPropertyChanged(nameof(FinalPrompt));
        }
        Status = $"랜덤 {RatioPreview}을 만듭니다. 마음에 드는 그림에 ♡ 를 누르면 취향이 쌓입니다.";
        await RunItemsAsync(items);
    }

    /// <summary>
    /// 칸마다 좋아요 가중치로 선택지를 뽑아 프롬프트를 만든다. 화면에서 고른 값은 끝나면 그대로 되돌린다.
    /// target 장면(치과 상황 / 환자 입안 / 치과 내부)으로 만든다. 첨부·이어서 보내기·내용 칸은 비운 채 만든다.
    /// </summary>
    private QueueItem CreateRandomItem(int index, SceneTarget scene, IReadOnlyDictionary<(string, string), Taste> taste)
    {
        var slots = AllSlots.ToList();
        var snapshot = slots.Select(s => (Slot: s, s.Selected)).ToList();
        var (target, video, cont, free, style) = (SceneTarget, IsVideoKind, ContinueChat, FreeText, SelectedStyle);
        var refs = References.ToList();
        try
        {
            SceneTarget = scene;
            IsVideoKind = false;
            ContinueChat = false;
            FreeText = "";
            References.Clear();

            SelectedStyle = Pick(Styles, s => s.Name, StyleKey, taste);
            // 순서가 중요하다: 상황이 먼저 칸을 숨기고, 성별이 먼저 헤어 목록을 바꾼다(AllSlots 순서).
            // 그래서 보이는지는 칸마다 그때 확인한다(숨은 칸은 프롬프트에 안 들어가니 뽑지 않는다).
            foreach (var slot in slots)
            {
                if (slot.VideoOnly || !slot.IsVisible || ReferenceSlots.Contains(slot))
                    continue;
                var options = slot.Options.Where(o => o.Key != PromptLibrary.PatientFromReferenceKey).ToList();
                if (options.Count > 0)
                    slot.Selected = Pick(options, o => o.Key, slot.Id, taste);
            }

            var picks = CurrentPicks();

            return new QueueItem
            {
                Name = $"daily_{SceneKey(scene)}_{DateTime.Now:yyyyMMdd_HHmmss}_{index}",
                Prompt = FinalPrompt,
                Provider = Provider,
                Kind = GenerationKind.Image,
                NewChat = true,
                Picks = picks,
            };
        }
        finally
        {
            SceneTarget = target;
            IsVideoKind = video;
            ContinueChat = cont;
            FreeText = free;
            SelectedStyle = style;
            foreach (var r in refs)
                References.Add(r);
            foreach (var (slot, selected) in snapshot)
            {
                if (!slot.Options.Contains(selected))
                    continue; // 성별이 되돌아가며 헤어 목록이 바뀌는 중이면 SyncVariants 뒤에 다시 맞는다.
                slot.Selected = selected;
            }
        }
    }

    /// <summary>지금 화면의 조합: 장면 · 화풍 · 보이는 칸마다 고른 선택지.</summary>
    private Dictionary<string, string> CurrentPicks()
    {
        var picks = new Dictionary<string, string>
        {
            [ModeKey] = SceneKey(SceneTarget),
            [StyleKey] = SelectedStyle?.Name ?? "",
        };
        foreach (var slot in AllSlots.Where(s => s.IsVisible && !s.VideoOnly && !ReferenceSlots.Contains(s)))
            picks[slot.Id] = slot.Selected.Key;
        return picks;
    }

    private static string SceneKey(SceneTarget t) => t switch
    {
        SceneTarget.Mouth => "mouth",
        SceneTarget.Interior => "interior",
        _ => "scene",
    };

    private static string SceneName(SceneTarget t) => t switch
    {
        SceneTarget.Mouth => "환자 입안",
        SceneTarget.Interior => "치과 내부",
        _ => "치과 상황",
    };

    /// <summary>좋아요를 누른 것, 또는 직접 생성하고 지우지 않은 것 — 취향으로 치는 기록.</summary>
    private static bool IsPositive(TasteEntry e) => e.Liked || (e.Manual && !e.Deleted);

    /// <summary>
    /// 가중치: 좋아요 받은 만큼 크게, 직접 생성한 만큼 거의 그만큼 크게, 지운 만큼 작게, 그냥 보이고 넘어간 것은 조금 작게.
    /// 0 이 되지는 않아서 지운 선택지도 아주 가끔은 다시 나온다(다른 조합에선 좋을 수 있으니).
    /// </summary>
    private static T Pick<T>(IReadOnlyList<T> options, Func<T, string> key, string slotId,
        IReadOnlyDictionary<(string, string), Taste> taste)
    {
        var weights = options.Select(o =>
        {
            var t = taste.GetValueOrDefault((slotId, key(o)));
            var neutral = t.Shown - t.Liked - t.Manual - t.Deleted;
            return (1.0 + 3.0 * t.Liked + 2.5 * t.Manual) / (1.0 + 0.25 * neutral + 1.0 * t.Deleted);
        }).ToList();
        var roll = Rng.NextDouble() * weights.Sum();
        for (var i = 0; i < options.Count; i++)
        {
            roll -= weights[i];
            if (roll <= 0)
                return options[i];
        }
        return options[^1];
    }

    /// <summary>Liked = 좋아요, Manual = 좋아요 없이 직접 생성(안 지움), Deleted = 지움. 한 장은 이 셋 중 하나로만 센다.</summary>
    private readonly record struct Taste(int Liked, int Manual, int Deleted, int Shown);

    private Dictionary<(string, string), Taste> TasteCounts()
    {
        var counts = new Dictionary<(string, string), Taste>();
        foreach (var entry in _settings.DailyHistory)
            foreach (var (slotId, key) in entry.Picks)
            {
                var t = counts.GetValueOrDefault((slotId, key));
                var manual = entry.Manual && !entry.Liked && !entry.Deleted;
                counts[(slotId, key)] = new Taste(
                    t.Liked + (entry.Liked ? 1 : 0),
                    t.Manual + (manual ? 1 : 0),
                    t.Deleted + (entry.Deleted ? 1 : 0),
                    t.Shown + 1);
            }
        return counts;
    }

    /// <summary>랜덤 · 직접 생성 항목을 받았으면 조합을 기록한다(좋아요 · 삭제를 누를 수 있게). 영상도 남긴다.</summary>
    private void RecordTaste(QueueItem item, IReadOnlyList<string> files)
    {
        var file = files.FirstOrDefault();
        if (file is null || item.Picks is null)
            return;
        _settings.DailyHistory.Add(new TasteEntry { Path = file, Date = Today, Picks = new(item.Picks), Manual = item.Manual, Prompt = item.Prompt });
        while (_settings.DailyHistory.Count > HistoryLimit)
            _settings.DailyHistory.RemoveAt(0);
        _settings.Save();
        OnPropertyChanged(nameof(TasteSummary));
    }

    [RelayCommand]
    private void ToggleLike(ResultItem item)
    {
        if (item.Picks is null)
            return;
        item.IsLiked = !item.IsLiked;
        var entry = _settings.DailyHistory.FirstOrDefault(e => string.Equals(e.Path, item.Path, StringComparison.OrdinalIgnoreCase));
        if (entry is null)
            _settings.DailyHistory.Add(entry = new TasteEntry { Path = item.Path, Date = Today, Picks = new(item.Picks), Prompt = item.Prompt });
        entry.Liked = item.IsLiked;
        _settings.Save();
        OnPropertyChanged(nameof(TasteSummary));
        Status = item.IsLiked ? "좋아요! 이 조합이 다음 랜덤에 더 자주 나옵니다." : "좋아요를 취소했습니다.";
    }

    /// <summary>
    /// 결과 그림을 휴지통으로 보내고 결과 칸에서 뺀다. 랜덤 그림이면 '삭제'로 기록해 그 조합을 덜 뽑는다
    /// (기록은 파일이 없어도 남긴다).
    /// </summary>
    [RelayCommand]
    private void DeleteResult(ResultItem item)
    {
        try
        {
            if (File.Exists(item.Path))
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(item.Path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        }
        catch (Exception ex)
        {
            Status = "지우지 못했습니다: " + ex.Message;
            return;
        }
        Results.Remove(item);
        References.Remove(item.Path);

        if (item.Picks is not null)
        {
            var entry = _settings.DailyHistory.FirstOrDefault(e => string.Equals(e.Path, item.Path, StringComparison.OrdinalIgnoreCase));
            if (entry is null)
                _settings.DailyHistory.Add(entry = new TasteEntry { Path = item.Path, Date = Today, Picks = new(item.Picks), Prompt = item.Prompt });
            entry.Liked = false;
            entry.Deleted = true;
            entry.DeletedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            _settings.Save();
            OnPropertyChanged(nameof(TasteSummary));
            Status = "휴지통으로 보냈습니다. 이 조합은 다음 랜덤에 덜 나옵니다(직접 생성한 것도 취향에서 뺍니다).";
        }
        else
        {
            Status = "휴지통으로 보냈습니다.";
        }
    }

    /// <summary>칸마다 가장 많이 지운 선택지(2번 이상만).</summary>
    private Dictionary<string, (string Key, int Count)> TopDeleted() =>
        _settings.DailyHistory.Where(e => e.Deleted)
            .SelectMany(e => e.Picks)
            .GroupBy(p => p.Key)
            .Select(g => (Slot: g.Key, Top: g.GroupBy(p => p.Value).Select(v => (Key: v.Key, Count: v.Count())).MaxBy(v => v.Count)))
            .Where(x => x.Top.Count >= 2)
            .ToDictionary(x => x.Slot, x => x.Top);

    /// <summary>칸마다 좋아요 · 직접 생성을 가장 많이 받은 선택지(칸 Id → (Key, 수)).</summary>
    private Dictionary<string, (string Key, int Likes)> TopLiked() =>
        _settings.DailyHistory.Where(IsPositive)
            .SelectMany(e => e.Picks)
            .GroupBy(p => p.Key)
            .ToDictionary(
                g => g.Key,
                g => g.GroupBy(p => p.Value).Select(v => (Key: v.Key, Likes: v.Count())).MaxBy(v => v.Likes));

    /// <summary>쌓인 좋아요로 본 내 취향(칸마다 가장 많이 고른 것). 결과 칸 '내 취향' 버튼 툴팁.</summary>
    public string TasteSummary
    {
        get
        {
            var liked = _settings.DailyHistory.Count(e => e.Liked);
            var manual = _settings.DailyHistory.Count(e => e.Manual && !e.Liked && !e.Deleted);
            var deleted = _settings.DailyHistory.Count(e => e.Deleted);
            if (liked == 0 && manual == 0 && deleted == 0)
                return "아직 기록이 없습니다. 마음에 드는 그림에 ♡ 를, 별로인 것은 삭제를 누르세요. 직접 생성한 것도 취향으로 남습니다.";
            var top = TopLiked();
            var lines = new List<string> { $"좋아요 {liked}장 · 직접 생성 {manual}장 · 삭제 {deleted}장 / 전체 {_settings.DailyHistory.Count}장 기준" };
            if (top.TryGetValue(StyleKey, out var s))
                lines.Add($"화풍: {s.Key} ♥{s.Likes}");
            foreach (var slot in AllSlots)
            {
                if (!top.TryGetValue(slot.Id, out var t) || string.IsNullOrEmpty(t.Key))
                    continue;
                var name = OptionName(slot, t.Key);
                lines.Add($"{slot.Group} · {slot.Title}: {name} ♥{t.Likes}");
            }
            var disliked = TopDeleted();
            if (disliked.Count > 0)
            {
                lines.Add("");
                lines.Add("자주 지운 것:");
                if (disliked.TryGetValue(StyleKey, out var ds))
                    lines.Add($"화풍: {ds.Key} ✕{ds.Count}");
                foreach (var slot in AllSlots)
                    if (disliked.TryGetValue(slot.Id, out var d) && !string.IsNullOrEmpty(d.Key))
                        lines.Add($"{slot.Group} · {slot.Title}: {OptionName(slot, d.Key)} ✕{d.Count}");
            }
            lines.Add("");
            lines.Add("누르면 이 취향(좋아요 · 직접 생성)을 왼쪽 설정에 적용합니다.");
            lines.Add("학습된 것을 빼려면 ☰ 메뉴 → 취향 관리.");
            return string.Join(Environment.NewLine, lines);
        }
    }

    private static string OptionName(OptionSlot slot, string key)
    {
        // 헤어처럼 목록이 성별 따라 바뀌는 칸은 지금 목록에 없을 수 있다.
        var all = slot.Options.Concat(slot.Definition.AllOptions);
        return all.FirstOrDefault(o => o.Key == key)?.Name ?? key;
    }

    /// <summary>좋아요 · 직접 생성으로 학습된 선택지를 보여 주고, 고른 것을 취향 기록에서 빼는 창(☰ 메뉴).</summary>
    private void ManageTaste()
    {
        var slots = AllSlots.ToDictionary(s => s.Id);
        var rows = _settings.DailyHistory.Where(IsPositive)
            .SelectMany(e => e.Picks.Select(p => (p.Key, p.Value, e.Liked)))
            .Where(p => p.Key != ModeKey && !string.IsNullOrEmpty(p.Value))
            .GroupBy(p => (SlotId: p.Key, Key: p.Value))
            .Select(g =>
            {
                var liked = g.Count(p => p.Liked);
                string slotName, name;
                if (g.Key.SlotId == StyleKey)
                    (slotName, name) = ("화풍", g.Key.Key);
                else if (slots.TryGetValue(g.Key.SlotId, out var slot))
                    (slotName, name) = ($"{slot.Group} · {slot.Title}", OptionName(slot, g.Key.Key));
                else
                    (slotName, name) = (g.Key.SlotId, g.Key.Key); // 지금 팩에 없는 칸
                return new TasteRow(g.Key.SlotId, g.Key.Key, slotName, name, liked, g.Count() - liked);
            })
            .OrderBy(r => r.Slot == "화풍" ? "" : r.Slot)
            .ThenByDescending(r => r.Liked + r.Manual)
            .ToList();

        var window = new TasteWindow(rows, ForgetTaste) { Owner = System.Windows.Application.Current.MainWindow };
        window.ShowDialog();
    }

    /// <summary>
    /// 한 선택지를 취향 기록에서 뺀다: 모든 기록의 조합에서 그 칸 값을 지워 좋아요 · 직접 생성 · 삭제 어느 쪽으로도 세지 않는다
    /// (다음 랜덤에서 보통 확률로 돌아간다). 그림의 다른 칸 기록과 ♡ 표시는 그대로 둔다.
    /// </summary>
    private void ForgetTaste(TasteRow row)
    {
        foreach (var entry in _settings.DailyHistory)
            if (entry.Picks.TryGetValue(row.SlotId, out var key) && key == row.Key)
                entry.Picks.Remove(row.SlotId);
        _settings.Save();
        OnPropertyChanged(nameof(TasteSummary));
        Status = $"'{row.Name}' 을(를) 취향 기록에서 뺐습니다.";
    }

    /// <summary>칸마다 좋아요를 가장 많이 받은 선택지를 화면 설정에 넣는다.</summary>
    [RelayCommand]
    private void ApplyTaste()
    {
        var top = TopLiked();
        if (top.Count == 0)
        {
            Status = "아직 좋아요가 없습니다.";
            return;
        }
        // 장면은 지금 고른 그대로 두고, 상황 · 입안 칸 모두에 넣는다(안 보이는 쪽 칸은 바꿔 두기만 한다).
        if (top.TryGetValue(StyleKey, out var s) && Styles.FirstOrDefault(x => x.Name == s.Key) is { } style)
            SelectedStyle = style;
        foreach (var slot in AllSlots.Where(x => !x.VideoOnly))
            if (top.TryGetValue(slot.Id, out var t))
                slot.SelectByKey(t.Key);
        Status = "좋아요 · 직접 생성이 많은 선택지로 설정을 바꿨습니다.";
    }
}
