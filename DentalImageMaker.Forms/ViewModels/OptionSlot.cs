using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using DentalImageMaker.Main.Prompts;

namespace DentalImageMaker.Forms.ViewModels;

/// <summary>
/// 예제 그림 카드로 고르는 한 칸(카메라 시점·앵글, 주인공 헤어·복장 …). 정의는 팩에서 온다.
/// 버튼을 누르면 OptionPickerWindow 가 뜬다.
/// </summary>
public partial class OptionSlot : ObservableObject
{
    public OptionSlot(SlotDefinition definition)
    {
        Definition = definition;
        _options = definition.Options;
        _selected = definition.Options[0];
        _isVisible = !definition.VideoOnly;
    }

    /// <summary>팩(Packs/*.json)에 적힌 이 칸의 정의. 목록 · 칸 구성을 편집하면 칸을 새로 만든다.</summary>
    public SlotDefinition Definition { get; }

    /// <summary>설정 파일에 고른 값을 저장할 때 쓰는 이름(예: "dentist.hair").</summary>
    public string Id => Definition.Id;

    public string Title => Definition.Title;

    /// <summary>선택 창 제목 앞에 붙는 묶음 이름(예: "치과의사", "카메라 구도").</summary>
    public string Group => Definition.Group;

    /// <summary>문장 속 {who} 를 바꿀 주어(예: "The dentist"). 카메라 칸은 비어 있다.</summary>
    public string Subject => Definition.Subject;

    /// <summary>카메라 움직임처럼 영상일 때만 쓰는 칸.</summary>
    public bool VideoOnly => Definition.VideoOnly;

    /// <summary>헤어처럼 성별에 따라 선택지 목록이 바뀌는 칸이 있다.</summary>
    [ObservableProperty]
    private IReadOnlyList<PromptOption> _options;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Thumbnail), nameof(IsSet), nameof(PromptText))]
    private PromptOption _selected;

    [ObservableProperty]
    private bool _isVisible;

    public bool IsSet => !string.IsNullOrEmpty(Selected.Text);

    /// <summary>
    /// 칸 버튼의 작은 그림. 고른 키마다 한 번만 읽어 둔다(랜덤 생성은 한 장마다 칸 값을 바꿨다 되돌리므로,
    /// 매번 그림을 다시 디코드하면 화면이 멈춘다). 예제를 바꾸면 RefreshThumbnail 이 비운다.
    /// </summary>
    public ImageSource? Thumbnail
    {
        get
        {
            if (!_thumbnails.TryGetValue(Selected.Key, out var image))
                _thumbnails[Selected.Key] = image = ExampleStore.Load(Selected.Key, 120);
            return image;
        }
    }

    private readonly Dictionary<string, ImageSource?> _thumbnails = [];

    /// <summary>프롬프트에 붙일 문장. {who} 를 주어로 바꾼다.</summary>
    public string PromptText => Selected.Text.Replace("{who}", Subject);

    /// <summary>
    /// 목록을 바꾼다. 지금 고른 값은 같은 키의 새 선택지로 옮기고(편집으로 문장이 바뀌었어도 이어진다),
    /// 새 목록에 그 키가 없으면 첫 항목(기본값)으로 돌린다.
    /// </summary>
    public void SwapOptions(IReadOnlyList<PromptOption> options)
    {
        if (ReferenceEquals(Options, options))
            return;
        Options = options;
        if (!options.Contains(Selected))
            Selected = options.FirstOrDefault(o => o.Key == Selected.Key) ?? options[0];
    }

    /// <summary>저장된 키로 고른 값을 되살린다. 없는 키면 그대로 둔다.</summary>
    public void SelectByKey(string? key)
    {
        if (key is null)
            return;
        var match = Options.FirstOrDefault(o => o.Key == key);
        if (match is not null)
            Selected = match;
    }

    /// <summary>예제를 바꾼 뒤 썸네일을 다시 읽게 한다.</summary>
    public void RefreshThumbnail()
    {
        _thumbnails.Clear();
        OnPropertyChanged(nameof(Thumbnail));
    }
}

/// <summary>
/// 묶음 안의 하위 묶음(예: 치과의사 → 복장). Title 이 비면 소제목 없이 칸만 보인다.
/// 칸 버튼이 이 하위 묶음을 DataContext 로 보므로 선택 창 명령을 넘겨받아 둔다(CustomGroupView 와 같다).
/// </summary>
public sealed class SlotSection : ObservableObject
{
    public SlotSection(string title, IReadOnlyList<OptionSlot> slots, CommunityToolkit.Mvvm.Input.IRelayCommand<OptionSlot> pickOption)
    {
        Title = title;
        Slots = slots;
        PickOptionCommand = pickOption;
        foreach (var slot in slots)
            slot.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(OptionSlot.IsVisible))
                    OnPropertyChanged(nameof(ShowTitle));
            };
    }

    public CommunityToolkit.Mvvm.Input.IRelayCommand<OptionSlot> PickOptionCommand { get; }
    public string Title { get; }
    public IReadOnlyList<OptionSlot> Slots { get; }

    /// <summary>소제목을 보일지: 이름이 있고 보이는 칸이 하나라도 있을 때(상황 · 칸 구성으로 다 숨으면 소제목도 숨긴다).</summary>
    public bool ShowTitle => !string.IsNullOrEmpty(Title) && Slots.Any(s => s.IsVisible);

    /// <summary>칸을 처음 나온 순서대로 하위 묶음(팩의 section · 칸 구성 편집)끼리 모은다.</summary>
    public static IReadOnlyList<SlotSection> Build(IReadOnlyList<OptionSlot> slots, CommunityToolkit.Mvvm.Input.IRelayCommand<OptionSlot> pickOption) =>
        slots.GroupBy(s => s.Definition.Section).Select(g => new SlotSection(g.Key, g.ToList(), pickOption)).ToList();
}

/// <summary>선택 창의 카드 하나.</summary>
public sealed class OptionCard(PromptOption option, bool isCurrent, string subject)
{
    public PromptOption Option { get; } = option;
    public bool IsCurrent { get; } = isCurrent;
    public string Name => Option.Name;
    public string Description => string.IsNullOrEmpty(Option.Text)
        ? "프롬프트에 넣지 않습니다."
        : Option.Text.Replace("{who}", string.IsNullOrEmpty(subject) ? "The person" : subject);
    public bool CanHaveExample => !string.IsNullOrEmpty(Option.Key);
    public ImageSource? Image { get; } = ExampleStore.Load(option.Key);
    public bool HasImage => Image is not null;
}
