using System.Windows;
using System.Windows.Controls;
using DentalImageMaker.Forms.UI.Units;
using DentalImageMaker.Forms.ViewModels;
using DentalImageMaker.Main.Automation;
using DentalImageMaker.Main.Services;
using DentalImageMaker.Support.UI.Units;

namespace DentalImageMaker.Forms.UI.Views;

public class MainWindow : DentalWindow
{
    static MainWindow()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(MainWindow),
            new FrameworkPropertyMetadata(typeof(MainWindow)));
    }

    private readonly MainWindowViewModel _viewModel;
    private readonly IBrowserSessionService _browser;
    private BrowserHost? _host;

    public MainWindow(MainWindowViewModel viewModel, IBrowserSessionService browser)
    {
        DataContext = viewModel;
        _viewModel = viewModel;
        _browser = browser;

        var version = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version;
        if (version is not null)
            Title = $"치과 이미지 메이커 v{version.ToString(3)}";

        // 브라우저 컨트롤은 뷰의 몫이라 여기서 붙인다. VM 은 어떤 서비스를 보일지만 알린다.
        viewModel.ProviderShown += provider => _host?.Show(provider);
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainWindowViewModel.IsSettingsPanelOpen))
                ApplySettingsPanel();
        };

        Loaded += (_, _) => viewModel.ShowProvider(viewModel.Provider);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        if (GetTemplateChild("PART_MinimizeButton") is Button minimizeButton)
            minimizeButton.Click += (_, _) => WindowState = WindowState.Minimized;

        if (GetTemplateChild("PART_MaximizeButton") is Button maximizeButton)
            maximizeButton.Click += (_, _) =>
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

        if (GetTemplateChild("PART_CloseButton") is Button closeButton)
            closeButton.Click += (_, _) => Close();
    }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        AttachBrowsers();
    }

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        AttachBrowsers();
    }

    /// <summary>본문(스타일의 Content)에서 BrowserHost 를 찾아 서비스별 브라우저를 넣는다.</summary>
    private void AttachBrowsers()
    {
        if (_host is not null || Content is not FrameworkElement root)
            return;

        _host = FindHost(root);
        if (_host is null)
            return;

        _mainGrid = FindByName<Grid>(root, "MainGrid");
        _leftPanel = FindByName<FrameworkElement>(root, "LeftPanel");
        _leftSplitter = FindByName<FrameworkElement>(root, "LeftSplitter");
        ApplySettingsPanel();

        foreach (var provider in Enum.GetValues<AiProvider>())
            _host.Add(provider, _browser.GetView(provider));
        _host.Show(_viewModel.Provider);
    }

    private Grid? _mainGrid;
    private FrameworkElement? _leftPanel;
    private FrameworkElement? _leftSplitter;
    private GridLength _leftWidth = new(440);

    /// <summary>
    /// 왼쪽 상세 설정 패널을 접거나 편다. 접을 때 지금 너비(스플리터로 바꾼 값)를 기억해 두고 펼 때 되돌린다.
    /// </summary>
    private void ApplySettingsPanel()
    {
        if (_mainGrid is null || _mainGrid.ColumnDefinitions.Count < 3)
            return;
        var column = _mainGrid.ColumnDefinitions[0];
        var splitterColumn = _mainGrid.ColumnDefinitions[1];
        if (_viewModel.IsSettingsPanelOpen)
        {
            column.MinWidth = 360;
            column.Width = _leftWidth;
            splitterColumn.Width = new GridLength(4);
            if (_leftPanel is not null) _leftPanel.Visibility = Visibility.Visible;
            if (_leftSplitter is not null) _leftSplitter.Visibility = Visibility.Visible;
        }
        else
        {
            if (column.Width.Value > 0)
                _leftWidth = column.Width;
            column.MinWidth = 0;
            column.Width = new GridLength(0);
            splitterColumn.Width = new GridLength(0);
            if (_leftPanel is not null) _leftPanel.Visibility = Visibility.Collapsed;
            if (_leftSplitter is not null) _leftSplitter.Visibility = Visibility.Collapsed;
        }
    }

    private static T? FindByName<T>(DependencyObject node, string name) where T : FrameworkElement
    {
        if (node is T element && element.Name == name)
            return element;
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
            if (FindByName<T>(child, name) is { } found)
                return found;
        return null;
    }

    private static BrowserHost? FindHost(DependencyObject node)
    {
        if (node is BrowserHost host)
            return host;
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
            if (FindHost(child) is { } found)
                return found;
        return null;
    }
}
