using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DentalImageMaker.Main.Prompts;

namespace DentalImageMaker.Forms.ViewModels;

/// <summary>
/// 칸 구성 편집에서 사용자가 만든 묶음(예: 보호자) 하나. 화면에서는 치과의사 · 위생사 · 환자 아래에 같은 모양으로 붙는다.
/// 칸 버튼이 이 묶음을 DataContext 로 보므로 선택 창 명령을 넘겨받아 둔다.
/// </summary>
public partial class CustomGroupView : ObservableObject
{
    private readonly Action _changed;

    public CustomGroupView(SlotGroup group, IReadOnlyList<OptionSlot> slots, bool isIncluded, IRelayCommand<OptionSlot> pickOption, Action<IReadOnlyList<OptionSlot>> reset, Action changed)
    {
        Group = group;
        Slots = slots;
        _isIncluded = isIncluded;
        PickOptionCommand = pickOption;
        ResetCommand = new RelayCommand(() => reset(Slots));
        _changed = changed;
    }

    public SlotGroup Group { get; }
    public string Id => Group.Id;
    public string Title => Group.Title;
    public IReadOnlyList<OptionSlot> Slots { get; }
    public IRelayCommand<OptionSlot> PickOptionCommand { get; }
    public IRelayCommand ResetCommand { get; }

    /// <summary>프롬프트에 넣을지(치과의사의 '프롬프트에 넣기'와 같다).</summary>
    [ObservableProperty]
    private bool _isIncluded;

    partial void OnIsIncludedChanged(bool value) => _changed();
}
