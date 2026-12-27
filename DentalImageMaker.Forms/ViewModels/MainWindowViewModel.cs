using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DentalImageMaker.Forms.UI.Views;
using DentalImageMaker.Main.Automation;
using DentalImageMaker.Main.Prompts;
using DentalImageMaker.Main.Services;
using Microsoft.Win32;

namespace DentalImageMaker.Forms.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private readonly IGenerationService _generation;
    private readonly IBrowserSessionService _browser;
    private readonly AppSettings _settings;
    private CancellationTokenSource? _cts;

    public MainWindowViewModel(IGenerationService generation, IBrowserSessionService browser, AppSettings settings)
    {
        _generation = generation;
        _browser = browser;
        _settings = settings;

        Rules = new(PromptLibrary.Rules.Select(r => new RuleOption(r)));
        foreach (var custom in settings.CustomRules.Where(c => !string.IsNullOrWhiteSpace(c.Text)))
            Rules.Add(new RuleOption(new PromptRule(custom.Text, custom.Text, true), isCustom: true, isOn: custom.IsOn));
        foreach (var rule in Rules)
            HookRule(rule);
        // 저장해 둔 인물 설정을 되살린다(헤어처럼 다른 칸에 따라 바뀌는 목록은 그 칸을 먼저 고른 뒤 맞춘다).
        _sceneTarget = settings.InteriorMode ? SceneTarget.Interior : settings.MouthMode ? SceneTarget.Mouth : SceneTarget.Scene;
        InitSlots();

        foreach (var tooth in AllTeeth)
        {
            var key = settings.ToothChart.GetValueOrDefault(tooth.Number);
            tooth.Condition = DentalChart.Conditions.FirstOrDefault(c => c.Key == key && !string.IsNullOrEmpty(key)) ?? DentalChart.Normal;
        }

        ApplySituation();

        _selectedStyle = Styles.FirstOrDefault(s => s.Name == settings.StyleName) ?? Styles[0];
        _selectedAspect = AspectRatios[0];
        EditRequests = new(settings.EditRequests.Where(r => !string.IsNullOrWhiteSpace(r)));
        // 첨부를 넣고 빼면 첨부 문장이 붙고 빠지고, 첨부가 대신 정하는 칸(구도 · 포즈)이 숨고 나타난다.
        References.CollectionChanged += (_, _) => ApplySituation();
        _provider = settings.LastProvider;
        _outputFolder = settings.OutputFolder;
        _isSettingsPanelOpen = settings.SettingsPanelOpen;
        _isResultsPanelOpen = settings.ResultsPanelOpen;
        InitDaily();
        if (PromptLibrary.LoadError is { } packError)
            Status = packError;
    }

    // ---------- 선택지 ----------

    public IReadOnlyList<PromptPreset> Styles => PromptLibrary.Styles;
    public IReadOnlyList<AspectRatio> AspectRatios => PromptLibrary.AspectRatios;
    /// <summary>손으로 적어 보낸 수정 요청(새것이 앞). 누르면 내용에 붙는다.</summary>
    public ObservableCollection<string> EditRequests { get; }
    public ObservableCollection<RuleOption> Rules { get; }

    public ObservableCollection<string> References { get; } = [];
    public ObservableCollection<QueueItem> Queue { get; } = [];
    public ObservableCollection<ResultItem> Results { get; } = [];

    // ---------- 입력 상태 ----------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGemini), nameof(IsChatGpt), nameof(CanUseVideo))]
    private AiProvider _provider;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FinalPrompt), nameof(IsImageKind))]
    private bool _isVideoKind;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FinalPrompt))]
    private PromptPreset _selectedStyle;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FinalPrompt))]
    private AspectRatio _selectedAspect;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FinalPrompt))]
    private string _freeText = "";

    // ---------- 칸 (팩에서 만든다) ----------
    // 칸 구성 · 이름 · 주어 · 선택지는 Packs/dental.json 의 groups 에 있다. 여기서는 묶음별로 꺼내 화면에 건넨다.

    private static PromptPack Pack => PromptLibrary.Pack;

    private Dictionary<string, IReadOnlyList<OptionSlot>>? _groups;
    private Dictionary<string, OptionSlot>? _slotById;

    private Dictionary<string, IReadOnlyList<OptionSlot>> Groups => _groups ??=
        Pack.Groups.ToDictionary(g => g.Id, g => (IReadOnlyList<OptionSlot>)g.Slots.Select(d => new OptionSlot(d)).ToList());

    /// <summary>
    /// 칸을 만들고 저장해 둔 선택을 되살린 뒤 변경을 듣는다(헤어처럼 다른 칸에 따라 바뀌는 목록은 그 칸을 먼저 고른 뒤 맞춘다).
    /// 칸 구성을 바꾸면 RebuildSlots 가 이걸 다시 부른다.
    /// </summary>
    private void InitSlots()
    {
        foreach (var id in VariantDrivers)
            SlotById(id).SelectByKey(_settings.SlotSelections.GetValueOrDefault(id));
        SyncVariants();
        foreach (var slot in CharacterSlots)
            slot.SelectByKey(_settings.SlotSelections.GetValueOrDefault(slot.Id));
        foreach (var slot in AllSlots)
            slot.PropertyChanged += OnSlotChanged;
    }

    private void OnSlotChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(OptionSlot.Selected) || sender is not OptionSlot slot)
            return;
        if (slot == Situation || slot.Id == ReferenceUseId || OmitDrivers.Contains(slot.Id))
            ApplySituation();
        if (VariantDrivers.Contains(slot.Id))
            SyncVariants();
        if (CharacterSlots.Contains(slot))
            SaveCharacter();
        if (slot == PatientGender)
            OnPropertyChanged(nameof(ReferenceLabel));
        OnPropertyChanged(nameof(FinalPrompt));
    }

    /// <summary>팩을 다시 읽은 뒤(목록 · 칸 구성 편집) 칸을 새로 만든다. 고른 값은 settings.json 의 키로 이어진다.</summary>
    private void RebuildSlots()
    {
        foreach (var slot in AllSlots)
            slot.PropertyChanged -= OnSlotChanged;
        _groups = null;
        _slotById = null;
        _variantDrivers = null;
        _omitDrivers = null;
        _groupViews = null;
        InitSlots();
        ApplySituation();
        OnPropertyChanged(string.Empty); // 칸 목록 · 묶음 표시를 모두 다시 읽게 한다.
    }

    // ---------- 화면의 묶음 (팩에서 그린다) ----------
    // 팩의 groups 순서대로 그린다. 사용자가 만든 묶음(보호자 등)은 인물 묶음(주어가 있는 기본 묶음) 바로 뒤에 붙는다.
    // top 인 묶음(치과 상황 · 환자 입안)은 '만들 장면' 바로 아래, 나머지는 화풍 아래 본문에 그린다.

    /// <summary>화면에 그리는 모든 묶음(팩 순서, 사용자 묶음은 인물 뒤).</summary>
    public IReadOnlyList<GroupView> GroupViews => _groupViews ??= BuildGroupViews();
    private IReadOnlyList<GroupView>? _groupViews;

    public IEnumerable<GroupView> TopGroups => GroupViews.Where(g => g.Group.Top);
    public IEnumerable<GroupView> MainGroups => GroupViews.Where(g => !g.Group.Top);

    private List<GroupView> BuildGroupViews()
    {
        var builtIn = Pack.Groups.Where(g => !g.IsCustom).ToList();
        var custom = Pack.Groups.Where(g => g.IsCustom);
        var lastPerson = builtIn.FindLastIndex(g => !string.IsNullOrEmpty(g.Subject));
        var ordered = builtIn.Take(lastPerson + 1).Concat(custom).Concat(builtIn.Skip(lastPerson + 1));
        var views = ordered.Select(g => new GroupView(g, Groups[g.Id], IncludeSetting(g), PickOptionCommand, ResetGroup, () =>
        {
            SaveCharacter();
            OnPropertyChanged(nameof(IncludePatient));
            OnPropertyChanged(nameof(FinalPrompt));
        })).ToList();
        foreach (var view in views)
            view.SetMode(SceneTarget);
        return views;
    }

    /// <summary>저장된 '프롬프트에 넣기' 값. 예전 판의 의사 · 위생사 · 환자 설정을 이어받고, 없으면 팩의 처음 값.</summary>
    private bool IncludeSetting(SlotGroup group)
    {
        if (_settings.IncludeGroups.TryGetValue(group.Id, out var on))
            return on;
        return group.Id switch
        {
            "dentist" => _settings.IncludeDentist,
            "hygienist" => _settings.IncludeHygienist,
            "patient" => _settings.IncludePatient,
            _ => group.IncludedByDefault,
        };
    }

    private GroupView? GroupViewOf(string id) => GroupViews.FirstOrDefault(g => g.Id == id);

    /// <summary>그 묶음을 프롬프트에 넣는지(칸 구성 편집에서 숨긴 묶음은 넣지 않는다).</summary>
    private bool IsIncluded(string id) => GroupViewOf(id) is { } g && g.IsIncluded && !g.Group.Hidden;

    /// <summary>환자 묶음을 넣는지(치식 차트 · 첨부 환자 확인이 본다).</summary>
    public bool IncludePatient => IsIncluded("patient");

    /// <summary>프롬프트 조립에서 자리를 따로 정해 둔 기본 묶음. 그 밖의 묶음(사용자 · 팩에 새로 더한 묶음)은 인물 뒤에 붙는다.</summary>
    private static readonly string[] KnownGroups = ["situation", ReferenceGroupId, "dentist", "hygienist", "patient", "treatment", "mouth", "interior", "camera"];

    /// <summary>칸 구성 편집에서 숨긴 칸이거나 숨긴 묶음의 칸인지.</summary>
    private bool IsLayoutHidden(OptionSlot slot) =>
        slot.Definition.Hidden || Pack.Groups.Any(g => g.Hidden && g.Slots.Any(d => d.Id == slot.Id));

    private OptionSlot SlotById(string id) =>
        (_slotById ??= Groups.Values.SelectMany(g => g).ToDictionary(s => s.Id)).TryGetValue(id, out var slot)
            ? slot
            : throw new KeyNotFoundException($"팩에 없는 칸입니다: {id}");

    /// <summary>다른 칸의 선택지 목록을 바꾸는 칸(예: 성별 → 헤어 목록).</summary>
    private IReadOnlySet<string> VariantDrivers => _variantDrivers ??=
        Pack.Groups.SelectMany(g => g.Slots).SelectMany(d => d.Variants).Select(v => v.When.Slot).ToHashSet();
    private IReadOnlySet<string>? _variantDrivers;

    /// <summary>다른 칸을 숨기게 하는 칸(예: 가운 '없음' → 가운 색상 숨김). 팩의 omitWhen.</summary>
    private IReadOnlySet<string> OmitDrivers => _omitDrivers ??=
        Pack.Groups.SelectMany(g => g.Slots).Select(d => d.OmitWhen?.Slot).OfType<string>().ToHashSet();
    private IReadOnlySet<string>? _omitDrivers;

    /// <summary>주인공 치과의사. 기본값은 20대 후반 여성·낮은 포니테일·흰 가운+네이비 스크럽·마스크 착용.</summary>
    public IReadOnlyList<OptionSlot> DentistSlots => Groups["dentist"];

    public IReadOnlyList<OptionSlot> HygienistSlots => Groups["hygienist"];

    /// <summary>환자. 모든 칸의 기본값은 '지정 안 함'이라 고른 것만 프롬프트에 붙는다.</summary>
    public IReadOnlyList<OptionSlot> PatientSlots => Groups["patient"];

    /// <summary>접수·상담·진료 중·결제 같은 장면의 큰 틀. 화면에서는 '종류' 바로 아래에 둔다.</summary>
    public IReadOnlyList<OptionSlot> SituationSlots => Groups["situation"];

    /// <summary>무슨 치료를 어느 치아에 하는지 + 진료실. 입안 장면은 이게 구체적이어야 잘 나온다.</summary>
    public IReadOnlyList<OptionSlot> TreatmentSlots => Groups["treatment"];

    /// <summary>환자 입안 모드의 칸: 범위·방향·머리 방향·고개 돌림·벌림·볼 당김·손. 이 모드에서는 카메라의 시점·앵글·샷을 숨긴다(겹치므로).</summary>
    public IReadOnlyList<OptionSlot> MouthSlots => Groups["mouth"];

    /// <summary>치과 내부(공간) 장면의 칸: 공간 · 인테리어 스타일 · 조명 · 사람 · 구도. 팩에 없으면(예전 사용자 팩) 빈 목록.</summary>
    public IReadOnlyList<OptionSlot> InteriorSlots => Groups.GetValueOrDefault("interior") ?? [];

    /// <summary>카메라 구도 칸들. 칸을 누르면 예제 그림 카드가 있는 선택 창이 뜬다.</summary>
    public IReadOnlyList<OptionSlot> CameraSlots => Groups["camera"];

    /// <summary>첨부 이미지 쓰임 묶음(따라 할 것 · 뺄 것). 예전 사용자 팩에 없으면 빈 목록.</summary>
    private const string ReferenceGroupId = "reference";
    private const string ReferenceUseId = "reference.use";
    private IReadOnlyList<OptionSlot> ReferenceSlots => Groups.GetValueOrDefault(ReferenceGroupId) ?? [];

    /// <summary>고른 '첨부에서 따라 할 것'. 첨부가 없거나 지정 안 함이면 null.</summary>
    private OptionSlot? ActiveReferenceUse =>
        References.Count > 0 ? ReferenceSlots.FirstOrDefault(s => s.Id == ReferenceUseId && s.IsVisible && s.IsSet) : null;

    // 치과 장면 로직(상황 · 첨부 환자)이 직접 보는 칸.
    private OptionSlot Situation => SlotById("treatment.situation");
    private OptionSlot PatientGender => SlotById("patient.gender");

    /// <summary>상담·양치·접수처럼 진료 중이 아닌 상황을 골랐는지. 이때 진료용 규칙은 빠진다.</summary>
    public bool IsNonTreatmentSituation =>
        Situation.IsVisible && Situation.IsSet && Situation.Selected.Key != PromptLibrary.TreatmentSituationKey;

    /// <summary>치식 차트를 보일지(접수·수납처럼 입안이 안 보이는 상황에서는 숨긴다).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FinalPrompt))]
    private bool _showToothChart = true;

    /// <summary>만들 장면: 치과 상황(진료실 장면) / 환자 입안(입안 클로즈업) / 치과 내부(사람 없는 공간).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSceneMode), nameof(IsMouthMode), nameof(IsInteriorMode), nameof(FinalPrompt), nameof(ReferenceLabel))]
    private SceneTarget _sceneTarget;

    public bool IsSceneMode
    {
        get => SceneTarget == SceneTarget.Scene;
        set { if (value) SceneTarget = SceneTarget.Scene; }
    }

    public bool IsMouthMode
    {
        get => SceneTarget == SceneTarget.Mouth;
        set { if (value) SceneTarget = SceneTarget.Mouth; }
    }

    public bool IsInteriorMode
    {
        get => SceneTarget == SceneTarget.Interior;
        set { if (value) SceneTarget = SceneTarget.Interior; }
    }

    partial void OnSceneTargetChanged(SceneTarget value)
    {
        ApplySituation();
        SaveCharacter();
    }

    /// <summary>
    /// 지금 모드와 치과 상황에 맞지 않는 칸을 숨긴다(숨긴 칸은 프롬프트에서도 빠진다). 고른 값은 남겨 둔다.
    /// 묶음의 mode(치과 상황 / 환자 입안 / 둘 다), 상황표(situationHides), 환자 입안에서 겹치는 칸(hiddenInMouthMode),
    /// 칸 구성 편집에서 숨긴 칸, omitWhen 에 걸린 칸 — 모두 팩에 적힌 대로 정한다. 영상 전용 칸은 OnIsVideoKindChanged 가 맡는다.
    /// </summary>
    private void ApplySituation()
    {
        var hidden = SceneTarget == SceneTarget.Scene
            ? PromptLibrary.SituationHiddenSlots.GetValueOrDefault(Situation.Selected.Key) ?? []
            : [];
        // 첨부에서 구도 · 포즈를 따르면 같은 것을 정하는 칸은 모순이라 숨긴다.
        var referenceHidden = References.Count > 0
            && ReferenceSlots.FirstOrDefault(s => s.Id == ReferenceUseId && !IsLayoutHidden(s)) is { } use
                ? Pack.ReferenceHides.GetValueOrDefault(use.Selected.Key) ?? []
                : [];
        foreach (var group in Pack.Groups)
        {
            var modeShown = group.Mode.Shows(SceneTarget);
            foreach (var slot in Groups[group.Id].Where(s => !s.VideoOnly))
                slot.IsVisible = modeShown && !hidden.Contains(slot.Id) && !referenceHidden.Contains(slot.Id)
                    && !(IsMouthMode && slot.Definition.HiddenInMouthMode)
                    && !(IsInteriorMode && slot.Definition.HiddenInInterior);
        }
        foreach (var slot in AllSlots.Where(s => IsLayoutHidden(s) || IsOmitted(s)))
            slot.IsVisible = false;
        foreach (var view in GroupViews)
            view.SetMode(SceneTarget);
        ShowToothChart = !IsInteriorMode && !Pack.Group("patient").Hidden && !hidden.Contains(PromptLibrary.ToothChartId);
        OnPropertyChanged(nameof(FinalPrompt));
    }

    // ---------- 환자 입안 ----------

    /// <summary>
    /// settings.json 에 저장하는 칸(카메라 구도 말고 모두, 팩 순서). 카메라 구도는 매번 고른다.
    /// 순서가 중요하다: 상황이 먼저 칸을 숨기고, 성별이 먼저 헤어 목록을 바꾼다(랜덤 생성이 이 순서로 뽑는다).
    /// </summary>
    private IEnumerable<OptionSlot> CharacterSlots =>
        Pack.Groups.Where(g => g.Id != "camera").SelectMany(g => Groups[g.Id]);

    private IEnumerable<OptionSlot> AllSlots => CameraSlots.Concat(CharacterSlots);

    // ---------- 치식 차트 ----------
    // 화면 배치는 진료 차트와 같다: 환자 오른쪽이 화면 왼쪽. 위 18…11 | 21…28, 아래 48…41 | 31…38.

    public IReadOnlyList<ToothItem> UpperRightTeeth { get; } = DentalChart.UpperRight.Select(n => new ToothItem(n)).ToList();
    public IReadOnlyList<ToothItem> UpperLeftTeeth { get; } = DentalChart.UpperLeft.Select(n => new ToothItem(n)).ToList();
    public IReadOnlyList<ToothItem> LowerRightTeeth { get; } = DentalChart.LowerRight.Select(n => new ToothItem(n)).ToList();
    public IReadOnlyList<ToothItem> LowerLeftTeeth { get; } = DentalChart.LowerLeft.Select(n => new ToothItem(n)).ToList();

    private IEnumerable<ToothItem> AllTeeth => UpperRightTeeth.Concat(UpperLeftTeeth).Concat(LowerLeftTeeth).Concat(LowerRightTeeth);

    public IReadOnlyList<ToothCondition> ToothConditions => DentalChart.Conditions;

    /// <summary>정상이 아닌 치아 목록(한국어). 차트 아래에 보여 준다.</summary>
    public string ToothChartSummary
    {
        get
        {
            var lines = AllTeeth.Where(t => t.Condition != DentalChart.Normal)
                .OrderBy(t => t.Number)
                .Select(t => $"{DentalChart.KoreanName(t.Number)}: {t.Condition.Name}")
                .ToList();
            return lines.Count == 0 ? "치아를 눌러 고른 뒤(여러 개 가능) 아래 상태를 누르세요." : string.Join(Environment.NewLine, lines);
        }
    }

    [RelayCommand]
    private void ToggleTooth(ToothItem tooth) => tooth.IsSelected = !tooth.IsSelected;

    /// <summary>고른 치아들에 상태를 넣고 선택을 푼다.</summary>
    [RelayCommand]
    private void ApplyToothCondition(ToothCondition condition)
    {
        var selected = AllTeeth.Where(t => t.IsSelected).ToList();
        if (selected.Count == 0)
        {
            Status = "먼저 치식 차트에서 치아를 눌러 고르세요.";
            return;
        }
        foreach (var tooth in selected)
        {
            tooth.Condition = condition;
            tooth.IsSelected = false;
        }
        OnToothChartChanged();
    }

    [RelayCommand]
    private void ClearToothChart()
    {
        foreach (var tooth in AllTeeth)
        {
            tooth.Condition = DentalChart.Normal;
            tooth.IsSelected = false;
        }
        OnToothChartChanged();
    }

    private void OnToothChartChanged()
    {
        _settings.ToothChart = AllTeeth.Where(t => t.Condition != DentalChart.Normal)
            .ToDictionary(t => t.Number, t => t.Condition.Key);
        _settings.Save();
        OnPropertyChanged(nameof(ToothChartSummary));
        OnPropertyChanged(nameof(FinalPrompt));
    }

    private string ToothChartSentence() =>
        DentalChart.BuildSentence(AllTeeth.OrderBy(t => t.Number).Select(t => (t.Number, t.Condition)));

    /// <summary>
    /// 다른 칸에 따라 바뀌는 목록을 맞춘다(팩의 variants). 남성을 고르면 헤어 목록도 남성용으로 바뀌어,
    /// 여성 헤어가 남은 채 모순된 프롬프트가 나가지 않는다.
    /// </summary>
    private void SyncVariants()
    {
        foreach (var slot in Groups.Values.SelectMany(g => g).Where(s => s.Definition.Variants.Count > 0))
        {
            var variant = slot.Definition.Variants.FirstOrDefault(v => v.When.Matches(SlotById(v.When.Slot).Selected.Key));
            slot.SwapOptions(variant?.Options ?? slot.Definition.Options);
        }
    }

    /// <summary>묶음의 칸을 모두 첫 항목(기본값)으로. 바뀐 목록을 맞춘 뒤 그 칸도 첫 항목으로 돌린다.</summary>
    private void ResetGroup(IReadOnlyList<OptionSlot> slots)
    {
        foreach (var slot in slots)
            slot.Selected = slot.Options[0];
        SyncVariants();
        foreach (var slot in slots.Where(s => s.Definition.Variants.Count > 0))
            slot.Selected = slot.Options[0];
    }

    /// <summary>팩의 omitWhen 조건에 걸려 문장을 빼는 칸인지(가운 없음 → 가운 색상, 첨부 환자 → 헤어·옷).</summary>
    private bool IsOmitted(OptionSlot slot) =>
        slot.Definition.OmitWhen is { } when && when.Matches(SlotById(when.Slot).Selected.Key);

    private void SaveCharacter()
    {
        if (_bulkPicking)
            return; // 랜덤 조합을 고르는 중엔 값이 끝나면 되돌아가니 저장하지 않는다.
        _settings.MouthMode = IsMouthMode;
        _settings.InteriorMode = IsInteriorMode;
        foreach (var group in GroupViews.Where(g => g.HasToggle))
            _settings.IncludeGroups[group.Id] = group.IsIncluded;
        // 예전 판으로 돌아가도 이어지게 옛 칸에도 적어 둔다.
        _settings.IncludeDentist = GroupViewOf("dentist")?.IsIncluded ?? _settings.IncludeDentist;
        _settings.IncludeHygienist = GroupViewOf("hygienist")?.IsIncluded ?? _settings.IncludeHygienist;
        _settings.IncludePatient = GroupViewOf("patient")?.IsIncluded ?? _settings.IncludePatient;
        foreach (var slot in CharacterSlots)
            _settings.SlotSelections[slot.Id] = slot.Selected.Key;
        _settings.Save();
    }

    // ---------- 카메라 구도 ----------

    /// <summary>칸을 누르면 예제 그림 카드 선택 창을 띄운다(카메라·인물 칸 공통).</summary>
    [RelayCommand]
    private void PickOption(OptionSlot slot)
    {
        var window = new OptionPickerWindow(slot, OutputFolder) { Owner = System.Windows.Application.Current.MainWindow };
        var picked = window.ShowDialog() == true ? window.Picked : null;
        if (window.ExamplesChanged)
            foreach (var s in AllSlots)
                s.RefreshThumbnail();
        if (picked is not null)
            slot.Selected = picked;
        if (window.EditListRequested)
            EditLists(slot);
    }

    /// <summary>
    /// 선택지 목록 편집 창을 연다. slot 을 주면 그 칸이 지금 쓰는 목록(남성이면 남성 헤어)을 먼저 보여 준다.
    /// 저장할 때마다 팩을 다시 읽어 칸에 바로 반영한다.
    /// </summary>
    [RelayCommand]
    private void EditLists(OptionSlot? slot)
    {
        var listId = slot is null
            ? null
            : slot.Definition.Variants.FirstOrDefault(v => ReferenceEquals(v.Options, slot.Options))?.ListId ?? slot.Definition.ListId;
        var window = new ListEditorWindow(Pack, listId, ReloadPack, AskGeminiAsync) { Owner = System.Windows.Application.Current.MainWindow };
        window.ShowDialog();
    }

    /// <summary>칸 구성 편집 창을 연다: 묶음 · 칸 보이기/숨기기, 새 묶음 · 칸 만들기. 저장하면 칸을 새로 만든다.</summary>
    [RelayCommand]
    private void EditLayout()
    {
        var window = new LayoutEditorWindow(ReloadPack, AskGeminiAsync) { Owner = System.Windows.Application.Current.MainWindow };
        window.ShowDialog();
    }

    /// <summary>
    /// 선택지 추천용: Gemini 새 채팅에 글로 묻는다. 브라우저는 화면에 붙어 있어야 돌아가므로 Gemini 화면을 먼저 보여 준다.
    /// 대기열이 도는 중이면 같은 화면을 쓰므로 묻지 않는다.
    /// </summary>
    private async Task<GenerationResult> AskGeminiAsync(string prompt, IProgress<string> progress, CancellationToken ct)
    {
        if (IsBusy)
            return GenerationResult.Fail("생성 대기열이 도는 중입니다. 끝난 뒤 다시 눌러 주세요.");
        ProviderShown?.Invoke(AiProvider.Gemini);
        var result = await _generation.AskTextAsync(AiProvider.Gemini, prompt, progress, ct);
        if (Provider != AiProvider.Gemini)
            ProviderShown?.Invoke(Provider);
        return result;
    }

    /// <summary>팩을 다시 읽어 모든 칸의 선택지를 새 목록으로 바꾼다. 고른 값은 키로 이어진다.</summary>
    private void ReloadPack()
    {
        SaveCharacter();
        PromptLibrary.Reload();
        ColorSwatch.ClearCache();
        RebuildSlots();
        SaveCharacter();
        OnPropertyChanged(nameof(HasInteriorScene));
        OnRatioChanged();
        Status = PromptLibrary.LoadError ?? "저장해 바로 반영했습니다.";
    }

    /// <summary>예제 그림이 없는 카메라 구도 선택지에 방금 받은 첫 그림을 예제로 넣는다.</summary>
    private void AddMissingExamples(QueueItem item, IEnumerable<string> files)
    {
        if (item.Kind != GenerationKind.Image || item.ExampleKeys.Count == 0)
            return;
        var image = files.FirstOrDefault(f =>
            Path.GetExtension(f).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp");
        if (image is null)
            return;

        var added = item.ExampleKeys.Where(k => ExampleStore.AddIfMissing(k, image)).ToList();
        if (added.Count == 0)
            return;
        foreach (var s in AllSlots)
            s.RefreshThumbnail();
    }

    /// <summary>프롬프트에 붙일 인물·카메라 문장. 인물이 먼저, 카메라가 뒤.</summary>
    private IEnumerable<string> OptionSentences()
    {
        // 상황·진료 내용·치식을 먼저 둬야 모델이 '무엇을 그리는지'를 놓치지 않는다.
        // 숨긴 칸(지금 상황에 맞지 않는 칸)은 고른 값이 남아 있어도 넣지 않는다.
        // 입안 범위는 상황 바로 뒤에 둔다: 화면에 어디까지 들어오는지가 가장 먼저 정해져야 한다.
        // 지금 장면에 보이는 묶음의 머리 문장(팩의 lead, 예: 치과 내부 → 공간이 주제)을 맨 앞에 둔다.
        foreach (var group in GroupViews.Where(g => g.IsModeShown && g.IsIncluded && !string.IsNullOrWhiteSpace(g.Group.Lead)))
            yield return group.Group.Lead;
        // 첨부를 어디에 쓰는지 먼저 말한다. '뺄 것'은 이어서 보내기(이전 그림 수정)에도 맞는다.
        if (ActiveReferenceUse is { } use)
            yield return use.PromptText;
        if (References.Count > 0 || ContinueChat)
            foreach (var slot in ReferenceSlots.Where(s => s.Id != ReferenceUseId && s.IsVisible))
                yield return slot.PromptText;
        foreach (var slot in SituationSlots.Concat(MouthSlots).Concat(InteriorSlots).Concat(TreatmentSlots).Where(s => s.IsVisible))
            yield return slot.PromptText;
        if (IncludePatient && !IsInteriorMode)
        {
            if (ShowToothChart)
                yield return ToothChartSentence();
            // 입안 클로즈업에서도 성별·나이는 넣는다. 빼면 모델이 아무렇게나(흔히 남성으로) 그린다.
            // 헤어·옷처럼 넓은 구도를 부르는 묘사만 아래(!IsIntraoral)에서 뺀다.
            if (IsIntraoral && PatientGender.IsVisible)
                yield return PatientGender.PromptText;
        }

        // 입안 클로즈업에서는 얼굴·머리·복장 묘사가 넓은 구도를 불러오므로 뺀다(손·기구·치아만 보이는 장면).
        if (!IsIntraoral)
        {
            // 의료진 얼굴이 화면 밖인 구도: 나이·헤어·마스크·안경 문장이 있으면 모델이 얼굴을 그리려 든다.
            // 의사는 몸통이 보이니 가운·스크럽만 남기고(팩의 keepWhenFacesHidden), 위생사는 손만 나오니 전부 뺀다.
            // 가운을 안 입으면 가운 색상, 첨부 이미지의 환자를 쓰면 헤어·옷 문장은 모순이라 뺀다(팩의 omitWhen).
            var facesHidden = StaffFacesHidden;
            if (IsIncluded("dentist") && !IsMouthMode)
                foreach (var text in SlotSentences(DentistSlots, facesHidden))
                    yield return text;
            if (IsIncluded("hygienist") && !IsMouthMode)
                foreach (var text in SlotSentences(HygienistSlots, facesHidden))
                    yield return text;
            if (IncludePatient)
                foreach (var text in SlotSentences(PatientSlots, facesHidden: false))
                    yield return text;
            // 사용자 묶음(보호자 등)과 팩에 새로 더한 묶음은 인물 뒤에 붙는다(보이는 칸만).
            foreach (var group in GroupViews.Where(g => !KnownGroups.Contains(g.Id) && g.IsIncluded && !g.Group.Hidden))
                foreach (var text in SlotSentences(group.Slots, facesHidden: false))
                    yield return text;
        }

        // 영상 전용 칸은 영상일 때만, 샷 크기는 입안 범위를 안 골랐을 때만 보인다.
        foreach (var slot in CameraSlots.Where(s => s.IsVisible))
            yield return slot.PromptText;
    }

    /// <summary>보이는 칸의 문장. omitWhen 에 걸린 칸과, 얼굴이 화면 밖일 때 얼굴 쪽 칸은 뺀다.</summary>
    private IEnumerable<string> SlotSentences(IEnumerable<OptionSlot> slots, bool facesHidden) =>
        slots.Where(s => s.IsVisible && !IsOmitted(s) && !(facesHidden && !s.Definition.KeepWhenFacesHidden))
            .Select(s => s.PromptText);

    /// <summary>의료진 얼굴이 화면 밖인 구도인지(팩의 facesHiddenKeys, 예: 시점 '의사 뒤 위에서').</summary>
    private bool StaffFacesHidden =>
        AllSlots.Any(s => Pack.FacesHiddenKeys.Contains(s.Selected.Key));

    /// <summary>입안 클로즈업 장면인지(팩의 closeUpKeys: 입안 범위가 클로즈업이거나 샷 크기가 ECU).</summary>
    private bool IsIntraoral =>
        AllSlots.Any(s => s.IsVisible && s.IsSet && Pack.CloseUpKeys.Contains(s.Selected.Key));

    partial void OnIsVideoKindChanged(bool value)
    {
        foreach (var slot in CameraSlots.Where(s => s.VideoOnly))
            slot.IsVisible = value && !IsLayoutHidden(slot);
    }

    /// <summary>켜면 지금 열린 채팅에 이어서 보낸다(머리말·화풍 없이 수정 요청만).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FinalPrompt))]
    private bool _continueChat;

    /// <summary>왼쪽 상세 설정 패널을 펼쳤는지. 접으면 브라우저가 넓어진다(MainWindow 가 열 너비를 바꾼다).</summary>
    [ObservableProperty]
    private bool _isSettingsPanelOpen = true;

    partial void OnIsSettingsPanelOpenChanged(bool value)
    {
        _settings.SettingsPanelOpen = value;
        _settings.Save();
        OnPropertyChanged(nameof(SettingsPanelMenuText));
    }

    // ---------- 타이틀바 ☰ 메뉴 ----------
    // 편집 버튼들이 왼쪽 패널 맨 아래에 있어 한참 내려야 하므로(요청) ☰ 에서 바로 연다.

    /// <summary>☰ 메뉴가 열려 있는지.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMainMenuClosed))]
    private bool _isMainMenuOpen;

    /// <summary>메뉴가 열린 동안 ☰ 를 누르면 바깥 클릭으로 닫힌 뒤 다시 열리지 않게, 그동안은 ☰ 가 클릭을 받지 않는다.</summary>
    public bool IsMainMenuClosed => !IsMainMenuOpen;

    public string SettingsPanelMenuText => IsSettingsPanelOpen ? "왼쪽 설정 패널 접기" : "왼쪽 설정 패널 펴기";

    /// <summary>☰ 메뉴 항목: 메뉴를 닫고 그 일을 한다.</summary>
    [RelayCommand]
    private void RunMenu(string? what)
    {
        IsMainMenuOpen = false;
        switch (what)
        {
            case "panel": IsSettingsPanelOpen = !IsSettingsPanelOpen; break;
            case "layout": EditLayout(); break;
            case "lists": EditLists(null); break;
            case "taste": ManageTaste(); break;
            case "story": _ = MakeStoryAsync(null); break;
            case "pack": OpenPromptPack(); break;
            case "sites": OpenSiteSettings(); break;
        }
    }

    /// <summary>아래 결과 줄을 펼쳤는지. 접으면 머리글만 남고 브라우저가 넓어진다.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultsToggleText))]
    private bool _isResultsPanelOpen = true;

    public string ResultsToggleText => IsResultsPanelOpen ? "▾" : "▸";

    partial void OnIsResultsPanelOpenChanged(bool value)
    {
        _settings.ResultsPanelOpen = value;
        _settings.Save();
    }

    [RelayCommand]
    private void ToggleResultsPanel() => IsResultsPanelOpen = !IsResultsPanelOpen;

    [ObservableProperty]
    private string _outputName = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TodayFolder))]
    private string _outputFolder;

    /// <summary>오늘 받은 그림이 들어갈 날짜 폴더(저장 폴더\yyyyMMdd).</summary>
    public string TodayFolder => Path.Combine(OutputFolder, DateTime.Now.ToString("yyyyMMdd"));

    /// <summary>오늘 날짜 폴더가 없으면 만든다(날짜가 바뀐 뒤 처음 생성할 때 새 폴더가 생긴다).</summary>
    private string EnsureTodayFolder()
    {
        var folder = TodayFolder;
        Directory.CreateDirectory(folder);
        OnPropertyChanged(nameof(TodayFolder));
        return folder;
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GenerateCommand), nameof(RunQueueCommand), nameof(StopCommand), nameof(MakeDailyCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string _status = "오른쪽 브라우저에서 Gemini·ChatGPT 에 한 번 로그인하면 다음부터는 유지됩니다.";

    public bool IsGemini
    {
        get => Provider == AiProvider.Gemini;
        set { if (value) Provider = AiProvider.Gemini; }
    }

    public bool IsChatGpt
    {
        get => Provider == AiProvider.ChatGpt;
        set { if (value) Provider = AiProvider.ChatGpt; }
    }

    public bool IsImageKind
    {
        get => !IsVideoKind;
        set => IsVideoKind = !value;
    }

    public bool CanUseVideo => Provider == AiProvider.Gemini;

    /// <summary>첨부 칸 머리글 — 환자 입안이거나 환자를 '첨부 이미지의 환자'로 골랐으면 첨부가 곧 환자 사진이다.</summary>
    public string ReferenceLabel =>
        IsMouthMode || (IsSceneMode && PatientGender.Selected.Key == PromptLibrary.PatientFromReferenceKey) ? "환자 이미지 (첨부)" : "참고 이미지 (첨부)";

    private GenerationKind Kind => IsVideoKind ? GenerationKind.Video : GenerationKind.Image;

    /// <summary>
    /// 사진을 첨부하고 그림 화풍(웹툰 등)을 고르면 모델이 사진의 실사 느낌을 그대로 따라 그린다 — 첨부는 인물 · 구도 참고일 뿐이라고 못 박는다.
    /// </summary>
    private string? ReferenceStyleSentence =>
        References.Count > 0 && !string.IsNullOrWhiteSpace(SelectedStyle?.Before) && !SelectedStyle.IsPhoto
            ? ActiveReferenceUse is not null
                ? "Draw the final image entirely in the art style described above, not as a photograph."
                : "Use the attached image only as a reference for the person's identity and the composition; draw the final image entirely in the art style described above, not as a photograph."
            : null;

    public string FinalPrompt => PromptBuilder.Build(
        Kind, ContinueChat, SelectedStyle, null, SelectedAspect,
        Rules.Where(r => r.IsOn && !(r.Rule.TreatmentOnly && (IsNonTreatmentSituation || IsInteriorMode))
            && !(r.Rule.SkipInInterior && IsInteriorMode)).Select(r => r.Rule),
        FreeText, OptionSentences().Append(ReferenceStyleSentence));

    partial void OnSelectedStyleChanged(PromptPreset value)
    {
        _settings.StyleName = value?.Name ?? "";
        _settings.Save();
    }

    /// <summary>손으로 적어 '이어서 보내기'로 보낸 수정 요청을 칩으로 등록한다(같은 글은 앞으로 옮긴다, 30개까지).</summary>
    private void RegisterEditRequest(string text)
    {
        text = text.Trim();
        if (text.Length == 0)
            return;
        EditRequests.Remove(text);
        EditRequests.Insert(0, text);
        while (EditRequests.Count > 30)
            EditRequests.RemoveAt(EditRequests.Count - 1);
        _settings.EditRequests = EditRequests.ToList();
        _settings.Save();
    }

    [RelayCommand]
    private void RemoveEditRequest(string text)
    {
        if (!EditRequests.Remove(text))
            return;
        _settings.EditRequests = EditRequests.ToList();
        _settings.Save();
    }

    /// <summary>MainWindow 가 화면 전환(브라우저 보이기)을 처리하도록 알린다.</summary>
    public event Action<AiProvider>? ProviderShown;

    partial void OnProviderChanged(AiProvider value)
    {
        if (value != AiProvider.Gemini)
            IsVideoKind = false;
        _settings.LastProvider = value;
        _settings.Save();
        ShowProvider(value);
    }

    /// <summary>해당 서비스의 브라우저를 보이게 하고 페이지를 준비한다(로그인 화면이 바로 뜨도록).</summary>
    public void ShowProvider(AiProvider provider)
    {
        ProviderShown?.Invoke(provider);
        _ = PrepareAsync(provider);
    }

    private async Task PrepareAsync(AiProvider provider)
    {
        try
        {
            await _browser.GetDriverAsync(provider);
        }
        catch (Exception ex)
        {
            Status = "브라우저를 띄우지 못했습니다(WebView2 런타임 확인): " + ex.Message;
        }
    }

    // ---------- 명령 ----------

    [RelayCommand]
    private void AppendChip(string chip)
    {
        FreeText = string.IsNullOrWhiteSpace(FreeText) ? chip : FreeText.TrimEnd() + ", " + chip;
        ContinueChat = true;
    }

    private void HookRule(RuleOption rule)
    {
        rule.PropertyChanged += (_, _) =>
        {
            if (rule.IsCustom)
                SaveCustomRules();
            OnPropertyChanged(nameof(FinalPrompt));
        };
    }

    private void SaveCustomRules()
    {
        _settings.CustomRules = Rules.Where(r => r.IsCustom)
            .Select(r => new CustomRule { Text = r.Rule.Text, IsOn = r.IsOn })
            .ToList();
        _settings.Save();
    }

    /// <summary>'내용' 칸의 줄마다 사용자 규칙으로 추가하고 칸을 비운다(같은 문장이 두 번 붙지 않게).</summary>
    [RelayCommand]
    private void AddFreeTextToRules()
    {
        var lines = (FreeText ?? "")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => l.Length > 0)
            .Distinct()
            .ToList();
        if (lines.Count == 0)
        {
            Status = "규칙으로 추가할 내용이 없습니다.";
            return;
        }

        var added = 0;
        foreach (var line in lines)
        {
            var existing = Rules.FirstOrDefault(r => r.Rule.Text == line);
            if (existing is not null)
            {
                existing.IsOn = true;
                continue;
            }

            var rule = new RuleOption(new PromptRule(line, line, true), isCustom: true, isOn: true);
            HookRule(rule);
            Rules.Add(rule);
            added++;
        }

        SaveCustomRules();
        FreeText = "";
        Status = $"규칙 {added}개를 추가했습니다.";
        OnPropertyChanged(nameof(FinalPrompt));
    }

    [RelayCommand]
    private void RemoveRule(RuleOption rule)
    {
        if (!rule.IsCustom)
            return;
        Rules.Remove(rule);
        SaveCustomRules();
        OnPropertyChanged(nameof(FinalPrompt));
    }

    [RelayCommand]
    private void AddReferences()
    {
        var dialog = new OpenFileDialog
        {
            Title = "참고 이미지",
            Filter = "이미지|*.png;*.jpg;*.jpeg;*.webp|모든 파일|*.*",
            Multiselect = true,
        };
        if (dialog.ShowDialog() != true)
            return;
        foreach (var file in dialog.FileNames)
            if (!References.Contains(file))
                References.Add(file);
    }

    /// <summary>
    /// 클립보드의 그림을 참고 이미지로 넣는다. 캡처·브라우저에서 "이미지 복사"한 그림(비트맵),
    /// 탐색기에서 복사한 파일, 파일 경로 글자 모두 받는다. 비트맵은 PNG 로 저장해 첨부한다.
    /// </summary>
    [RelayCommand]
    private void PasteReference()
    {
        try
        {
            var added = ReadClipboardImages().Sum(AddReference);
            Status = added > 0 ? $"클립보드에서 참고 이미지 {added}장을 넣었습니다." : "클립보드에 그림이 없습니다.";
        }
        catch (Exception ex)
        {
            // 다른 프로그램이 클립보드를 잡고 있으면 실패할 수 있다.
            Status = "클립보드를 읽지 못했습니다: " + ex.Message;
        }
    }

    /// <summary>클립보드의 그림 파일 경로들(비트맵은 PNG 로 저장해 그 경로). 그림이 없으면 빈 목록.</summary>
    private static List<string> ReadClipboardImages()
    {
        var files = new List<string>();
        if (System.Windows.Clipboard.ContainsFileDropList())
        {
            foreach (string? file in System.Windows.Clipboard.GetFileDropList())
                if (file is not null && IsImageFile(file))
                    files.Add(file);
        }
        else if (System.Windows.Clipboard.ContainsImage() && System.Windows.Clipboard.GetImage() is { } bitmap)
        {
            Directory.CreateDirectory(ClipboardFolder);
            var path = Path.Combine(ClipboardFolder, $"paste_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using (var stream = File.Create(path))
                encoder.Save(stream);
            files.Add(path);
        }
        else if (System.Windows.Clipboard.ContainsText())
        {
            var text = System.Windows.Clipboard.GetText().Trim().Trim('"');
            if (File.Exists(text) && IsImageFile(text))
                files.Add(text);
        }
        return files;
    }

    /// <summary>붙여 넣은 그림을 저장하는 곳(결과 폴더와 섞이지 않게 따로 둔다).</summary>
    private static readonly string ClipboardFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DentalImageMaker", "clipboard");

    private static bool IsImageFile(string path)
        => Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" or ".bmp";

    private int AddReference(string path)
    {
        if (References.Contains(path))
            return 0;
        References.Add(path);
        return 1;
    }

    [RelayCommand]
    private void RemoveReference(string path) => References.Remove(path);

    [RelayCommand]
    private void ClearReferences() => References.Clear();

    /// <summary>받은 결과를 다음 요청의 참고 이미지로 쓴다(체어 원본 → 환자 교체 같은 흐름).</summary>
    [RelayCommand]
    private void UseResultAsReference(ResultItem item)
    {
        if (item.IsImage && !References.Contains(item.Path))
            References.Add(item.Path);
    }

    [RelayCommand]
    private void OpenResult(ResultItem item) => OpenPath(item.Path);

    /// <summary>결과 그림을 만든 프롬프트를 창에 보여 준다(결과 칸 오른쪽 클릭).</summary>
    [RelayCommand]
    private void ShowResultPrompt(ResultItem item)
    {
        var window = new PromptWindow(item.FileName, item.Prompt) { Owner = System.Windows.Application.Current.MainWindow };
        window.ShowDialog();
    }

    [RelayCommand]
    private void OpenOutputFolder()
    {
        OpenPath(EnsureTodayFolder());
    }

    [RelayCommand]
    private void ChangeOutputFolder()
    {
        var dialog = new OpenFolderDialog { Title = "저장 폴더", InitialDirectory = OutputFolder };
        if (dialog.ShowDialog() != true)
            return;
        OutputFolder = AppSettings.OutputRoot(dialog.FolderName);
        _settings.OutputFolder = OutputFolder;
        _settings.Save();
    }

    [RelayCommand]
    private void OpenSiteSettings() => OpenPath(SiteProfileStore.Location);

    /// <summary>프롬프트 팩(칸 · 선택지 · 색 · 화풍 · 규칙)을 연다. 처음이면 기본 팩을 앱 폴더에 꺼내 둔다. 고친 내용은 다시 켜면 반영된다.</summary>
    [RelayCommand]
    private void OpenPromptPack()
    {
        OpenPath(PromptLibrary.ExportUserPack());
        Status = "dental.json 을 고친 뒤 앱을 다시 켜면 반영됩니다. 파일을 지우면 기본 팩으로 돌아갑니다.";
    }

    [RelayCommand]
    private void CopyPrompt() => System.Windows.Clipboard.SetText(FinalPrompt);

    /// <summary>'첨부 이미지의 환자'를 골랐는데 첨부가 없으면 보내지 않는다(이어서 보내기는 이전 그림을 쓰므로 허용).</summary>
    private bool CheckPatientReference()
    {
        if (IncludePatient && PatientGender.IsVisible && !ContinueChat && References.Count == 0
            && PatientGender.Selected.Key == PromptLibrary.PatientFromReferenceKey)
        {
            Status = "환자를 '첨부 이미지의 환자'로 골랐습니다. 참고 이미지에 환자 사진을 첨부해 주세요.";
            return false;
        }
        return true;
    }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task GenerateAsync()
    {
        if (!CheckPatientReference())
            return;
        var item = CreateQueueItem();
        await RunItemsAsync([item]);
    }

    [RelayCommand]
    private void AddToQueue()
    {
        if (!CheckPatientReference())
            return;
        Queue.Add(CreateQueueItem());
        Status = $"대기열 {Queue.Count(q => q.Status == JobStatus.Waiting)}건";
    }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task RunQueueAsync()
        => RunItemsAsync(Queue.Where(q => q.Status is JobStatus.Waiting or JobStatus.Failed).ToList());

    [RelayCommand(CanExecute = nameof(IsBusy))]
    private void Stop() => _cts?.Cancel();

    [RelayCommand]
    private void ClearQueue()
    {
        foreach (var item in Queue.Where(q => q.Status != JobStatus.Running).ToList())
            Queue.Remove(item);
    }

    [RelayCommand]
    private void LoadQueue()
    {
        var dialog = new OpenFileDialog { Title = "대기열 JSON 불러오기", Filter = "JSON|*.json" };
        if (dialog.ShowDialog() != true)
            return;

        try
        {
            var options = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                Converters = { new JsonStringEnumConverter() },
            };
            var entries = JsonSerializer.Deserialize<List<QueueFileEntry>>(File.ReadAllText(dialog.FileName), options) ?? [];
            var baseDir = Path.GetDirectoryName(dialog.FileName)!;
            foreach (var e in entries.Where(e => !string.IsNullOrWhiteSpace(e.Prompt)))
            {
                Queue.Add(new QueueItem
                {
                    Name = string.IsNullOrWhiteSpace(e.Name) ? $"job{Queue.Count + 1}" : e.Name,
                    Prompt = e.Prompt,
                    Provider = e.Provider,
                    Kind = e.Kind,
                    NewChat = e.NewChat,
                    // 상대 경로는 JSON 파일 위치 기준.
                    References = e.References.Select(r => Path.IsPathRooted(r) ? r : Path.Combine(baseDir, r)).ToList(),
                });
            }
            Status = $"{entries.Count}건을 대기열에 넣었습니다.";
        }
        catch (Exception ex)
        {
            Status = "대기열 파일을 읽지 못했습니다: " + ex.Message;
        }
    }

    private bool CanStart() => !IsBusy;

    private QueueItem CreateQueueItem()
    {
        if (ContinueChat)
            RegisterEditRequest(FreeText);
        var name = string.IsNullOrWhiteSpace(OutputName)
            ? $"{(IsVideoKind ? "video" : "image")}_{DateTime.Now:HHmmss}"
            : OutputName.Trim();
        return new QueueItem
        {
            Name = name,
            Prompt = FinalPrompt,
            Provider = Provider,
            Kind = Kind,
            NewChat = !ContinueChat,
            References = References.ToList(),
            // 새로 보내는 생성은 고른 조합을 취향으로 남긴다(이어서 보내기는 수정 요청이라 뺀다).
            Picks = ContinueChat ? null : CurrentPicks(),
            Manual = true,
            ExampleKeys = CameraSlots.Concat(SituationSlots).Concat(MouthSlots).Concat(TreatmentSlots.Where(s => !s.Id.StartsWith("room.", StringComparison.Ordinal)))
                .Where(s => s.IsVisible && s.IsSet)
                .Select(s => s.Selected.Key)
                .Where(k => !string.IsNullOrEmpty(k))
                .ToList(),
        };
    }

    private async Task RunItemsAsync(IReadOnlyList<QueueItem> items)
    {
        if (items.Count == 0)
        {
            Status = "보낼 항목이 없습니다.";
            return;
        }

        IsBusy = true;
        _cts = new CancellationTokenSource();
        var failures = 0;
        var progress = new Progress<string>(s => Status = s);

        try
        {
            foreach (var item in items)
            {
                if (string.IsNullOrWhiteSpace(item.Prompt))
                    continue;

                if (!Queue.Contains(item))
                    Queue.Add(item);

                // 진행 상황을 볼 수 있게 해당 서비스 화면으로 바꾼다.
                Provider = item.Provider;
                ProviderShown?.Invoke(item.Provider);

                item.Status = JobStatus.Running;
                var folder = EnsureTodayFolder();
                var request = new GenerationRequest
                {
                    Prompt = item.Prompt,
                    ReferenceImages = item.References,
                    Kind = item.Kind,
                    NewChat = item.NewChat,
                    OutputPathWithoutExtension = UniquePath(Path.Combine(folder, $"{NextNumber(folder):000}_{Sanitize(item.Name)}")),
                };

                var result = await _generation.GenerateAsync(item.Provider, request, progress, _cts.Token);
                if (result.Success)
                {
                    item.Status = JobStatus.Done;
                    item.Message = string.Join(", ", result.Files.Select(f => Path.GetFileName(f)));
                    foreach (var file in result.Files)
                        Results.Insert(0, new ResultItem(file, item.Provider, item.Prompt, item.Picks));
                    if (item.Picks is not null)
                        RecordTaste(item, result.Files);
                    AddMissingExamples(item, result.Files);
                    failures = 0;
                    // 다음 항목이 이어서 보내기라면 방금 받은 채팅에 이어진다.
                }
                else
                {
                    item.Status = JobStatus.Failed;
                    item.Message = result.Message;
                    failures++;
                    if (result.LimitReached || failures >= _settings.MaxConsecutiveFailures)
                    {
                        Status = "한도에 걸린 것 같아 멈췄습니다: " + result.Message;
                        return;
                    }
                }
            }

            Status = $"끝났습니다. 저장 폴더: {TodayFolder}";
        }
        catch (OperationCanceledException)
        {
            foreach (var item in items.Where(i => i.Status == JobStatus.Running))
                item.Status = JobStatus.Waiting;
            Status = "중지했습니다.";
        }
        finally
        {
            IsBusy = false;
            _cts.Dispose();
            _cts = null;
        }
    }

    private static string Sanitize(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name;
    }

    /// <summary>폴더에서 '숫자_' 로 시작하는 파일 중 가장 큰 번호 + 1. 이름순 정렬이 곧 생성 순서가 되게 한다.</summary>
    private static int NextNumber(string folder)
    {
        var max = 0;
        if (Directory.Exists(folder))
        {
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                var name = Path.GetFileName(file);
                var underscore = name.IndexOf('_');
                if (underscore is > 0 and <= 5 && int.TryParse(name.AsSpan(0, underscore), out var n) && n > max)
                    max = n;
            }
        }
        return max + 1;
    }

    /// <summary>같은 이름이 있으면 _2, _3 을 붙인다(덮어쓰지 않는다).</summary>
    private static string UniquePath(string pathWithoutExtension)
    {
        var dir = Path.GetDirectoryName(pathWithoutExtension)!;
        var name = Path.GetFileName(pathWithoutExtension);
        bool Taken(string n) => Directory.Exists(dir) && Directory.EnumerateFiles(dir, n + ".*").Any();

        if (!Taken(name))
            return pathWithoutExtension;
        for (var i = 2; ; i++)
            if (!Taken($"{name}_{i}"))
                return Path.Combine(dir, $"{name}_{i}");
    }

    private static void OpenPath(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch
        {
            // 연결 프로그램이 없으면 조용히 넘어간다.
        }
    }
}
