using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DentalImageMaker.Main.Prompts;

namespace DentalImageMaker.Forms.ViewModels;

/// <summary>목록 편집 창에서 고치는 선택지 하나. 키는 예제 그림 · 저장된 선택 · 취향 기록과 이어지므로 바꾸지 않는다.</summary>
public partial class EditableOption : ObservableObject
{
    public EditableOption(PromptOption option)
    {
        Key = option.Key;
        _name = option.Name;
        _text = option.Text;
        _hex = option.Hex ?? "";
    }

    public EditableOption(string key)
    {
        Key = key;
        _name = "새 선택지";
        _text = "";
        _hex = "";
    }

    public string Key { get; }

    public string KeyLabel => string.IsNullOrEmpty(Key) ? "(키 없음 — 프롬프트에 넣지 않는 '지정 안 함' 같은 항목)" : Key;

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private string _text;

    /// <summary>색 견본(#RRGGBB). 색 목록이 아니면 비어 있다.</summary>
    [ObservableProperty]
    private string _hex;

    public PromptOption ToOption() =>
        new(Key, Name.Trim(), Text.Trim()) { Hex = string.IsNullOrWhiteSpace(Hex) ? null : Hex.Trim() };
}

/// <summary>목록 편집 창 왼쪽의 목록 하나(팩의 lists 한 개). 여러 칸이 같은 목록을 쓰면 이름을 이어 붙인다.</summary>
public partial class EditableList : ObservableObject
{
    private IReadOnlyList<PromptOption> _saved;

    public EditableList(string id, string label, string subject, IReadOnlyList<PromptOption> options, bool isOverridden)
    {
        Id = id;
        Label = label;
        Subject = subject;
        _saved = options;
        _isOverridden = isOverridden;
        Items = [];
        Items.CollectionChanged += (_, e) =>
        {
            foreach (EditableOption item in e.NewItems ?? Array.Empty<EditableOption>())
            {
                item.PropertyChanged -= OnItemChanged; // 순서 바꾸기(Move)도 NewItems 로 온다 — 두 번 걸리지 않게
                item.PropertyChanged += OnItemChanged;
            }
            Touch();
        };
        Load(options);
    }

    public string Id { get; }

    public string Label { get; private set; }

    /// <summary>문장 속 {who} 가 바뀌는 주어(예: "The dentist"). 없으면 비어 있다.</summary>
    public string Subject { get; private set; }

    public ObservableCollection<EditableOption> Items { get; }

    /// <summary>색 견본을 쓰는 목록인지(가운 색상 · 체어 색 등). 그러면 색 칸을 보인다.</summary>
    public bool HasColors => Items.Any(i => !string.IsNullOrWhiteSpace(i.Hex)) || _saved.Any(o => o.Hex is not null);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayLabel))]
    private bool _isOverridden;

    public bool IsDirty => !Current().SequenceEqual(_saved);

    public string DisplayLabel => Label + (IsDirty ? "  ●" : IsOverridden ? "  · 수정됨" : "");

    public void AddUsage(string label, string subject)
    {
        Label += " / " + label;
        if (string.IsNullOrEmpty(Subject))
            Subject = subject;
        else if (!string.IsNullOrEmpty(subject) && !Subject.Contains(subject))
            Subject += ", " + subject;
    }

    public IReadOnlyList<PromptOption> Current() => Items.Select(i => i.ToOption()).ToList();

    /// <summary>선택지를 통째로 바꾼다(기본값으로 되돌리기).</summary>
    public void Load(IEnumerable<PromptOption> options)
    {
        foreach (var item in Items)
            item.PropertyChanged -= OnItemChanged;
        Items.Clear();
        foreach (var o in options)
            Items.Add(new EditableOption(o));
    }

    /// <summary>저장한 뒤: 지금 내용을 저장된 것으로 친다.</summary>
    public void MarkSaved(bool isOverridden)
    {
        _saved = Current();
        IsOverridden = isOverridden;
        Touch();
    }

    /// <summary>새 선택지의 키: 목록의 다른 키와 같은 앞부분(hair. 등) + custom_N.</summary>
    public string NewKey()
    {
        var prefix = Items.Select(i => i.Key).Where(k => k.Contains('.'))
            .GroupBy(k => k[..k.IndexOf('.')])
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault() ?? Id;
        for (var n = 1; ; n++)
        {
            var key = $"{prefix}.custom_{n}";
            if (Items.All(i => i.Key != key))
                return key;
        }
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e) => Touch();

    private void Touch()
    {
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(DisplayLabel));
    }
}
