using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using HtpcPlayer.Core;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// A small card to sign in to Last.fm (user name and password, with a switch to show the password), opened when scrobbling is
/// turned on without a login. Frosted glass like the other cards. The password is never kept: it is sent once, and Last.fm's
/// session key is what stays. Without the app's own API key (LastFmApp), its key and secret are asked as well.
/// </summary>
public sealed class DesktopLastFmLogin : Grid
{
    private readonly IDesktopHost host;
    private readonly Visual scene;
    private DesktopLook look;
    private readonly Border card = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(1), Width = 380 };
    private readonly Grid cardBody = new();
    private readonly StackPanel body = new() { Margin = new Thickness(22, 18, 22, 20) };
    private DeskGlass? glass;
    private DeskFloat? floating;
    private TextBox user = new(), key = new(), secret = new(), plain = new();
    private PasswordBox password = new();
    private TextBlock problem = new();
    private bool signing;

    public DesktopLastFmLogin(IDesktopHost host, DesktopLook look, Visual scene)
    {
        this.host = host;
        this.look = look;
        this.scene = scene;
        Visibility = Visibility.Collapsed;
        Background = Brushes.Transparent;
        Focusable = true;
        FocusVisualStyle = null;
        MouseLeftButtonUp += (_, e) => { if (e.OriginalSource == this) Close(); };
        cardBody.Children.Add(body);
        card.Child = cardBody;
        card.Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 4, Opacity = 0.45, Color = Colors.Black };
        card.MouseLeftButtonUp += (_, e) => e.Handled = true;
        Children.Add(card);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Close();
        };
    }

    public bool IsOpen => Visibility == Visibility.Visible;

    /// <summary>The card closed (signed in or not): the switches that show the state are drawn again.</summary>
    public event Action? Closed;
    private string L(string k) => host.Loc[k];

    public void Open(DesktopLook current)
    {
        look = current;
        Build();
        if (!IsOpen)
        {
            Visibility = Visibility.Visible;
            CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
            TranslateTransform rise = new(0, 14);
            card.RenderTransform = rise;
            card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.DeskMs(180)) { EasingFunction = ease });
            rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, Motion.DeskMs(240)) { EasingFunction = ease });
        }
        Dispatcher.BeginInvoke(new Action(() => { user.Focus(); Keyboard.Focus(user); user.SelectAll(); }), System.Windows.Threading.DispatcherPriority.Input);
    }

    public void Close()
    {
        if (!IsOpen) return;
        password.Clear();
        plain.Clear();
        DoubleAnimation away = new(0, TimeSpan.FromMilliseconds(130));
        away.Completed += (_, _) => { if (card.Opacity < 0.05) Visibility = Visibility.Collapsed; };
        card.BeginAnimation(OpacityProperty, away);
        Closed?.Invoke();
    }

    private TextBox Field(string text, bool wide = true) => new()
    {
        Text = text, FontSize = 13.5, FontFamily = look.Font, Foreground = look.TextBrush, CaretBrush = look.TextBrush, SelectionBrush = look.AccentBrush,
        Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(9, 7, 9, 7),
    };

    private Border Boxed(UIElement inner) => new() { CornerRadius = new CornerRadius(DesktopLook.R(8)), Background = look.HoverBrush, Child = inner, Margin = new Thickness(0, 0, 0, 10) };

    private TextBlock Label(string key) => new() { Text = L(key), FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, Margin = new Thickness(2, 0, 0, 4) };

    private void Build()
    {
        double radius = DesktopLook.R(12);
        card.CornerRadius = new CornerRadius(radius);
        card.BorderBrush = look.DividerBrush;
        if (glass == null)
        {
            glass = new DeskGlass(scene, card, look, radius, 30);
            cardBody.Children.Insert(0, glass);
        }
        else glass.SetLook(look, radius);

        body.Children.Clear();
        DockPanel head = new() { Margin = new Thickness(0, 0, 0, 4) };
        DeskButton close = new("close", 15, look.SecondaryBrush, tooltip: L("desktop.close"));
        close.Click += Close;
        close.SetLook(look.SecondaryBrush, look.HoverBrush);
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(new TextBlock { Text = L("lastfm.login_title"), FontSize = 18, FontWeight = FontWeights.SemiBold, FontFamily = look.TitleFont, Foreground = look.TextBrush, VerticalAlignment = VerticalAlignment.Center });
        body.Children.Add(head);
        floating ??= DeskFloat.Make(this, card, host.Config, "lastfm-login");
        floating.DragBy(head);
        body.Children.Add(new TextBlock { Text = L("lastfm.login_help"), FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) });

        // (without the app's own key, the person's own key and secret are needed too)
        key = Field(host.Config.LastFmKey);
        secret = Field(host.Config.LastFmSecret);
        if (!host.LastFmClient.HasKey)
        {
            body.Children.Add(Label("listen.lastfm_key"));
            body.Children.Add(Boxed(key));
            body.Children.Add(Label("listen.lastfm_secret"));
            body.Children.Add(Boxed(secret));
        }

        user = Field(host.Config.LastFmUser);
        body.Children.Add(Label("lastfm.login_user"));
        body.Children.Add(Boxed(user));

        password = new PasswordBox
        {
            FontSize = 13.5, FontFamily = look.Font, Foreground = look.TextBrush, CaretBrush = look.TextBrush, SelectionBrush = look.AccentBrush,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(9, 7, 9, 7),
        };
        plain = Field("");
        plain.Visibility = Visibility.Collapsed;
        Grid passwordHost = new();
        passwordHost.Children.Add(password);
        passwordHost.Children.Add(plain);
        body.Children.Add(Label("lastfm.login_password"));
        body.Children.Add(Boxed(passwordHost));

        // show the password: a small switch
        bool shown = false;
        Border track = new() { Width = 32, Height = 18, CornerRadius = new CornerRadius(9), Background = look.HoverBrush, VerticalAlignment = VerticalAlignment.Center };
        Border knob = new() { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = look.DimBrush, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(3, 0, 0, 0) };
        track.Child = knob;
        void Paint()
        {
            track.Background = shown ? look.AccentBrush : look.HoverBrush;
            knob.Background = shown ? (look.Light ? Brushes.White : look.BackgroundBrush) : look.DimBrush;
            knob.Margin = new Thickness(shown ? 17 : 3, 0, 0, 0);
        }
        StackPanel toggle = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 0, 0, 14), Cursor = Cursors.Hand, Background = Brushes.Transparent };
        toggle.Children.Add(track);
        toggle.Children.Add(new TextBlock { Text = L("lastfm.login_show"), FontSize = 12.5, FontFamily = look.Font, Foreground = look.SecondaryBrush, Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        toggle.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            shown = !shown;
            if (shown) { plain.Text = password.Password; plain.Visibility = Visibility.Visible; password.Visibility = Visibility.Collapsed; plain.Focus(); plain.CaretIndex = plain.Text.Length; }
            else { password.Password = plain.Text; password.Visibility = Visibility.Visible; plain.Visibility = Visibility.Collapsed; password.Focus(); }
            Paint();
        };
        Paint();
        body.Children.Add(toggle);

        problem = new TextBlock { FontSize = 12, FontFamily = look.Font, Foreground = new SolidColorBrush(Color.FromRgb(0xE0, 0x5A, 0x5A)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 10), Visibility = Visibility.Collapsed };
        body.Children.Add(problem);

        Border go = Button(L("lastfm.login_go"), true);
        TextBlock goText = (TextBlock)go.Child;
        async void Send()
        {
            if (signing) return;
            string typedUser = user.Text.Trim();
            string typedPassword = shown ? plain.Text : password.Password;
            if (!host.LastFmClient.HasKey && (key.Text.Trim().Length == 0 || secret.Text.Trim().Length == 0)) { Fail(L("lastfm.login_need_key")); return; }
            if (typedUser.Length == 0 || typedPassword.Length == 0) { Fail(L("lastfm.login_need_both")); return; }
            signing = true;
            problem.Visibility = Visibility.Collapsed;
            goText.Text = L("lastfm.login_signing");
            if (!host.LastFmClient.HasKey)
            {
                host.Config.LastFmKey = key.Text.Trim();
                host.Config.LastFmSecret = secret.Text.Trim();
            }
            host.Config.LastFmUser = typedUser;
            string error = await host.LastFmClient.SignInAsync(typedUser, typedPassword);
            signing = false;
            goText.Text = L("lastfm.login_go");
            if (error.Length > 0) { Fail(host.Loc.Format("listen.lastfm_failed", error)); return; }
            host.Config.LastFmScrobble = true;
            host.SaveConfig();
            host.ShowToast(host.Loc.Format("listen.lastfm_signed", typedUser));
            _ = host.LastFmClient.FlushAsync();
            Close();
        }
        go.MouseLeftButtonUp += (_, e) => { e.Handled = true; Send(); };
        Border cancel = Button(L("tags.cancel"), false);
        cancel.MouseLeftButtonUp += (_, e) => { e.Handled = true; Close(); };
        void Enter(object? s, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; Send(); } }
        user.KeyDown += Enter;
        key.KeyDown += Enter;
        secret.KeyDown += Enter;
        password.KeyDown += Enter;
        plain.KeyDown += Enter;
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        buttons.Children.Add(go);
        body.Children.Add(buttons);
    }

    private void Fail(string text)
    {
        problem.Text = text;
        problem.Visibility = Visibility.Visible;
    }

    private Border Button(string text, bool main) => new()
    {
        CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(main ? 8 : 0, 0, 0, 0), Cursor = Cursors.Hand,
        Background = main ? look.AccentBrush : look.HoverBrush,
        Child = new TextBlock { Text = text, FontSize = 13, FontFamily = look.Font, Foreground = main ? (look.Light ? Brushes.White : look.BackgroundBrush) : look.TextBrush },
    };
}
