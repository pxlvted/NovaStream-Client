using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;

namespace NovaStream.Desktop;

public partial class MainWindow : Window
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly CancellationToken cancellationToken;
    private readonly string desktopScript;
    private DesktopSettings settings = DesktopSettings.Load();
    private Task<CoreWebView2Environment>? environmentTask;
    private WebView2? browser;
    private Uri? connectedServer;
    private bool connecting;

    public MainWindow()
    {
        InitializeComponent();
        cancellationToken = lifetime.Token;
        using var resource = typeof(MainWindow).Assembly.GetManifestResourceStream("NovaStream.Desktop.Assets.desktop.js")!;
        using var reader = new StreamReader(resource);
        desktopScript = reader.ReadToEnd();
        ApplyShellTheme();
        SystemEvents.UserPreferenceChanged += WindowsPreferenceChanged;
    }

    private async void WindowLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= WindowLoaded;
        ApplyShellTheme();
        ServerAddress.Text = settings.ServerUrl ?? "";
        if (ServerAddress.Text.Length > 0)
            await ConnectAsync();
        else
            ServerAddress.Focus();
    }

    private async void ConnectClicked(object sender, RoutedEventArgs e) => await ConnectAsync();
    private void ServerClicked(object sender, RoutedEventArgs e) => ShowConnection();
    private void BackClicked(object sender, RoutedEventArgs e) => ShowBrowser();

    private void ReloadClicked(object sender, RoutedEventArgs e)
    {
        if (!connecting && !ConnectionPage.IsVisible)
            browser?.CoreWebView2.Reload();
    }

    private void WindowKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control)
            return;

        switch (e.Key)
        {
            case Key.L when !connecting:
                ShowConnection();
                break;
            case Key.R when !connecting && !ConnectionPage.IsVisible:
                browser?.CoreWebView2.Reload();
                break;
            case Key.OemComma:
                AppearanceClicked(this, e);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private async Task ConnectAsync()
    {
        if (connecting)
            return;

        if (!ServerConnection.TryParse(ServerAddress.Text, out var server) || server is null)
        {
            SetStatus("Enter a server address such as https://music.example.com or http://192.168.1.25:3000.", error: true);
            return;
        }

        connecting = true;
        ConnectButton.IsEnabled = ServerAddress.IsEnabled = BackButton.IsEnabled = ServerButton.IsEnabled = false;
        SetStatus($"Connecting to {server.Authority}…");
        WebView2? candidate = null;
        try
        {
            await ServerConnection.VerifyAsync(server, cancellationToken);
            var environment = await GetEnvironmentAsync().WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            candidate = new WebView2
            {
                IsHitTestVisible = false,
                Focusable = false,
                DefaultBackgroundColor = settings.PageTheme == "light"
                    ? System.Drawing.Color.White : System.Drawing.Color.FromArgb(18, 18, 18)
            };
            BrowserHost.Children.Add(candidate);
            ServerIndicator.Text = $"Loading {server.Authority}…";
            ConnectionPage.Visibility = Visibility.Collapsed;
            BrowserHost.Visibility = Visibility.Visible;
            var profile = environment.CreateCoreWebView2ControllerOptions();
            profile.ProfileName = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(server.AbsoluteUri)));
            await candidate.EnsureCoreWebView2Async(environment, profile).WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            var core = candidate.CoreWebView2;
            ConfigureBrowser(core, server);
            candidate.ZoomFactor = settings.Zoom / 100d;
            await NavigateAsync(core, server);
            await ApplyPageSettingsAsync(candidate);
            cancellationToken.ThrowIfCancellationRequested();

            DropBrowser();
            browser = candidate;
            candidate = null;
            connectedServer = server;
            var current = browser;
            core.NavigationCompleted += (_, args) => BrowserNavigationCompleted(current, args);
            core.ProcessFailed += (_, args) =>
            {
                if (ReferenceEquals(browser, current) &&
                    args.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited)
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (!ReferenceEquals(browser, current))
                            return;
                        DropBrowser();
                        ShowConnection("The NovaStream window stopped responding. Connect again to reopen it.");
                    });
            };
            browser.IsHitTestVisible = true;
            browser.Focusable = true;
            ServerAddress.Text = server.GetLeftPart(UriPartial.Authority);
            ServerIndicator.Text = server.Authority;
            ServerIndicator.ToolTip = server.AbsoluteUri;
            settings = settings with { ServerUrl = server.AbsoluteUri };
            ShowBrowser();
            SaveSettings();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (OperationCanceledException)
        {
            SetStatus("The server took too long to respond. Check the address and try again.", error: true);
        }
        catch (HttpRequestException error)
        {
            var message = error.HttpRequestError == HttpRequestError.SecureConnectionError
                ? "The secure connection failed. Check the server’s certificate and address."
                : "Could not reach this server. Check the address and your network connection.";
            SetStatus(message, error: true);
        }
        catch (TimeoutException)
        {
            SetStatus("The NovaStream page took too long to load. Try connecting again.", error: true);
        }
        catch (JsonException)
        {
            SetStatus("This address did not return a valid NovaStream health response.", error: true);
        }
        catch (InvalidOperationException error)
        {
            SetStatus(error.Message, error: true);
        }
        catch (Exception error) when (error is COMException or IOException or UnauthorizedAccessException or ArgumentException or WebView2RuntimeNotFoundException)
        {
            Trace.TraceError("Could not open NovaStream: {0}", error);
            SetStatus("The built-in web view couldn't open. Restart NovaStream or repair the installation.", error: true);
        }
        finally
        {
            if (candidate is not null)
            {
                BrowserHost.Children.Remove(candidate);
                candidate.Dispose();
            }
            if (candidate is not null)
                ConnectionPage.Visibility = Visibility.Visible;
            if (ConnectionPage.IsVisible)
            {
                BrowserHost.Visibility = Visibility.Collapsed;
                ServerIndicator.Text = connectedServer?.Authority ?? "";
            }
            connecting = false;
            ConnectButton.IsEnabled = ServerAddress.IsEnabled = BackButton.IsEnabled = ServerButton.IsEnabled = true;
        }
    }

    private async Task<CoreWebView2Environment> GetEnvironmentAsync()
    {
        environmentTask ??= CreateEnvironmentAsync();
        try
        {
            return await environmentTask;
        }
        catch
        {
            environmentTask = null;
            throw;
        }
    }

    private static async Task<CoreWebView2Environment> CreateEnvironmentAsync()
    {
        var dataFolder = Path.Combine(DesktopSettings.DataFolder, "WebView2");
        var fixedRuntime = Path.Combine(AppContext.BaseDirectory, "WebView2Runtime");
        if (!File.Exists(Path.Combine(fixedRuntime, "msedgewebview2.exe")))
            return await CoreWebView2Environment.CreateAsync(userDataFolder: dataFolder);

        // Prefer an installed runtime at least as recent as the offline copy.
        try
        {
            var evergreenVersion = CoreWebView2Environment.GetAvailableBrowserVersionString();
            var fixedVersion = CoreWebView2Environment.GetAvailableBrowserVersionString(fixedRuntime);
            if (CoreWebView2Environment.CompareBrowserVersions(evergreenVersion, fixedVersion) >= 0)
                return await CoreWebView2Environment.CreateAsync(userDataFolder: dataFolder);
        }
        catch (Exception error) when (error is WebView2RuntimeNotFoundException or COMException)
        {
            Trace.TraceInformation("Using the bundled WebView2 runtime: {0}", error.Message);
        }
        return await CoreWebView2Environment.CreateAsync(fixedRuntime, dataFolder);
    }

    private static void ConfigureBrowser(CoreWebView2 core, Uri server)
    {
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsWebMessageEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsBuiltInErrorPageEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.NavigationStarting += (_, args) => args.Cancel = !ServerConnection.IsSameOrigin(server, args.Uri);
        core.FrameNavigationStarting += (_, args) => args.Cancel = !ServerConnection.IsSameOrigin(server, args.Uri);
        core.NewWindowRequested += (_, args) => args.Handled = true;
        core.LaunchingExternalUriScheme += (_, args) => args.Cancel = true;
        core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
    }

    private async Task NavigateAsync(CoreWebView2 core, Uri server)
    {
        var completion = new TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Completed(object? sender, CoreWebView2NavigationCompletedEventArgs args) => completion.TrySetResult(args);

        core.NavigationCompleted += Completed;
        try
        {
            core.Navigate(server.AbsoluteUri);
            var result = await completion.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            if (!result.IsSuccess || !ServerConnection.IsSameOrigin(server, core.Source))
                throw new InvalidOperationException("The NovaStream page couldn't load. Check the server address or try again.");

            var matches = await core.ExecuteScriptAsync("Boolean(document.querySelector('#auth-view #login-form') && document.querySelector('#app-view #audio'))");
            if (matches != "true")
                throw new InvalidOperationException("The server responded, but its NovaStream sign-in and player could not be found.");
        }
        finally
        {
            core.NavigationCompleted -= Completed;
        }
    }

    private async void BrowserNavigationCompleted(WebView2 current, CoreWebView2NavigationCompletedEventArgs args)
    {
        if (!ReferenceEquals(current, browser) || connecting)
            return;
        if (!args.IsSuccess)
        {
            if (args.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled)
                return;
            DropBrowser();
            ShowConnection("The server page couldn't reload. Reconnect to try again.");
            return;
        }
        await RefreshAppearanceAsync();
    }

    private async void AppearanceClicked(object sender, RoutedEventArgs e)
    {
        var dialog = new AppearanceWindow(settings) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;

        var updated = dialog.Settings with { ServerUrl = settings.ServerUrl };
        settings = updated;
        SaveSettings();
        await RefreshAppearanceAsync();
    }

    private void WindowsPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
            Dispatcher.BeginInvoke(async () =>
            {
                if (settings.Theme == ColorTheme.Windows && !cancellationToken.IsCancellationRequested)
                    await RefreshAppearanceAsync();
            });
    }

    private async Task RefreshAppearanceAsync()
    {
        ApplyShellTheme();
        if (browser is not { } current)
            return;

        try
        {
            await ApplyPageSettingsAsync(current);
        }
        catch (Exception error) when (error is COMException or InvalidOperationException)
        {
            Trace.TraceWarning("Could not apply the desktop appearance: {0}", error.Message);
        }
    }

    private async Task ApplyPageSettingsAsync(WebView2 view)
    {
        view.ZoomFactor = settings.Zoom / 100d;
        view.DefaultBackgroundColor = settings.PageTheme == "light"
            ? System.Drawing.Color.White : System.Drawing.Color.FromArgb(18, 18, 18);
        var options = JsonSerializer.Serialize(new
        {
            theme = settings.PageTheme,
            accent = settings.Accent,
            sidebarWidth = settings.SidebarWidth,
            compact = settings.Density == Density.Compact,
            reduceMotion = settings.ReduceMotion
        });
        await view.CoreWebView2.ExecuteScriptAsync($"({desktopScript})({options})");
    }

    private void ApplyShellTheme()
    {
        settings.ApplyShellTheme();
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
        {
            var dark = settings.PageTheme == "light" ? 0 : 1;
            if (DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int)) != 0)
                _ = DwmSetWindowAttribute(handle, 19, ref dark, sizeof(int));
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    private void SaveSettings()
    {
        try
        {
            settings.Save();
            ServerButton.ToolTip = "Server (Ctrl+L)";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Could not save desktop settings: {0}", error.Message);
            ServerButton.ToolTip = "Could not save your desktop settings";
            if (ConnectionPage.IsVisible)
                SetStatus("Could not save your desktop settings.", error: true);
            else
                MessageBox.Show(this, "Your changes apply to this session. NovaStream couldn't save them to this Windows account.",
                    "NovaStream", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ShowConnection(string? error = null)
    {
        BrowserHost.Visibility = Visibility.Collapsed;
        ConnectionPage.Visibility = Visibility.Visible;
        ReloadButton.IsEnabled = false;
        BackButton.Visibility = browser is null ? Visibility.Collapsed : Visibility.Visible;
        if (connectedServer is not null)
            ServerAddress.Text = connectedServer.GetLeftPart(UriPartial.Authority);
        SetStatus(error ?? "", error is not null);
        ServerAddress.Focus();
        ServerAddress.SelectAll();
    }

    private void ShowBrowser()
    {
        if (browser is null)
            return;
        ConnectionPage.Visibility = Visibility.Collapsed;
        BrowserHost.Visibility = Visibility.Visible;
        ReloadButton.IsEnabled = true;
        browser.Focus();
    }

    private void SetStatus(string message, bool error = false)
    {
        ConnectionStatus.Text = message;
        ConnectionStatus.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ConnectionStatus.SetResourceReference(ForegroundProperty, error ? "ErrorBrush" : "MutedBrush");
    }

    private void DropBrowser()
    {
        if (browser is not { } current)
            return;
        browser = null;
        BrowserHost.Children.Remove(current);
        current.Dispose();
    }

    protected override void OnClosed(EventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= WindowsPreferenceChanged;
        lifetime.Cancel();
        DropBrowser();
        lifetime.Dispose();
        base.OnClosed(e);
    }
}
