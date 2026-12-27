using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace NuxieShell;

// The taskbar's own network and battery icons, each a small live indicator plus a flyout
// menu built fresh every time it opens, so it's never showing a stale reading.
internal sealed class NetworkTray
{
    private readonly Rectangle[] _bar = new Rectangle[4];
    private readonly TextBlock _label = Skin.Label("", 11);
    private readonly ContextMenu _menu = new();
    private readonly Window _owner;
    public readonly GlassButton Button;

    public NetworkTray(Window owner)
    {
        _owner = owner;
        var bars = new Canvas { Width = 16, Height = 12, Margin = new Thickness(0, 0, 6, 0) };
        for (var i = 0; i < 4; i++)
        {
            var r = new Rectangle { Width = 3, Fill = Skin.Dim };
            Canvas.SetLeft(r, i * 4);
            bars.Children.Add(r);
            _bar[i] = r;
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(bars);
        row.Children.Add(_label);
        Button = new GlassButton(row, Open) { Height = 30, VerticalAlignment = VerticalAlignment.Center };

        void Height(int i, double h) { _bar[i].Height = h; Canvas.SetTop(_bar[i], 12 - h); }
        for (var i = 0; i < 4; i++) Height(i, 3 + i * 3);
    }

    public void Update()
    {
        var s = Network.Current();
        var lit = s.WiredUp ? 4 : s.WifiOn && s.Ssid != null ? (s.Signal + 24) / 25 : 0;
        for (var i = 0; i < 4; i++) _bar[i].Fill = i < lit ? Skin.Text : Skin.Dim;
        _label.Text = s.WiredUp ? "Проводная сеть"
            : s.Ssid != null ? s.Ssid
            : !s.WifiPresent ? "Нет сети"
            : s.WifiOn ? "Не подключено" : "Wi-Fi выключен";
    }

    private void Open()
    {
        var s = Network.Current();
        _menu.Items.Clear();
        if (s.WiredUp) _menu.Items.Add(new MenuItem { Header = $"Проводная сеть: {s.WiredName}", IsEnabled = false });
        if (s.WifiPresent)
        {
            _menu.Items.Add(DesktopWindow.Item(s.WifiOn ? "Выключить Wi-Fi" : "Включить Wi-Fi", () => { Network.SetEnabled(!s.WifiOn); Update(); }));
            if (s.WifiOn)
            {
                _menu.Items.Add(new Separator());
                var networks = Network.Scan();
                if (networks.Count == 0) _menu.Items.Add(new MenuItem { Header = "Сети не найдены", IsEnabled = false });
                foreach (var n in networks.Take(12))
                {
                    var here = n;
                    var mark = here.Ssid == s.Ssid ? "✓ " : "";
                    var lock_ = here.Secure ? " 🔒" : "";
                    _menu.Items.Add(DesktopWindow.Item($"{mark}{here.Ssid} ({here.Signal}%){lock_}", () => Connect(here)));
                }
            }
        }
        else if (!s.WiredUp) _menu.Items.Add(new MenuItem { Header = "Сетевые адаптеры не найдены", IsEnabled = false });
        _menu.Items.Add(new Separator());
        _menu.Items.Add(DesktopWindow.Item("Обновить", Update));
        _menu.Items.Add(DesktopWindow.Item("Параметры сети Windows", () => Shell.Run("ms-settings:network-status")));
        _menu.PlacementTarget = Button;
        _menu.IsOpen = true;
    }

    private void Connect(Network.WifiNetwork n)
    {
        string password = null;
        if (n.Secure && !n.Saved)
        {
            password = AeroWindow.AskPassword(_owner, $"Пароль сети «{n.Ssid}»");
            if (password == null) return;
        }
        var (ok, message) = Network.Connect(n.Ssid, password);
        Update();
        if (!ok) MessageBox.Show(string.IsNullOrWhiteSpace(message) ? "Не удалось подключиться. Если сеть корпоративная (802.1x), подключите её через параметры Windows." : message, "Nuxie OS");
    }
}

internal sealed class BatteryTray
{
    private readonly TextBlock _label = Skin.Label("", 11);
    private readonly Border _fill = new() { Background = Skin.Text, Margin = new Thickness(1) };
    private readonly ContextMenu _menu = new();
    public readonly GlassButton Button;
    public bool Visible => Battery.Current().Present;

    public BatteryTray()
    {
        var shell = new Border
        {
            Width = 18, Height = 10, BorderBrush = Skin.Dim, BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 0, 2, 0),
            Child = new Grid { Children = { _fill } }
        };
        _fill.HorizontalAlignment = HorizontalAlignment.Left;
        var nub = new Border { Width = 2, Height = 4, Background = Skin.Dim, Margin = new Thickness(0, 0, 6, 0) };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(shell);
        row.Children.Add(nub);
        row.Children.Add(_label);
        Button = new GlassButton(row, Open) { Height = 30, VerticalAlignment = VerticalAlignment.Center };
    }

    public void Update()
    {
        var b = Battery.Current();
        _fill.Width = Math.Max(1, 15 * b.Percent / 100.0);
        _fill.Background = b.Charging ? new SolidColorBrush(Color.FromRgb(120, 220, 140)) : b.Percent <= 15 ? new SolidColorBrush(Color.FromRgb(230, 110, 90)) : Skin.Text;
        _label.Text = b.Charging ? $"{b.Percent}% ⚡" : $"{b.Percent}%";
    }

    private void Open()
    {
        var b = Battery.Current();
        _menu.Items.Clear();
        var time = b.Remaining is { } t ? $"Осталось: {(int)t.TotalHours} ч {t.Minutes} мин" : b.Charging ? "Идёт зарядка" : "Время работы неизвестно";
        _menu.Items.Add(new MenuItem { Header = $"Заряд: {b.Percent}%. {time}", IsEnabled = false });
        _menu.Items.Add(new Separator());
        var active = Battery.ActivePlan();
        foreach (var (name, guid) in Battery.Plans)
        {
            var item = DesktopWindow.Item(name, () => { Battery.SetPlan(guid); Open(); });
            if (name == active) item.FontWeight = FontWeights.Bold;
            _menu.Items.Add(item);
        }
        _menu.Items.Add(new Separator());
        _menu.Items.Add(DesktopWindow.Item("Параметры батареи Windows", () => Shell.Run("ms-settings:batterysaver")));
        _menu.PlacementTarget = Button;
        _menu.IsOpen = true;
    }
}
