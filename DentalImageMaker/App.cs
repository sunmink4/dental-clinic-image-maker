using System.Windows;
using DentalImageMaker.Forms;
using DentalImageMaker.Forms.UI.Views;
using DentalImageMaker.Forms.ViewModels;
using DentalImageMaker.Main.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace DentalImageMaker;

public class App : Application
{
    private IHost? _host;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 키 없는 공용 스타일(가는 스크롤바 등)은 앱 리소스에 있어야 창 본문 전체에 걸린다.
        // MainWindow 스타일이 든 테마 사전(Generic.xaml)에 머지된 것만으로는 본문의 ScrollBar 까지 닿지 않는다.
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/DentalImageMaker.Forms;component/Themes/SharedStyles.xaml", UriKind.Relative),
        });

        _host = Host.CreateDefaultBuilder()
            .ConfigureServices((_, services) => ConfigureServices(services))
            .Build();

        AppServices.Current = _host.Services;

        _host.Services.GetRequiredService<MainWindow>().Show();
        _ = Updater.CheckAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _host?.Dispose();
        base.OnExit(e);
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        // 설정은 시작할 때 한 번 읽어 앱 전체가 같은 인스턴스를 본다.
        services.AddSingleton(AppSettings.Load());
        // 브라우저(WebView2)는 서비스마다 하나씩, 앱이 끝날 때까지 유지한다(로그인·채팅 상태).
        services.AddSingleton<IBrowserSessionService, BrowserSessionService>();
        services.AddSingleton<IGenerationService, GenerationService>();
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<MainWindow>();
    }
}
