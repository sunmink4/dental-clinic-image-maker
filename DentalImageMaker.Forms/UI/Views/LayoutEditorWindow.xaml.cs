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
        SlotList.ItemsSource = group?.Slots;
        SlotList.SelectedIndex = group is { Slots.Count: > 0 } ? 0 : -1;
        UpdateDetail();
    }

    private void OnSlotSelected(object sender, SelectionChangedEventArgs e) => UpdateDetail();

    private void UpdateDetail()
    {
        var group = SelectedGroup;
        var slot = SelectedSlot;
        GroupDetail.DataContext = group;
        GroupDetail.Visibility = group?.IsCustom == true ? Visibility.Visible : Visibility.Collapsed;
        SlotDetail.DataContext = slot;
        SlotDetail.Visibility = slot?.IsCustom == true ? Visibility.Visible : Visibility.Collapsed;
        EditOptionsButton.IsEnabled = slot is not null;
        RemoveGroupButton.IsEnabled = group?.IsCustom == true;
        RemoveSlotButton.IsEnabled = slot?.IsCustom == true;

        var lines = new List<string>();
        if (group is { IsCustom: false })
            lines.Add(group.CanHide
                ? $"'{group.Title}' 은 기본 묶음이라 이름을 바꾸거나 지울 수 없고 숨기기만 됩니다."
                : $"'{group.Title}' 은 만들 장면(치과 상황 / 환자 입안)에 묶여 있어 묶음째 숨길 수 없습니다. 칸은 숨길 수 있습니다.");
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
                s.IsShown = true;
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
