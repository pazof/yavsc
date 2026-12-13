using System;
using System.Globalization;
using System.Linq;
using System.Reactive;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Live.Avalonia;
using Microsoft.Extensions.DependencyInjection;
using PostIt.Helpers;
using PostIt.Interfaces;
using PostIt.Services;
using PostIt.ViewModels;
using PostIt.ViewModels.Blogs;
using PostIt.Views;
using ReactiveUI;
using LiveMarkdown.Avalonia;

namespace PostIt;

public partial class App : Application, ILiveView, IVMPusherApp
{
    public static bool LiveMode { get; private set; }
    private static bool _exceptionHandlersRegistered;
    private Task? _bootTask;
    private bool _sessionNavigationConfigured;
    public static string? CliConfigFileSpecification { get; private set; }

    /// <summary>
    /// DI container the platform entry points hand to ViewModels so
    /// they can resolve the canonical <see cref="Settings"/> singleton
    /// (and any other shared service) instead of falling back to a
    /// freshly-constructed <c>new Settings()</c>. The earlier fallback
    /// path is what created two Settings instances on
    /// <c>postit://callback</c> re-launches and crashed Avalonia's
    /// binding sink with a cross-thread exception inside
    /// <c>DataValidationErrors.SetErrors</c>.
    /// </summary>
    public IServiceProvider? ServiceProvider { get; private set; }

    public MainView? View { get; private set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);

        MarkdownNode.Register<MathInlineNode>();
        MarkdownNode.Register<MathBlockNode>(); // This is also required for block-level LaTeX support, e.g. $$...$$

        // Also, you can use the following code to register/unregister multiple nodes at once if needed:
        MarkdownNode.Edit(builder => builder
            .Register<MathInlineNode>()
            .Register<MathBlockNode>()
        // .Unregister<SomeBuiltInNode>() // You can even unregister some built-in nodes if you want to disable certain Markdown features
        );
        AsyncImageLoader.DefaultDecoders =
        [
            SvgImageDecoder.Shared,
            DefaultBitmapDecoder.Shared
        ];
        MarkdownRenderer.ConfigurePipeline += x => x.UseMermaid();
        MarkdownNode.Register<MermaidBlockNode>();
        AsyncImageLoader.DefaultCache = FileBasedAsyncImageLoaderCache.Shared;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (TryHandOffCustomSchemeUrl()) return;

        this.ServiceProvider = Platform.CreateServiceProvider?.Invoke() ?? new ServiceCollection().BuildPostItServices();
        var settings = ServiceProvider.GetRequiredService<Settings>();
        var api = ServiceProvider.GetRequiredService<YavscApiClient>();
        api.StartSessionMaintenance();
        _ = ServiceProvider.GetRequiredService<AppUpdateService>().CheckAsync();
        if (!_exceptionHandlersRegistered)
        {
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
            _exceptionHandlersRegistered = true;
        }

        if (LiveMode && ApplicationLifetime is IClassicDesktopStyleApplicationLifetime liveDesktop)
        {
              // Here, we create a new LiveViewHost, located in the 'Live.Avalonia'
                // namespace, and pass an ILiveView implementation to it. The ILiveView
                // implementation should have a parameterless constructor! Next, we
                // start listening for any changes in the source files. And then, we
                // show the LiveViewHost window. Simple enough, huh?
                var window = new LiveViewHost(this, Console.WriteLine);
                var view = (MainView) CreateView(window);

                InitializeClassicDesktopLifetime(window, view, settings, liveDesktop);
   
                window.StartWatchingSourceFilesForHotReloading();
                Console.WriteLine("LiveViewHost started for hot reloading.");
                window.Show();
        }
        else {

            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                InitializeClassicDesktopLifetime(settings, desktop);
            }
            else if (ApplicationLifetime is IActivityApplicationLifetime singleViewFactoryApplicationLifetime)
            {
                InitializeActivityLifetime(settings, singleViewFactoryApplicationLifetime);
            }
            else if (ApplicationLifetime is ISingleViewApplicationLifetime singleViewPlatform)
            {
                InitializeSingleViewLifetime(settings, singleViewPlatform);
            }
        }


#if DEBUG
        // Here we subscribe to ReactiveUI default exception handler to avoid app
        // termination in case if we do something wrong in our view models. See:
        // https://www.reactiveui.net/docs/handbook/default-exception-handler/
        //
        // In case if you are using another MV* framework, please refer to its
        // documentation explaining global exception handling.
        Console.WriteLine("Debug mode: ReactiveUI default exception handler is set.");
        RxApp.DefaultExceptionHandler = Observer.Create<Exception>(Console.WriteLine);
#endif

        base.OnFrameworkInitializationCompleted();
    }
    public static string AppName { get; } = "PostIt";

    private static void OnUnhandledException(object? sender, UnhandledExceptionEventArgs args)
    {
        if (args.ExceptionObject is Exception exception && Current is App app)
            app.ServiceProvider?.GetService<YavscApiClient>()
                ?.QueueExceptionReport(exception, AppName);
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs args)
    {
        if (Current is App app)
            app.ServiceProvider?.GetService<YavscApiClient>()
                ?.QueueExceptionReport(args.Exception, AppName);
    }

    public static async Task<bool> ConfirmAsync(
        string title,
        string message,
        string confirmText = "Confirmer",
        string cancelText = "Annuler")
    {
        var app = Current as App;
        if (app is null || app.View is null)
            return false;

        var vm = new ConfirmationDialogViewModel(title, message, confirmText, cancelText);
        await app.PushPageAsync(vm);
        return await vm.WaitForResultAsync();
    }

    public async Task<Page> PushPageAsync(ViewModelBase viewModel)
    {
        var mainView = View ?? throw new InvalidOperationException("The navigation root is not initialized.");
        if (OperatingSystem.IsAndroid() &&
            mainView.NavRoot.NavigationStack.LastOrDefault() is { } currentPage &&
            ReferenceEquals(currentPage.DataContext, viewModel))
        {
            return currentPage;
        }

        var template = DataTemplates.FirstOrDefault(t => t.Match(viewModel));
        if (template is null)
        {
            throw new InvalidOperationException($"No IDataTemplate found for {viewModel.GetType().Name}.");
        }

        Control? view = template.Build(viewModel) ;
        if (view is null)
        {
            throw new InvalidOperationException(
                $"Template for {viewModel.GetType().Name} returned <null>.");
        }

        var page = view as Page;
        if (page is null)
        {
            // NavigationPage expects Page instances. Wrap any fallback control
            // (e.g. ViewLocator error TextBlock) into a ContentPage so it can render.
            page = new ContentPage { Content = view };
        }

        page.DataContext = viewModel;

        // Avoid stacking the same singleton page twice (e.g. SettingsPage).
        var stack = mainView.NavRoot.NavigationStack;
        if (stack.Count > 0 && ReferenceEquals(stack[stack.Count - 1], page))
        {
            return page;
        }

        await mainView.NavRoot.PushAsync(page);
        return page;
    }

    public void InitializeSingleViewLifetime(Settings settings, ISingleViewApplicationLifetime singleViewPlatform)
    {
        var rootView = ServiceProvider!.GetRequiredService<MainView>();
        ConfigureRootView(rootView);
        ApplyStettings(settings);
        singleViewPlatform.MainView = rootView;
    }

    public void InitializeActivityLifetime(Settings settings, IActivityApplicationLifetime singleViewFactoryApplicationLifetime)
    {
        singleViewFactoryApplicationLifetime.MainViewFactory =
            () => CreateActivityView(settings);
    }

    internal MainView CreateActivityView(Settings settings)
    {
        var pages = View?.NavRoot.NavigationStack
            .Select(page => (PageType: page.GetType(), page.DataContext))
            .ToArray();
        var rootView = ServiceProvider!.GetRequiredService<MainView>();
        var restoredPages = pages?.Select(state =>
        {
            // Do not reuse controls belonging to a destroyed Android activity.
            var page = (Page)ActivatorUtilities.CreateInstance(ServiceProvider!, state.PageType);
            page.DataContext = state.DataContext;
            return page;
        }).ToArray();
        ConfigureRootView(rootView, restoredPages);
        ApplyStettings(settings);
        return rootView;
    }

    public void InitializeClassicDesktopLifetime(Settings settings, IClassicDesktopStyleApplicationLifetime desktop)
    {
        var window = ServiceProvider!.GetRequiredService<MainWindow>();
        var mainView = (MainView)CreateView(window);
        InitializeClassicDesktopLifetime(window, mainView, settings, desktop);
    }

    public void InitializeClassicDesktopLifetime(Window window, MainView mainView,  Settings settings, IClassicDesktopStyleApplicationLifetime desktop)
    {
        this.ConfigureRootView(mainView);
        ApplyStettings(settings);
        desktop.MainWindow = window;
        window.Content = mainView;
        window.Show();
    }

    public void ConfigureRootView(MainView rootView)
        => ConfigureRootView(rootView, null);

    private void ConfigureRootView(MainView rootView, Page[]? restoredPages)
    {
        var initialized = false;
        void InitializeNavigation() =>
            Dispatcher.UIThread.Post(async () =>
            {
                if (initialized)
                    return;
                initialized = true;
                if (restoredPages is { Length: > 0 })
                {
                    foreach (var page in restoredPages)
                        await rootView.NavRoot.PushAsync(page, null);
                }
                else
                {
                    await BootOnceAsync();
                    if (rootView.NavRoot.NavigationStack.Count == 0)
                    {
                        var home = new HomePage
                        {
                            DataContext = ServiceProvider!.GetRequiredService<HomePageViewModel>()
                        };
                        await rootView.NavRoot.PushAsync(home, null);
                    }
                }
            });
        rootView.AttachedToVisualTree += (_, _) => InitializeNavigation();

        var sessionStatus = ServiceProvider!.GetRequiredService<SessionStatusViewModel>();
        if (!_sessionNavigationConfigured)
        {
            sessionStatus.LogoutCompleted += () => View!.NavRoot.PopToRootAsync();
            _sessionNavigationConfigured = true;
        }
        if (rootView.DataContext==null)
            rootView.DataContext = ServiceProvider!.GetRequiredService<HomePageViewModel>();

        this.View = rootView;
        if (rootView.IsAttachedToVisualTree())
            InitializeNavigation();
    }

    /// <summary>
    /// Test-only hook: bind a concrete <see cref="MainView"/> so
    /// command-driven navigation paths (<see cref="PushPage"/>) can
    /// push onto a real <see cref="NavigationPage"/> in headless
    /// fixtures that do not run the full desktop lifetime bootstrap.
    /// </summary>
    internal void AttachMainWindow(MainView mainView)
    {
        View = mainView ?? throw new ArgumentNullException(nameof(mainView));
    }

    private static void ApplyStettings(Settings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.SelectedLanguage))
            Yavsc.Lang.Resources.Culture = new CultureInfo(settings.SelectedLanguage);
        Current!.RequestedThemeVariant =
            settings.DarkMode ? ThemeVariant.Dark : ThemeVariant.Light;
    }


    private Task BootOnceAsync()
    {
        return _bootTask ??= BootAsync(ServiceProvider!);
    }

    /// <summary>
    /// Refresh cached OIDC tokens once per application process.
    /// Each root view initializes or restores its own navigation stack separately.
    /// </summary>
    private static async Task BootAsync(IServiceProvider provider)
    {
        var sessionStatus = provider.GetRequiredService<SessionStatusViewModel>();
        await sessionStatus.InitializeAsync();
        await provider.GetRequiredService<MessagingSession>().StartAsync(connectOnLogin: OperatingSystem.IsAndroid());
    }

    /// <summary>
    /// Resolve a fresh <c>MainPageViewModel</c> from DI and push its
    /// mapped page (via <see cref="ViewLocator"/>) on top
    /// of the current navigation stack.
    /// </summary>
    public static async Task PushBlogsPageAsync()
    {
        var app = (App)Current!;
        var mainVm = app.ServiceProvider!.GetRequiredService<BlogsViewModel>();
        await mainVm.InitializeAsync();
        await app.PushPageAsync(mainVm);
    }

    private bool TryHandOffCustomSchemeUrl()
    {
        var url = SchemeUrlDetector.FindCallbackUrl(Environment.GetCommandLineArgs());
        if (url is null) return false;

        // Best-effort: try to send the URL to the running
        // instance via the named pipe. If the pipe isn't
        // answering, just exit — there's no 1st instance
        // to forward to (e.g. user double-clicked the link
        // after closing PostIt). Falling through with a
        // normal startup would be confusing.
        try
        {
            SingleInstance.TryHandOffAsync(url).GetAwaiter().GetResult();
        }
        catch
        {
            // Pipe errors are non-fatal for the 2nd-instance
            // hand-off.
        }

        if (ApplicationLifetime is IControlledApplicationLifetime lifetime)
        {
            lifetime.Shutdown(0);
        }
        else
        {
            Environment.Exit(0);
        }
        return true;
    }

    internal async Task GoBackAsync()
    {
        await View!.NavRoot.PopAsync();
    }

    internal static void UseConfigFile(string configFile)
    {
        CliConfigFileSpecification = configFile;
    }

    internal static void EnableLiveMode()
    {
        LiveMode = true;
    }

    public object CreateView(Window window)
    {
        if (this.ServiceProvider == null)
        {
            var serviceCollection = new ServiceCollection();
            this.ServiceProvider = serviceCollection.BuildPostItServices();
        }
        if (window.DataContext == null)
            window.DataContext = ServiceProvider!.GetRequiredService<HomePageViewModel>();

        // The AppView class will inherit the DataContext
        // of the window. The AppView class can be a
        // UserControl, a Grid, a TextBlock, whatever.
        this.View = ServiceProvider!.GetRequiredService<MainView>();
        this.ConfigureRootView(this.View);
        return this.View;
    }
}
