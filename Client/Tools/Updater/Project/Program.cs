using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Themes.Fluent;

internal sealed class Program : Application
{
    [STAThread]
    public static void Main(string[] args) =>
        AppBuilder.Configure<Program>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);

    public override void Initialize()
    {
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new Launcher();
        base.OnFrameworkInitializationCompleted();
    }
}

internal sealed class Launcher : Window
{
    static IBrush Ink(string hex) => new SolidColorBrush(Color.Parse(hex));
    static TextBlock Label(string text, double size, string color) =>
        new() { Text = text, FontSize = size, Foreground = Ink(color), VerticalAlignment = VerticalAlignment.Center };

    readonly TextBlock title = Label("检查更新", 25, "#F1F8FF");
    readonly TextBlock versions = Label("", 13, "#9CAFC9");
    readonly TextBlock detail = Label("正在准备…", 14, "#B7CBE3");
    readonly TextBlock percent = Label("", 20, "#69E6DA");
    readonly ProgressBar bar = new() { Height = 5, Foreground = Ink("#64E0D3"), Background = Ink("#2A3B53"), IsIndeterminate = true };
    readonly Button action = new() { Content = "取消", Width = 94, Height = 36, CornerRadius = new CornerRadius(8),
        HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
    CancellationTokenSource? running;
    bool closing;

    public Launcher()
    {
        Title = "游戏启动器";
        using var icon = typeof(Launcher).Assembly.GetManifestResourceStream("Updater.ico")!;
        Icon = new WindowIcon(icon);
        Width = 680;
        Height = 400;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Ink("#101B2D");
        var header = new Grid { Height = 222, Children = { new Landscape() } };
        var brand = Label("GAME   /   LAUNCHER", 12, "#B7DFEA");
        brand.Margin = new Thickness(32, 25);
        brand.VerticalAlignment = VerticalAlignment.Top;
        brand.FontWeight = FontWeight.SemiBold;
        header.Children.Add(brand);
        var status = new Grid { Children = { title, percent } };
        title.FontWeight = FontWeight.SemiBold;
        percent.HorizontalAlignment = HorizontalAlignment.Right;
        detail.TextWrapping = TextWrapping.Wrap;
        detail.MaxLines = 2;
        detail.TextTrimming = TextTrimming.CharacterEllipsis;
        detail.Margin = new Thickness(0, 0, 112, 0);
        action.HorizontalAlignment = HorizontalAlignment.Right;
        var footer = new Grid { Height = 46, Children = { detail, action } };
        bar.Margin = new Thickness(0, 10, 0, 2);
        Content = new StackPanel
        {
            Children = { header, new StackPanel { Margin = new Thickness(32, 19), Spacing = 7,
                Children = { status, versions, bar, footer } } }
        };
        Opened += (_, _) => Run();
        action.Click += (_, _) => { if (running == null) Run(); else Stop(); };
        Closing += (_, e) =>
        {
            if (running == null) return;
            e.Cancel = true;
            closing = true;
            Stop();
        };
    }

    void Stop()
    {
        action.IsEnabled = false;
        title.Text = "正在退出";
        running?.Cancel();
    }

    async void Run()
    {
        using var source = new CancellationTokenSource();
        running = source;
        versions.Text = "";
        action.Content = "取消";
        action.Background = Ink("#243651");
        action.Foreground = Ink("#D2E2F6");
        ShowStatus(new("检查更新", "正在准备…"));
        var progress = new Progress<UpdateStatus>(s => { if (running == source && !source.IsCancellationRequested) ShowStatus(s); });
        try
        {
            await Task.Run(() => UpdateEngine.Run(progress, source.Token));
            closing = true;
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { closing = true; }
        catch (Exception error)
        {
            var message = error is HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound }
                ? "服务器上没有找到版本清单或安装包，请检查发布目录。" : error.Message;
            ShowStatus(new("无法启动游戏", message, 0));
            percent.Text = "";
            action.Content = "重试";
            action.Background = Ink("#68E3D5");
            action.Foreground = Ink("#0D2130");
        }
        finally
        {
            running = null;
            if (closing || source.IsCancellationRequested) Close();
        }
    }

    void ShowStatus(UpdateStatus status)
    {
        title.Text = status.Title;
        detail.Text = status.Detail;
        ToolTip.SetTip(detail, status.Detail);
        if (status.Versions != null) versions.Text = status.Versions;
        bar.IsIndeterminate = !status.Percent.HasValue;
        bar.Value = status.Percent ?? 0;
        percent.Text = status.Percent is double value ? $"{value:F0}%" : "";
    }
}
