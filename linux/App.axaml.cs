using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace Rubrica
{
    public sealed class App : Application
    {
        [STAThread]
        public static void Main(string[] args)
        {
            Updater.Apply(args);
            Build().StartWithClassicDesktopLifetime(args, ShutdownMode.OnLastWindowClose);
        }

        public static AppBuilder Build() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont()
            .With(new X11PlatformOptions { WmClass = "rubrica" });

        public override void Initialize() => AvaloniaXamlLoader.Load(this);

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                desktop.MainWindow = new MainWindow(desktop.Args?.FirstOrDefault(), null);
            base.OnFrameworkInitializationCompleted();
        }
    }
}
