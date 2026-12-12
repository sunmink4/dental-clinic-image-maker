using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DentalImageMaker.Forms.ViewModels;
using DentalImageMaker.Main.Prompts;

namespace DentalImageMaker.Forms.UI.Views;

/// <summary>
/// 칸의 선택지 목록(헤어 · 가운 색상 · 시점 …)을 고치는 창. 저장하면 고친 목록만 dental.lists.json 에 쓰고 onSaved 로 앱에 알린다.
/// </summary>
public partial class ListEditorWindow
{
    private readonly List<EditableList> _lists = [];
    private readonly Action _onSaved;
    private readonly SuggestionWindow.AskFunc? _ask;
    private EditableOption? _current;

    /// <param name="ask">AI 에게 글로 묻는 함수. null 이면 'AI 추천' 버튼을 숨긴다.</param>
    public ListEditorWindow(PromptPack pack, string? initialListId, Action onSaved, SuggestionWindow.AskFunc? ask = null)
    {
        InitializeComponent();
        _onSaved = onSaved;
        _ask = ask;
        SuggestButton.Visibility = ask is null ? Visibility.Collapsed : Visibility.Visible;

        // 칸 순서대로 목록을 모은다. 여러 칸이 같은 목록을 쓰면(마스크 · 남성 헤어) 한 줄에 이름을 이어 붙인다.
        var overridden = PromptLibrary.OverriddenLists();
        var byId = new Dictionary<string, EditableList>();
        void Add(string listId, string label, string subject)
        {
            if (byId.TryGetValue(listId, out var existing))
            {
                existing.AddUsage(label, subject);
                return;
            }
            var list = new EditableList(listId, label, subject, pack.Lists[listId], overridden.Contains(listId));
            byId[listId] = list;
            _lists.Add(list);
        }
        foreach (var slot in pack.Groups.SelectMany(g => g.Slots))
        {
            var label = $"{slot.Group} · {slot.Title}";
            Add(slot.ListId, string.IsNullOrEmpty(slot.OptionsLabel) ? label : $"{label} ({slot.OptionsLabel})", slot.Subject);
            foreach (var variant in slot.Variants)
                Add(variant.ListId, $"{label} ({variant.Label})", slot.Subject);
        }

        Lists.ItemsSource = _lists;
        Lists.SelectedItem = _lists.FirstOrDefault(l => l.Id == initialListId) ?? _lists.FirstOrDefault();
        Lists.ScrollIntoView(Lists.SelectedItem);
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

    private EditableList? SelectedList => Lists.SelectedItem as EditableList;

    private void OnListSelected(object sender, SelectionChangedEventArgs e)
    {
        var list = SelectedList;
        Items.ItemsSource = list?.Items;
        Items.SelectedIndex = list is { Items.Count: > 0 } ? 0 : -1;
        ColorPanel.Visibility = list?.HasColors == true ? Visibility.Visible : Visibility.Collapsed;
        WhoHint.Text = string.IsNullOrEmpty(list?.Subject)
            ? ""
            : $"문장 속 {{who}} 는 '{list.Subject}' 로 바뀝니다. 예: {{who}} wears round glasses.";
        Message.Text = "";
    }

    private void OnItemSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_current is not null)
            _current.PropertyChanged -= OnCurrentChanged;
        _current = Items.SelectedItem as EditableOption;
        if (_current is not null)
            _current.PropertyChanged += OnCurrentChanged;
        Detail.DataContext = _current;
        Detail.IsEnabled = _current is not null;
        UpdateSwatch();
    }

    private void OnCurrentChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditableOption.Hex))
            UpdateSwatch();
    }

    private void UpdateSwatch()
    {
        try
        {
            SwatchButton.Background = string.IsNullOrWhiteSpace(_current?.Hex)
                ? Brushes.Transparent
                : new SolidColorBrush((Color)ColorConverter.ConvertFromString(_current.Hex.Trim()));
        }
        catch (FormatException)
        {
            SwatchButton.Background = Brushes.Transparent;
        }
    }

    /// <summary>Windows 색 선택 창을 띄워 견본 색을 고른다. 팩 팔레트 색을 '사용자 지정 색'에 미리 채운다.</summary>
    private void OnPickColorClick(object sender, RoutedEventArgs e)
    {
        if (_current is null)
            return;
        using var dialog = new System.Windows.Forms.ColorDialog
        {
            FullOpen = true,
            AnyColor = true,
            CustomColors = PromptLibrary.Pack.Palette.Take(16).Select(c => ToBgr(ParseColor(c.Hex))).ToArray(),
        };
        if (ParseColor(_current.Hex) is { } now)
            dialog.Color = System.Drawing.Color.FromArgb(now.R, now.G, now.B);

        var owner = new System.Windows.Forms.NativeWindow();
        owner.AssignHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle);
        try
        {
            if (dialog.ShowDialog(owner) != System.Windows.Forms.DialogResult.OK)
                return;
        }
        finally
        {
            owner.ReleaseHandle();
        }
        _current.Hex = $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
    }

    private static Color? ParseColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return null;
        try
        {
            return (Color)ColorConverter.ConvertFromString(hex.Trim());
        }
        catch (FormatException)
        {
            return null;
        }
    }

    // ColorDialog.CustomColors 는 0x00BBGGRR 꼴의 정수다.
    private static int ToBgr(Color? c) => c is { } v ? v.B << 16 | v.G << 8 | v.R : 0xFFFFFF;

    // ---------- 선택지 추가 · 삭제 · 순서 ----------

    private void OnAddClick(object sender, RoutedEventArgs e)
    {
        if (SelectedList is not { } list)
            return;
        var item = new EditableOption(list.NewKey());
        var at = Items.SelectedIndex >= 0 ? Items.SelectedIndex + 1 : list.Items.Count;
        list.Items.Insert(at, item);
        Items.SelectedItem = item;
        Items.ScrollIntoView(item);
    }

    /// <summary>AI 추천 창을 띄우고, 고른 추천을 새 키로 목록 끝에 더한다(저장은 따로).</summary>
    private void OnSuggestClick(object sender, RoutedEventArgs e)
    {
        if (_ask is null || SelectedList is not { } list)
            return;
        var window = new SuggestionWindow(_ask, list.Label, list.Subject, list.Current, list.HasColors) { Owner = this };
        if (window.ShowDialog() != true || window.Picked.Count == 0)
            return;
        EditableOption? last = null;
        foreach (var option in window.Picked)
        {
            last = new EditableOption(list.NewKey()) { Name = option.Name, Text = option.Text, Hex = option.Hex ?? "" };
            list.Items.Add(last);
        }
        Items.SelectedItem = last;
        Items.ScrollIntoView(last);
        Message.Text = $"추천 {window.Picked.Count}개를 더했습니다. 확인하고 저장하세요.";
    }

    private void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        if (SelectedList is not { } list || Items.SelectedItem is not EditableOption item)
            return;
        if (list.Items.Count <= 1)
        {
            Message.Text = "선택지는 하나 이상 있어야 합니다.";
            return;
        }
        var index = list.Items.IndexOf(item);
        list.Items.Remove(item);
        Items.SelectedIndex = Math.Min(index, list.Items.Count - 1);
    }

    private void OnUpClick(object sender, RoutedEventArgs e) => MoveSelected(-1);

    private void OnDownClick(object sender, RoutedEventArgs e) => MoveSelected(1);

    private void MoveSelected(int delta)
    {
        if (SelectedList is not { } list || Items.SelectedItem is not EditableOption item)
            return;
        var from = list.Items.IndexOf(item);
        var to = from + delta;
        if (to < 0 || to >= list.Items.Count)
            return;
        list.Items.Move(from, to);
        Items.SelectedItem = item;
    }

    private void OnRevertClick(object sender, RoutedEventArgs e)
    {
        if (SelectedList is not { } list)
            return;
        list.Load(PromptLibrary.BasePack().Lists[list.Id]);
        Items.SelectedIndex = list.Items.Count > 0 ? 0 : -1;
        Message.Text = "기본값으로 바꿨습니다. 저장하면 반영됩니다.";
    }

    // ---------- 저장 · 닫기 ----------

    private void OnSaveClick(object sender, RoutedEventArgs e) => Save();

    /// <summary>바뀐 목록을 저장한다. 기본값과 같아진 목록은 편집 기록에서 지운다. 문제가 있으면 false.</summary>
    private bool Save()
    {
        var dirty = _lists.Where(l => l.IsDirty).ToList();
        if (dirty.Count == 0)
        {
            Message.Text = "바뀐 것이 없습니다.";
            return true;
        }

        foreach (var list in dirty)
        {
            var problem = Validate(list);
            if (problem is null)
                continue;
            Lists.SelectedItem = list;
            Message.Text = $"{list.Label}: {problem}";
            return false;
        }

        var basePack = PromptLibrary.BasePack();
        var changes = new Dictionary<string, IReadOnlyList<PromptOption>?>();
        foreach (var list in dirty)
        {
            var current = list.Current();
            var same = basePack.Lists.TryGetValue(list.Id, out var original) && current.SequenceEqual(original);
            changes[list.Id] = same ? null : current;
        }
        PromptLibrary.SaveListOverrides(changes);
        foreach (var list in dirty)
            list.MarkSaved(isOverridden: changes[list.Id] is not null);
        Lists.Items.Refresh();

        _onSaved();
        Message.Text = $"목록 {dirty.Count}개를 저장했습니다.";
        return true;
    }

    private static string? Validate(EditableList list)
    {
        if (list.Items.Count == 0)
            return "선택지는 하나 이상 있어야 합니다.";
        if (list.Items.Any(i => string.IsNullOrWhiteSpace(i.Name)))
            return "이름이 빈 선택지가 있습니다.";
        if (list.Items.GroupBy(i => i.Key).Any(g => g.Count() > 1))
            return "키가 겹치는 선택지가 있습니다.";
        foreach (var item in list.Items.Where(i => !string.IsNullOrWhiteSpace(i.Hex)))
        {
            try
            {
                ColorConverter.ConvertFromString(item.Hex.Trim());
            }
            catch (FormatException)
            {
                return $"'{item.Name}' 의 색 견본이 #RRGGBB 꼴이 아닙니다.";
            }
        }
        return null;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || !_lists.Any(l => l.IsDirty))
            return;
        var answer = MessageBox.Show(this, "저장하지 않은 변경이 있습니다. 저장할까요?", "선택지 목록 편집",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Cancel || (answer == MessageBoxResult.Yes && !Save()))
            e.Cancel = true;
    }
}
