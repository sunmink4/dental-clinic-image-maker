using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using DentalImageMaker.Forms.ViewModels;
using DentalImageMaker.Main.Prompts;

namespace DentalImageMaker.Forms.UI.Views;

/// <summary>
/// 칸 구성 편집 창: 묶음(치과의사 · 환자 …)과 칸(헤어 · 안경 …)을 보이고 숨기고, 새 묶음 · 칸을 만든다.
/// 저장하면 dental.layout.json 에 쓰고 onSaved 로 앱에 알린다(칸을 새로 만든다).
/// </summary>
public partial class LayoutEditorWindow
{
    private readonly List<LayoutGroupItem> _groups;
    private readonly Action _onSaved;
    private readonly SuggestionWindow.AskFunc? _ask;
    private string _savedJson;

    public LayoutEditorWindow(Action onSaved, SuggestionWindow.AskFunc? ask)
    {
        InitializeComponent();
        _onSaved = onSaved;
        _ask = ask;
        _groups = LayoutEditorModel.FromPack(PromptLibrary.Pack);
        _savedJson = CurrentJson();
        GroupList.ItemsSource = _groups;
        GroupList.SelectedIndex = 0;
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("PART_CloseButton") is Button close)
            close.Click += (_, _) => Close();
        if (GetTemplateChild("PART_MinimizeButton") is Button min)
            min.Visibility = Visibility.Collapsed;
        if (GetTemplateChild("PART_MaximizeButton") is Button max)
            max.Click += (_, _) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private LayoutGroupItem? SelectedGroup => GroupList.SelectedItem as LayoutGroupItem;
    private LayoutSlotItem? SelectedSlot => SlotList.SelectedItem as LayoutSlotItem;

    private string CurrentJson() => JsonSerializer.Serialize(LayoutEditorModel.ToLayout(_groups));

    private bool IsDirty => CurrentJson() != _savedJson;

    // ---------- 고르기 ----------

    private void OnGroupSelected(object sender, SelectionChangedEventArgs e)
    {
        var group = SelectedGroup;
        SlotList.ItemsSource = group is null ? null : SlotView(group);
        SlotList.SelectedIndex = group is { Slots.Count: > 0 } ? 0 : -1;
        UpdateDetail();
    }

    private void OnSlotSelected(object sender, SelectionChangedEventArgs e) => UpdateDetail();

    /// <summary>칸 목록을 하위 묶음(복장 등)끼리 모아 보인다. 하위 묶음을 고치면 바로 다시 모인다.</summary>
    private static System.Windows.Data.ListCollectionView SlotView(LayoutGroupItem group)
    {
        var view = new System.Windows.Data.ListCollectionView(group.Slots);
        view.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(LayoutSlotItem.Section)));
        view.IsLiveGrouping = true;
        view.LiveGroupingProperties.Add(nameof(LayoutSlotItem.Section));
        return view;
    }

    private void UpdateDetail()
    {
        var group = SelectedGroup;
        var slot = SelectedSlot;
        GroupDetail.DataContext = group;
        GroupDetail.Visibility = group?.IsCustom == true ? Visibility.Visible : Visibility.Collapsed;
        SlotDetail.DataContext = slot;
        SlotDetail.Visibility = slot?.IsCustom == true ? Visibility.Visible : Visibility.Collapsed;
        // 목록을 먼저 바꾸고 칸을 건다(반대로 하면 목록이 바뀌며 적힌 하위 묶음이 지워질 수 있다).
        _fillingSections = true;
        SectionBox.ItemsSource = new[] { "(하위 묶음 고르기)", "(하위 묶음 없음)" }
            .Concat(group?.Slots.Select(s => s.Section).Where(t => !string.IsNullOrWhiteSpace(t)).Distinct() ?? []).ToList();
        SectionBox.SelectedIndex = 0;
        _fillingSections = false;
        SectionDetail.DataContext = slot;
        SectionDetail.Visibility = slot is null ? Visibility.Collapsed : Visibility.Visible;
        EditOptionsButton.IsEnabled = slot is not null;
        RemoveGroupButton.IsEnabled = group?.IsCustom == true;
        RemoveSlotButton.IsEnabled = slot?.IsCustom == true;
        AddSectionButton.IsEnabled = slot is not null;
        RemoveSectionButton.IsEnabled = !string.IsNullOrWhiteSpace(slot?.Section);

        var lines = new List<string>();
        if (group is { IsCustom: false })
            lines.Add(group.CanHide
                ? $"'{group.Title}' 은 기본 묶음이라 이름을 바꾸거나 지울 수 없고 숨기기만 됩니다."
                : $"'{group.Title}' 은 만들 장면(치과 상황 / 환자 입안 / 치과 내부)에 묶여 있어 묶음째 숨길 수 없습니다. 칸은 숨길 수 있습니다.");
        if (slot is { IsCustom: false })
            lines.Add($"'{slot.Title}' 은 기본 칸이라 숨기기만 됩니다. 선택지는 고칠 수 있습니다.");
        if (group is { IsCustom: true })
            lines.Add("내가 만든 묶음은 '치과 상황' 장면에서 인물 묶음 아래에 보이고, 칸 문장은 환자 문장 뒤에 붙습니다.");
        Info.Text = string.Join("\n\n", lines);
    }

    // ---------- 더하기 · 지우기 ----------

    /// <summary>저장된 목록 · 지금 편집 중인 것과 겹치지 않는 사용자 Id.</summary>
    private string NewId(string kind)
    {
        var used = _groups.Select(g => g.Id).Concat(_groups.SelectMany(g => g.Slots).Select(s => s.Id))
            .Concat(PromptLibrary.Pack.Lists.Keys)
            .Concat(PromptLibrary.OverriddenLists())
            .ToHashSet();
        for (var n = 1; ; n++)
        {
            var id = $"{PackLayout.CustomPrefix}{kind}_{n}";
            if (!used.Contains(id))
                return id;
        }
    }

    private void OnAddGroupClick(object sender, RoutedEventArgs e)
    {
        var group = new LayoutGroupItem(NewId("group"), "새 묶음", "", isCustom: true, isShown: true);
        _groups.Add(group);
        GroupList.Items.Refresh();
        GroupList.SelectedItem = group;
        GroupList.ScrollIntoView(group);
        Message.Text = "묶음 이름과 영어 주어를 적고 칸을 더하세요.";
    }

    private void OnRemoveGroupClick(object sender, RoutedEventArgs e)
    {
        if (SelectedGroup is not { IsCustom: true } group)
            return;
        var index = _groups.IndexOf(group);
        _groups.Remove(group);
        GroupList.Items.Refresh();
        GroupList.SelectedIndex = Math.Min(index, _groups.Count - 1);
        Message.Text = $"'{group.Title}' 묶음을 지웠습니다. 저장하면 반영됩니다.";
    }

    private void OnAddSlotClick(object sender, RoutedEventArgs e)
    {
        if (SelectedGroup is not { } group)
            return;
        var slot = new LayoutSlotItem(NewId("slot"), "새 칸", isCustom: true, isShown: true);
        group.Slots.Add(slot);
        SlotList.SelectedItem = slot;
        SlotList.ScrollIntoView(slot);
        SlotTitle.Focus();
        SlotTitle.SelectAll();
        Message.Text = "칸 이름을 적고 '이 칸의 선택지 편집…'으로 선택지를 채우세요.";
    }

    private bool _fillingSections;

    /// <summary>오른쪽 목록에서 이미 있는 하위 묶음을 고르면 지금 칸을 거기에 넣는다.</summary>
    private void OnSectionPicked(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingSections || SelectedSlot is not { } slot || SectionBox.SelectedIndex <= 0)
            return;
        slot.Section = SectionBox.SelectedIndex == 1 ? "" : (string)SectionBox.SelectedItem;
        ReselectLater(slot, focusName: false);
    }

    /// <summary>Enter 로 이름을 바로 반영한다(다시 모인다).</summary>
    private void OnSectionKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter)
            return;
        var keep = SelectedSlot;
        SectionText.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        if (keep is not null)
            ReselectLater(keep, focusName: false);
    }

    /// <summary>
    /// 하위 묶음을 바꾸면 목록이 다시 모이며(라이브 그룹) 선택이 풀린다. 다시 모인 뒤에 그 칸을 다시 고른다.
    /// </summary>
    private void ReselectLater(LayoutSlotItem slot, bool focusName)
    {
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
        {
            SlotList.SelectedItem = slot;
            SlotList.ScrollIntoView(slot);
            UpdateDetail();
            if (focusName)
            {
                SectionText.Focus();
                SectionText.SelectAll();
            }
        });
    }

    /// <summary>고른 칸을 새 하위 묶음에 넣고 이름 칸에 커서를 둔다(이름을 고친 뒤 다른 칸도 그 이름을 고르면 같이 모인다).</summary>
    private void OnAddSectionClick(object sender, RoutedEventArgs e)
    {
        if (SelectedGroup is not { } group || SelectedSlot is not { } slot)
            return;
        var used = group.Slots.Select(s => s.Section).ToHashSet();
        var name = Enumerable.Range(1, 99).Select(n => n == 1 ? "새 하위 묶음" : $"새 하위 묶음 {n}").First(n => !used.Contains(n));
        slot.Section = name;
        ReselectLater(slot, focusName: true);
        Message.Text = $"'{slot.Title}' 칸을 '{name}' 에 넣었습니다. 오른쪽 '하위 묶음'에서 이름을 고치세요(다른 칸도 그 이름을 고르면 같은 하위 묶음에 모입니다).";
    }

    /// <summary>고른 칸이 속한 하위 묶음을 없앤다. 그 안의 칸은 모두 하위 묶음 없이 묶음 바로 아래로 돌아간다.</summary>
    private void OnRemoveSectionClick(object sender, RoutedEventArgs e)
    {
        if (SelectedGroup is not { } group || SelectedSlot is not { } slot || string.IsNullOrWhiteSpace(slot.Section))
            return;
        var name = slot.Section;
        var members = group.Slots.Where(s => s.Section == name).ToList();
        foreach (var s in members)
            s.Section = "";
        ReselectLater(slot, focusName: false);
        Message.Text = $"'{name}' 하위 묶음을 없앴습니다. 칸 {members.Count}개는 묶음 바로 아래로 돌아갑니다. 저장하면 반영됩니다.";
    }

    private void OnRemoveSlotClick(object sender, RoutedEventArgs e)
    {
        if (SelectedGroup is not { } group || SelectedSlot is not { IsCustom: true } slot)
            return;
        var index = group.Slots.IndexOf(slot);
        group.Slots.Remove(slot);
        SlotList.SelectedIndex = Math.Min(index, group.Slots.Count - 1);
        Message.Text = $"'{slot.Title}' 칸을 지웠습니다. 저장하면 반영됩니다(그 칸의 선택지도 지워집니다).";
    }

    private void OnResetClick(object sender, RoutedEventArgs e)
    {
        _groups.RemoveAll(g => g.IsCustom);
        foreach (var g in _groups)
        {
            g.IsShown = true;
            foreach (var s in g.Slots.Where(s => s.IsCustom).ToList())
                g.Slots.Remove(s);
            foreach (var s in g.Slots)
            {
                s.IsShown = true;
                s.Section = s.PackSection;
            }
        }
        GroupList.Items.Refresh();
        GroupList.SelectedIndex = 0;
        Message.Text = "기본 구성으로 바꿨습니다. 저장하면 반영됩니다.";
    }

    /// <summary>구성을 저장한 뒤(새 칸은 저장해야 목록이 생긴다) 그 칸의 선택지 목록 편집 창을 연다.</summary>
    private void OnEditOptionsClick(object sender, RoutedEventArgs e)
    {
        if (SelectedSlot is not { } slot || (IsDirty && !Save()))
            return;
        var definition = PromptLibrary.Pack.Groups.SelectMany(g => g.Slots).FirstOrDefault(d => d.Id == slot.Id);
        var window = new ListEditorWindow(PromptLibrary.Pack, definition?.ListId, _onSaved, _ask) { Owner = this };
        window.ShowDialog();
    }

    // ---------- 저장 · 닫기 ----------

    private void OnSaveClick(object sender, RoutedEventArgs e) => Save();

    private bool Save()
    {
        if (!IsDirty)
        {
            Message.Text = "바뀐 것이 없습니다.";
            return true;
        }
        foreach (var group in _groups.Where(g => g.IsCustom))
        {
            if (string.IsNullOrWhiteSpace(group.Title))
                return Fail(group, null, "묶음 이름이 비어 있습니다.");
            if (string.IsNullOrWhiteSpace(group.Subject))
                return Fail(group, null, $"'{group.Title}' 의 영어 주어를 적어 주세요(예: The patient's mother).");
        }
        foreach (var group in _groups)
            foreach (var slot in group.Slots.Where(s => s.IsCustom && string.IsNullOrWhiteSpace(s.Title)))
                return Fail(group, slot, "칸 이름이 비어 있습니다.");

        PromptLibrary.SaveLayout(LayoutEditorModel.ToLayout(_groups));
        _savedJson = CurrentJson();
        _onSaved();
        Message.Text = "칸 구성을 저장했습니다.";
        return true;
    }

    private bool Fail(LayoutGroupItem group, LayoutSlotItem? slot, string message)
    {
        GroupList.SelectedItem = group;
        if (slot is not null)
            SlotList.SelectedItem = slot;
        Message.Text = message;
        return false;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || !IsDirty)
            return;
        var answer = MessageBox.Show(this, "저장하지 않은 변경이 있습니다. 저장할까요?", "칸 구성 편집",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Cancel || (answer == MessageBoxResult.Yes && !Save()))
            e.Cancel = true;
    }
}
