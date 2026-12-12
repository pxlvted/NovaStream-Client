using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace NovaStream.Desktop;

public partial class MainWindow : Window
{
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? session;
    private DesktopSettings settings = DesktopSettings.Load();
    private NovaApi? api;
    private Listener? listener;
    private bool registering;
    private bool connecting;
    private bool signingOut;
    private bool closing;
    private bool readyToClose;

    public MainWindow()
    {
        InitializeComponent();
        InitializePlayer();
        InitializeEqualizer();
        InitializeVisuals();
        ApplyAppearance();
        SystemEvents.UserPreferenceChanged += WindowsPreferenceChanged;
    }

    private async void WindowLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= WindowLoaded;
        ApplyAppearance();
        ServerAddress.Text = settings.ServerUrl ?? "";
        if (ServerConnection.TryParse(ServerAddress.Text, out var server) && server is not null)
        {
            UsernameInput.Focus();
            await ConnectAsync(server, restore: true);
        }
        else
            ServerAddress.Focus();
    }

    private async void ConnectClicked(object sender, RoutedEventArgs e)
    {
        if (!ServerConnection.TryParse(ServerAddress.Text, out var server) || server is null)
        {
            ConnectionMessage("Enter the server address, including the port if needed.", error: true);
            ServerAddress.Focus();
            return;
        }
        if (UsernameInput.Text.Trim().Length == 0 || PasswordInput.Password.Length == 0)
        {
            ConnectionMessage("Enter a username and password.", error: true);
            return;
        }
        await ConnectAsync(server, restore: false);
    }

    private async Task ConnectAsync(Uri server, bool restore)
    {
        if (connecting || signingOut || closing)
            return;

        connecting = true;
        ConnectionForm.IsEnabled = false;
        NovaApi? candidate = new(server);
        try
        {
            if (restore && !candidate.RestoreSession())
                return;

            ConnectionMessage($"Connecting to {server.Authority}…");
            await ServerConnection.VerifyAsync(server, lifetime.Token);
            var reply = restore
                ? await candidate.GetAsync<AccountResponse>("/auth/me", lifetime.Token)
                : await candidate.SendAsync<AccountResponse>(HttpMethod.Post, registering ? "/auth/register" : "/auth/login",
                    new { username = UsernameInput.Text.Trim(), password = PasswordInput.Password }, lifetime.Token);
            await FinishPlaybackAsync();
            lifetime.Token.ThrowIfCancellationRequested();
            CloseSession();
            api = candidate;
            candidate = null;
            listener = reply.User;
            session = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            SetValue(AlbumArt.CacheProperty, new ArtworkCache(api, session.Token));
            settings = settings with { ServerUrl = server.AbsoluteUri };
            SaveSettings();
            TrySaveSession(api);
            PasswordInput.Clear();
            UsernameInput.Text = listener.Username;
            ServerAddress.Text = server.GetLeftPart(UriPartial.Authority);
            AccountButton.Content = new TextBlock { Text = listener.Username, TextTrimming = TextTrimming.CharacterEllipsis };
            AccountButton.ToolTip = $"{listener.Username} · {server.Authority}";
            ConnectionPage.Visibility = Visibility.Collapsed;
            Workspace.Visibility = Visibility.Visible;
            SetQueueVisible(settings.Studio.QueueOpen);
            SetVolumeForServer(server);
            PlayButton.Focus();
            var token = session.Token;
            await Task.WhenAll(LoadAccountLibraryAsync(api, token), RestorePlaybackAsync(api, token));
        }
        catch (NovaApiException error) when (restore && error.Status == HttpStatusCode.Unauthorized)
        {
            if (candidate is not null)
                TryForgetSession(candidate);
            ConnectionMessage("Your session expired. Sign in to continue.");
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
        catch (Exception error) when (IsExpected(error))
        {
            if (Workspace.IsVisible)
                ShowStatus(ErrorMessage(error), error: true);
            else
                ConnectionMessage(ErrorMessage(error), error: true);
        }
        finally
        {
            candidate?.Dispose();
            connecting = false;
            ConnectionForm.IsEnabled = true;
        }
    }

    private void AuthModeClicked(object sender, RoutedEventArgs e)
    {
        registering = !registering;
        AuthTitle.Text = registering ? "Create a listener account" : "Sign in to your server";
        ConnectButton.Content = registering ? "_Create account" : "_Sign in";
        ModeButton.Content = registering ? "Use an existing account" : "Create an account";
        ConnectionMessage(registering ? "Choose a username and a password of at least eight characters." : "");
        UsernameInput.Focus();
    }

    private void ShowConnection()
    {
        if (connecting || signingOut)
            return;
        Workspace.Visibility = Visibility.Collapsed;
        ConnectionPage.Visibility = Visibility.Visible;
        CancelConnection.Visibility = api is null ? Visibility.Collapsed : Visibility.Visible;
        PasswordInput.Clear();
        ConnectionMessage("");
        ServerAddress.Focus();
        ServerAddress.SelectAll();
    }

    private void CancelConnectionClicked(object sender, RoutedEventArgs e)
    {
        if (api is null)
            return;
        ConnectionPage.Visibility = Visibility.Collapsed;
        Workspace.Visibility = Visibility.Visible;
        AccountButton.Focus();
    }

    private void AccountClicked(object sender, RoutedEventArgs e)
    {
        OpenMenu(AccountButton,
            ("Switch server", () => { ShowConnection(); return Task.CompletedTask; }),
            ("Sign out", SignOutAsync));
    }

    private async Task SignOutAsync()
    {
        if (connecting || signingOut || api is not { } current || session is null)
            return;
        signingOut = true;
        AccountButton.IsEnabled = false;
        var token = session.Token;
        try
        {
            await FinishPlaybackAsync();
            await current.SendAsync(HttpMethod.Post, "/auth/logout", null, token);
        }
        catch (Exception error) when (IsExpected(error))
        {
            Trace.TraceWarning("Server sign-out: {0}", error.Message);
        }
        finally
        {
            signingOut = false;
            AccountButton.IsEnabled = true;
        }
        if (closing)
            return;
        TryForgetSession(current);
        CloseSession();
        ShowConnection();
    }

    private void CloseSession()
    {
        session?.Cancel();
        StopPlayback();
        ResetLibrary();
        ClearValue(AlbumArt.CacheProperty);
        session?.Dispose();
        session = null;
        api?.Dispose();
        api = null;
        listener = null;
    }

    private static void TrySaveSession(NovaApi account)
    {
        try { account.SaveSession(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
        {
            Trace.TraceWarning("Could not save the listener session: {0}", error.Message);
        }
    }

    private static void TryForgetSession(NovaApi account)
    {
        try { account.ForgetSession(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Could not remove the saved listener session: {0}", error.Message);
        }
    }

    private void WindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && EqualizerOverlay.Visibility == Visibility.Visible)
        {
            EqualizerOverlay.Visibility = Visibility.Collapsed;
            EqualizerPresetMenu.Visibility = Visibility.Collapsed;
            SetNavSelection(EqualizerButton, false);
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.L: ShowConnection(); break;
                case Key.OemComma: AppearanceClicked(sender, e); break;
                case Key.F when Workspace.IsVisible: SearchInput.Focus(); SearchInput.SelectAll(); break;
                case Key.R when Workspace.IsVisible: _ = RefreshPageAsync(); break;
                default: return;
            }
        }
        else if (Keyboard.Modifiers == ModifierKeys.Alt && Workspace.IsVisible)
        {
            switch (e.SystemKey == Key.None ? e.Key : e.SystemKey)
            {
                case Key.Left: BackClicked(sender, e); break;
                case Key.Right: ForwardClicked(sender, e); break;
                default: return;
            }
        }
        else if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None && Workspace.IsVisible &&
            Keyboard.FocusedElement is not (TextBox or PasswordBox or Button or Slider or ListBoxItem))
            TogglePlayClicked(sender, e);
        else
            return;

        e.Handled = true;
    }

    private void AppearanceClicked(object sender, RoutedEventArgs e)
    {
        var queueWasOpen = QueuePanel.Visibility == Visibility.Visible;
        var dialog = new AppearanceWindow(settings, preview => ApplyAppearance(preview,
            preview.Studio.QueueOpen == settings.Studio.QueueOpen ? queueWasOpen : preview.Studio.QueueOpen), NowCover.SourcePath) { Owner = this };
        dialog.SetValue(AlbumArt.CacheProperty, GetValue(AlbumArt.CacheProperty));
        if (dialog.ShowDialog() == true)
        {
            var queuePreferenceChanged = settings.Studio.QueueOpen != dialog.Settings.Studio.QueueOpen;
            settings = dialog.Settings;
            if (queuePreferenceChanged)
                queueWasOpen = settings.Studio.QueueOpen;
            SaveSettings();
        }
        ApplyAppearance();
        SetQueueVisible(queueWasOpen);
    }

    private void WindowsPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
            Dispatcher.BeginInvoke(() =>
            {
                if (settings.Theme == ColorTheme.Windows && !closing)
                    ApplyAppearance();
            });
    }

    internal static void ApplyCaption(Window window, bool light)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
            return;
        var dark = light ? 0 : 1;
        if (DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int)) != 0)
            _ = DwmSetWindowAttribute(handle, 19, ref dark, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    private void SaveSettings()
    {
        try { settings.Save(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (Workspace.IsVisible)
                ShowStatus("Your settings could not be written to this Windows account.", error: true);
            Trace.TraceWarning("Could not save settings: {0}", error.Message);
        }
    }

    private void ConnectionMessage(string message, bool error = false)
    {
        ConnectionStatus.Text = message;
        ConnectionStatus.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ConnectionStatus.SetResourceReference(ForegroundProperty, error ? "ErrorBrush" : "MutedBrush");
    }

    private void ShowStatus(string message, bool error = false)
    {
        WorkspaceStatus.Text = message;
        WorkspaceStatus.ToolTip = message;
        WorkspaceStatus.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        WorkspaceStatus.SetResourceReference(ForegroundProperty, error ? "ErrorBrush" : "MutedBrush");
    }

    private static bool IsExpected(Exception error) => error is NovaApiException or HttpRequestException or IOException or
        UnauthorizedAccessException or OperationCanceledException or JsonException or InvalidOperationException or NotSupportedException or
        COMException or NAudio.MmException;

    private static string ErrorMessage(Exception error) => error switch
    {
        HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } => "The server’s HTTPS certificate could not be verified.",
        HttpRequestException => "Could not reach your NovaStream server. Check its address and your connection.",
        OperationCanceledException => "The request took too long. Please try again.",
        JsonException or NotSupportedException => "The server response could not be read. Check that the address points to NovaStream.",
        NovaApiException { Status: HttpStatusCode.Unauthorized } => error.Message,
        _ => error.Message
    };

    private void OpenMenu(Button anchor, params (string Title, Func<Task> Action)[] entries)
    {
        var menu = new ContextMenu();
        menu.SetResourceReference(Control.BackgroundProperty, "PanelBrush");
        menu.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        menu.SetResourceReference(Control.BorderBrushProperty, "BorderBrush");
        foreach (var entry in entries)
        {
            var item = new MenuItem { Header = entry.Title, Padding = new Thickness(11, 6, 11, 6) };
            item.Click += async (_, _) => await RunActionAsync(entry.Action);
            menu.Items.Add(item);
        }
        menu.PlacementTarget = anchor;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private async Task RunActionAsync(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) when (closing || session?.IsCancellationRequested != false) { }
        catch (Exception error) when (IsExpected(error))
        {
            ShowStatus(ErrorMessage(error), error: true);
        }
    }

    protected override async void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (readyToClose)
            return;
        e.Cancel = true;
        if (closing)
            return;
        closing = true;
        // Leave the current session available while the last queue snapshot is sent.
        await FinishPlaybackAsync();
        lifetime.Cancel();
        CloseSession();
        SaveSettings();
        SystemEvents.UserPreferenceChanged -= WindowsPreferenceChanged;
        await DisposePlayerAsync();
        lifetime.Dispose();
        readyToClose = true;
        _ = Dispatcher.BeginInvoke(Close);
    }
}
