using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DentalImageMaker.Main.Prompts;

namespace DentalImageMaker.Forms.ViewModels;

/// <summary>
/// 화면의 묶음 하나(치과의사 · 환자 · 카메라 구도 · 내가 만든 보호자 …). 팩의 묶음 정의대로 머리글 · 도움말 ·
/// '프롬프트에 넣기' · 초기화 · 하위 묶음별 칸 · 아래 설명을 그린다. 칸 버튼이 이 묶음을 DataContext 로 보므로
/// 선택 창 명령을 넘겨받아 둔다.
/// </summary>
public partial class GroupView : ObservableObject
{
    private readonly Action _changed;
    private bool _isMouthMode;

    public GroupView(SlotGroup group, IReadOnlyList<OptionSlot> slots, bool isIncluded, IRelayCommand<OptionSlot> pickOption,
        Action<IReadOnlyList<OptionSlot>> reset, Action changed)
    {
        Group = group;
        Slots = slots;
        Sections = SlotSection.Build(slots, pickOption);
        _isIncluded = !group.Toggle || isIncluded;
        PickOptionCommand = pickOption;
        ResetCommand = new RelayCommand(() => reset(Slots));
        _changed = changed;
        foreach (var slot in slots)
            slot.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(OptionSlot.IsVisible))
                    OnPropertyChanged(nameof(IsShown));
            };
    }

    public SlotGroup Group { get; }
    public string Id => Group.Id;
    public string Title => Group.Title;
    public string Header => string.IsNullOrWhiteSpace(Group.Header) ? Group.Title : Group.Header;
    public string? Hint => string.IsNullOrWhiteSpace(Group.Hint) ? null : Group.Hint;
    public string Footer => Group.Footer;
    public bool HasFooter => !string.IsNullOrWhiteSpace(Group.Footer);
    public bool HasToggle => Group.Toggle;
    public bool HasReset => Group.Reset;
    public bool HasToothChart => Group.Extra == "toothChart";
    public IReadOnlyList<OptionSlot> Slots { get; }

    /// <summary>칸을 하위 묶음(복장 등)끼리 모은 것.</summary>
    public IReadOnlyList<SlotSection> Sections { get; }

    public IRelayCommand<OptionSlot> PickOptionCommand { get; }
    public IRelayCommand ResetCommand { get; }

    /// <summary>프롬프트에 넣을지. '프롬프트에 넣기'가 없는 묶음은 늘 켜져 있다.</summary>
    [ObservableProperty]
    private bool _isIncluded;

    partial void OnIsIncludedChanged(bool value) => _changed();

    /// <summary>지금 장면(치과 상황 / 환자 입안)에서 이 묶음을 그릴지.</summary>
    public bool IsModeShown => !Group.Hidden && Group.Mode switch
    {
        GroupMode.Scene => !_isMouthMode,
        GroupMode.Mouth => _isMouthMode,
        _ => true,
    };

    /// <summary>
    /// 묶음을 통째로 보일지: 칸 구성 편집에서 숨기지 않았고, 지금 장면에 맞고, 보이는 칸이나 치식 차트가 있을 때
    /// (상황 때문에 칸이 다 숨으면 머리글도 숨긴다).
    /// </summary>
    public bool IsShown => IsModeShown && (HasToothChart || Slots.Any(s => s.IsVisible));

    public void SetMode(bool isMouthMode)
    {
        _isMouthMode = isMouthMode;
        OnPropertyChanged(nameof(IsModeShown));
        OnPropertyChanged(nameof(IsShown));
    }
}
