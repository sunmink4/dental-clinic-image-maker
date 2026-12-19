using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DentalImageMaker.Main.Prompts;

namespace DentalImageMaker.Forms.ViewModels;

/// <summary>칸 구성 편집 창의 묶음 하나(치과의사 · 환자 · 내가 만든 보호자 …).</summary>
public partial class LayoutGroupItem : ObservableObject
{
    /// <summary>모드(치과 상황 / 환자 입안 / 치과 내부)에 묶인 묶음이라 통째로 숨기지 않는다. 칸은 숨길 수 있다.</summary>
    private static readonly string[] FixedGroups = ["situation", "mouth", "interior"];

    public LayoutGroupItem(string id, string title, string subject, bool isCustom, bool isShown)
    {
        Id = id;
        IsCustom = isCustom;
        _title = title;
        _subject = subject;
        _isShown = isShown;
    }

    public string Id { get; }
    public bool IsCustom { get; }
    public bool CanHide => !FixedGroups.Contains(Id);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayTitle))]
    private string _title;

    /// <summary>문장 속 {who} 를 바꿀 영어 주어(사용자 묶음만 고친다).</summary>
    [ObservableProperty]
    private string _subject;

    [ObservableProperty]
    private bool _isShown;

    public string DisplayTitle => IsCustom ? $"{Title}  · 내 묶음" : Title;

    public ObservableCollection<LayoutSlotItem> Slots { get; } = [];
}

/// <summary>칸 구성 편집 창의 칸 하나. 기본 칸은 숨기기만, 내가 만든 칸은 이름을 고치고 지울 수 있다.</summary>
public partial class LayoutSlotItem(string id, string title, bool isCustom, bool isShown, string section = "", string packSection = "") : ObservableObject
{
    public string Id { get; } = id;
    public bool IsCustom { get; } = isCustom;

    /// <summary>팩에 적힌 하위 묶음. 이것과 같으면 저장하지 않는다.</summary>
    public string PackSection { get; } = packSection;

    /// <summary>하위 묶음 이름(예: 복장). 비우면 하위 묶음 없이 묶음 바로 아래에 보인다. 칸 목록은 이 값으로 모아 보인다.</summary>
    [ObservableProperty]
    private string _section = section;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayTitle))]
    private string _title = title;

    [ObservableProperty]
    private bool _isShown = isShown;

    public string DisplayTitle => IsCustom ? $"{Title}  · 내 칸" : Title;
}

public static class LayoutEditorModel
{
    /// <summary>지금 팩(칸 구성까지 얹은 것)에서 편집할 묶음 목록을 만든다.</summary>
    public static List<LayoutGroupItem> FromPack(PromptPack pack)
    {
        var result = new List<LayoutGroupItem>();
        foreach (var g in pack.Groups)
        {
            var item = new LayoutGroupItem(g.Id, g.Title, g.Subject, g.IsCustom, !g.Hidden);
            foreach (var d in g.Slots)
                item.Slots.Add(new LayoutSlotItem(d.Id, d.Title, d.IsCustom, !d.Hidden, d.Section, d.PackSection));
            result.Add(item);
        }
        return result;
    }

    /// <summary>편집 결과를 저장할 칸 구성으로 바꾼다.</summary>
    public static PackLayout ToLayout(IEnumerable<LayoutGroupItem> groups)
    {
        var layout = new PackLayout();
        foreach (var g in groups)
        {
            if (!g.IsShown && g.CanHide)
                layout.HiddenGroups.Add(g.Id);
            if (g.IsCustom)
                layout.CustomGroups.Add(new CustomGroup { Id = g.Id, Title = g.Title.Trim(), Subject = g.Subject.Trim() });
            foreach (var s in g.Slots)
            {
                if (!s.IsShown)
                    layout.HiddenSlots.Add(s.Id);
                var section = (s.Section ?? "").Trim();
                if (section != s.PackSection)
                    layout.SlotSections[s.Id] = section;
                if (s.IsCustom)
                    layout.CustomSlots.Add(new CustomSlot { Id = s.Id, Group = g.Id, Title = s.Title.Trim() });
            }
        }
        return layout;
    }
}
