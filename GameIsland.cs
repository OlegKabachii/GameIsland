using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

class Island : Window
{
    class Game
    {
        public string Name, Id, Icon;
        public long Played, Minutes;
        public string Uri
        {
            get
            {
                return "steam://rungameid/" + Id;
            }
        }
    }

    enum SortMode { Recent, Name, Playtime, Custom }
    SortMode mode;
    readonly HashSet<string> pinned = new HashSet<string>();
    readonly List<string> order = new List<string>();
    List<Game> library = new List<Game>();
    readonly Forms.ToolStripMenuItem sortMenu = new Forms.ToolStripMenuItem("Сортування");
    static readonly string settings = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameIsland", "order.txt");

    static void ReadPlaytime(string steam, List<Game> games)
    {
        var users = Path.Combine(steam, "userdata");
        if (!Directory.Exists(users))
        {
            return;
        }
        try
        {
            var profiles = Directory.GetDirectories(users)
                .Where(p => Regex.IsMatch(Path.GetFileName(p), "^[0-9]+$"))
                .Select(p => Path.Combine(p, @"config\localconfig.vdf")).Where(File.Exists).ToArray();
            if (profiles.Length == 0)
            {
                return;
            }
            var profile = profiles[0];
            if (profiles.Length > 1)
            {
                var login = File.ReadAllText(Path.Combine(steam, @"config\loginusers.vdf"));
                var match = Regex.Match(login, "\"([0-9]+)\"\\s*\\{[^{}]*\"MostRecent\"\\s*\"1\"");
                ulong id;
                if (!ulong.TryParse(match.Groups[1].Value, out id))
                {
                    return;
                }
                profile = Path.Combine(users, ((uint)id).ToString(), @"config\localconfig.vdf");
            }
            var apps = games.ToDictionary(g => g.Id);
            var path = new List<string>();
            string key = null;
            foreach (var line in File.ReadLines(profile))
            {
                var text = line.Trim();
                if (text == "{")
                {
                    path.Add(key ?? "");
                    key = null;
                }
                else if (text == "}" && path.Count > 0)
                {
                    path.RemoveAt(path.Count - 1);
                }
                else if (text.StartsWith("\""))
                {
                    int end = text.IndexOf('"', 1);
                    if (end < 1)
                    {
                        continue;
                    }
                    key = text.Substring(1, end - 1);
                    Game game;
                    long minutes;
                    if (key == "Playtime" && path.Count >= 3 &&
                        path[path.Count - 3].Equals("Steam", StringComparison.OrdinalIgnoreCase) &&
                        path[path.Count - 2].Equals("apps", StringComparison.OrdinalIgnoreCase) &&
                        apps.TryGetValue(path[path.Count - 1], out game) &&
                        long.TryParse(text.Substring(end + 1).Trim().Trim('"'), out minutes))
                    {
                        game.Minutes = Math.Max(0, minutes);
                    }
                }
            }
        }
        catch (IOException)
        {
            // Steam may be rewriting the profile.
        }
        catch (UnauthorizedAccessException)
        {
            // Keep games available even when playtime cannot be read.
        }
    }

    void LoadOrder()
    {
        try
        {
            if (!File.Exists(settings))
            {
                return;
            }
            var lines = File.ReadAllLines(settings);
            if (lines.Length != 3 || !Enum.TryParse(lines[0], out mode) || !Enum.IsDefined(typeof(SortMode), mode))
            {
                mode = SortMode.Recent;
                return;
            }
            pinned.UnionWith(lines[1].Split(',').Where(id => Regex.IsMatch(id, "^[0-9]+$")));
            order.AddRange(lines[2].Split(',').Where(id => Regex.IsMatch(id, "^[0-9]+$")).Distinct());
        }
        catch (Exception)
        {
            tray.ShowBalloonTip(3000, Title, "Не вдалося прочитати порядок ігор.", Forms.ToolTipIcon.Warning);
        }
    }

    void SaveOrder()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settings));
            var temp = settings + ".tmp";
            File.WriteAllLines(temp, new[] { mode.ToString(), string.Join(",", pinned), string.Join(",", order) });
            if (File.Exists(settings))
            {
                File.Replace(temp, settings, null);
            }
            else
            {
                File.Move(temp, settings);
            }
        }
        catch (Exception)
        {
            tray.ShowBalloonTip(3000, Title, "Не вдалося зберегти порядок ігор.", Forms.ToolTipIcon.Warning);
        }
    }

    List<Game> Sorted()
    {
        var first = library.OrderByDescending(g => pinned.Contains(g.Id));
        switch (mode)
        {
            case SortMode.Custom:
                var ranks = order.Select((id, index) => new { id, index }).ToDictionary(x => x.id, x => x.index);
                first = first.ThenBy(g => ranks.ContainsKey(g.Id) ? ranks[g.Id] : int.MaxValue);
                break;
            case SortMode.Playtime:
                first = first.ThenByDescending(g => g.Minutes);
                break;
            case SortMode.Recent:
                first = first.ThenByDescending(g => g.Played);
                break;
        }
        return first.ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(g => g.Id).ToList();
    }

    void RenderOrder()
    {
        var games = Sorted();
        if (mode == SortMode.Custom)
        {
            var added = games.Select(g => g.Id).Except(order).ToArray();
            if (added.Length > 0)
            {
                order.AddRange(added);
                SaveOrder();
            }
        }
        for (int i = 0; i < sortMenu.DropDownItems.Count; i++)
        {
            ((Forms.ToolStripMenuItem)sortMenu.DropDownItems[i]).Checked = i == (int)mode;
        }
        double offset = scroll.HorizontalOffset;
        row.Children.Clear();
        foreach (var game in games)
        {
            AddGame(game);
        }
        if (opened)
        {
            Expand(true);
            scroll.ScrollToHorizontalOffset(offset);
        }
    }

    void SelectMode(SortMode value)
    {
        if (value == SortMode.Custom && order.Count == 0)
        {
            order.AddRange(Sorted().Select(g => g.Id));
        }
        mode = value;
        SaveOrder();
        RenderOrder();
    }

    void TogglePin(string id)
    {
        if (!pinned.Remove(id))
        {
            pinned.Add(id);
        }
        SaveOrder();
        RenderOrder();
    }

    void SetupSorting(Forms.ContextMenuStrip menu)
    {
        LoadOrder();
        string[] labels = { "Нещодавні", "За назвою (А–Я)", "За часом гри", "Власний порядок" };
        for (int i = 0; i < labels.Length; i++)
        {
            var value = (SortMode)i;
            var item = new Forms.ToolStripMenuItem(labels[i]) { Checked = mode == value };
            item.Click += delegate
            {
                SelectMode(value);
            };
            sortMenu.DropDownItems.Add(item);
        }
        menu.Items.Add(sortMenu);
        menu.Items.Add(new Forms.ToolStripSeparator());
    }

    Border held;
    Point press;
    int sourceIndex, dropIndex;
    bool moving, pinMenuOpen;

    void Reorder(int source, int dest)
    {
        var games = Sorted();
        var game = games[source];
        if (source == dest || pinned.Contains(game.Id) != pinned.Contains(games[dest].Id))
        {
            return;
        }
        games.RemoveAt(source);
        games.Insert(dest, game);
        var ids = games.Select(g => g.Id).ToList();
        ids.AddRange(order.Except(ids).ToArray());
        order.Clear();
        order.AddRange(ids);
        SelectMode(SortMode.Custom);
    }

    void Slide(Point point)
    {
        double delta = point.X - press.X;
        if (!moving && Math.Abs(delta) < SystemParameters.MinimumHorizontalDragDistance)
        {
            return;
        }
        moving = true;
        Panel.SetZIndex(held, 1);
        ToolTipService.SetIsEnabled(held, false);
        double width = held.Width;
        int count = library.Count(g => pinned.Contains(g.Id));
        int low = sourceIndex < count ? 0 : count;
        int high = sourceIndex < count ? count - 1 : row.Children.Count - 1;
        delta = Math.Max((low - sourceIndex) * width, Math.Min((high - sourceIndex) * width, delta));
        ((TranslateTransform)held.Child.RenderTransform).X = delta;
        int next = sourceIndex + (int)Math.Round(delta / width);
        if (next == dropIndex)
        {
            return;
        }
        dropIndex = next;
        for (int i = low; i <= high; i++)
        {
            if (i == sourceIndex)
            {
                continue;
            }
            var cell = (Border)row.Children[i];
            double offset = i > sourceIndex && i <= next ? -width : i < sourceIndex && i >= next ? width : 0;
            cell.Child.RenderTransform.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(offset, TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 145 : 0))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
        }
    }

    void EndPress(bool commit)
    {
        var cell = held;
        held = null;
        if (cell == null)
        {
            return;
        }
        cell.ReleaseMouseCapture();
        if (moving)
        {
            moving = false;
            if (commit && sourceIndex != dropIndex)
            {
                Reorder(sourceIndex, dropIndex);
            }
            else
            {
                RenderOrder();
            }
        }
    }

    void BindGame(Border cell, Border tile, Game game)
    {
        var group = new Grid { RenderTransform = new TranslateTransform() };
        var highlight = new Border
        {
            Background = Brushes.White, CornerRadius = new CornerRadius(4),
            Margin = new Thickness(2, 4, 2, 4), Opacity = 0, IsHitTestVisible = false
        };
        group.Children.Add(highlight);
        group.Children.Add(tile);
        Action<double> fade = opacity =>
        {
            highlight.BeginAnimation(OpacityProperty, new DoubleAnimation(opacity, TimeSpan.FromMilliseconds(100)));
        };
        cell.MouseEnter += delegate
        {
            fade(.09);
        };
        cell.MouseLeave += delegate
        {
            fade(0);
        };
        bool favorite = pinned.Contains(game.Id);
        if (favorite)
        {
            group.Children.Add(new TextBlock
            {
                Text = "★", FontSize = 11, Foreground = Brushes.Gold, IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0,2,3,0)
            });
        }
        cell.Child = group;
        if (mode == SortMode.Playtime && game.Minutes > 0)
        {
            cell.ToolTip = game.Name + " · " + game.Minutes / 60 + " год " + game.Minutes % 60 + " хв";
        }
        var menu = new ContextMenu();
        var pin = new MenuItem { Header = favorite ? "Відкріпити" : "Закріпити на початку" };
        pin.Click += delegate
        {
            TogglePin(game.Id);
        };
        menu.Items.Add(pin);
        menu.Opened += delegate
        {
            pinMenuOpen = true;
        };
        menu.Closed += delegate
        {
            pinMenuOpen = false;
        };
        cell.ContextMenu = menu;
        cell.MouseLeftButtonDown += (sender, e) =>
        {
            if (cell.CaptureMouse())
            {
                held = cell;
                press = e.GetPosition(row);
                sourceIndex = dropIndex = row.Children.IndexOf(cell);
                e.Handled = true;
            }
        };
        cell.MouseMove += (sender, e) =>
        {
            if (held == cell && e.LeftButton == MouseButtonState.Pressed)
            {
                Slide(e.GetPosition(row));
            }
        };
        cell.LostMouseCapture += delegate
        {
            if (held == cell)
            {
                EndPress(false);
            }
        };
    }

    static List<Game> Library()
    {
        var steam = SteamPath();
        var games = Installed(steam).GroupBy(g => g.Id).Select(g => g.First()).ToList();
        ReadPlaytime(steam, games);
        return games;
    }

    static string SteamPath()
    {
        var steam = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) + @"\Steam";
        try
        {
            steam = (string)Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", steam) ?? steam;
        }
        catch (System.Security.SecurityException)
        {
        }
        return steam;
    }

    static IEnumerable<Game> Installed(string steam)
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(steam) };
        var config = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
        if (File.Exists(config))
        {
            foreach (Match m in Regex.Matches(File.ReadAllText(config), "\"path\"\\s+\"([^\"]+)\""))
            {
                roots.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
            }
        }
        foreach (var root in roots)
        {
            var apps = Path.Combine(root, "steamapps");
            if (!Directory.Exists(apps))
            {
                continue;
            }
            foreach (var file in Directory.GetFiles(apps, "appmanifest_*.acf"))
            {
                var data = File.ReadAllText(file);
                Func<string,string> field = key =>
                {
                    return Regex.Match(data, "\"" + key + "\"\\s+\"([^\"]*)\"").Groups[1].Value;
                };
                var id = field("appid");
                var dir = field("installdir");
                int flags;
                if (!Regex.IsMatch(id, "^[0-9]+$") || id == "228980" || id == "365670" ||
                    !int.TryParse(field("StateFlags"), out flags) || (flags & 4) == 0 ||
                    dir.Length == 0 || !Directory.Exists(Path.Combine(apps, "common", dir)))
                {
                    continue;
                }
                var cache = Path.Combine(steam, @"appcache\librarycache", id);
                var icon = Directory.Exists(cache) ? Directory.GetFiles(cache, "*.jpg")
                    .FirstOrDefault(p => Regex.IsMatch(Path.GetFileName(p), @"^[a-fA-F0-9]{40}\.jpg$")) : null;
                long played;
                long.TryParse(field("LastPlayed"), out played);
                yield return new Game { Name = field("name"), Id = id, Icon = icon, Played = played };
            }
        }
    }

    readonly Border shell = new Border();
    readonly StackPanel row = new StackPanel { Orientation = Orientation.Horizontal };
    readonly TextBlock caption = new TextBlock { TextAlignment = TextAlignment.Center, FontSize = 14,
        Foreground = Brushes.WhiteSmoke, TextTrimming = TextTrimming.CharacterEllipsis,
        Margin = new Thickness(14,0,14,0) };
    readonly Forms.NotifyIcon tray = new Forms.NotifyIcon();
    string signature, summary;
    readonly ScrollViewer scroll = new ScrollViewer();
    bool opened;

    Rect button = Rect.Empty;

    Rect trayIcon = Rect.Empty;
    static readonly DependencyProperty RevealProperty = DependencyProperty.Register(
        "Reveal", typeof(double), typeof(Island), new PropertyMetadata(0.0, (sender, change) =>
        {
            ((Island)sender).DrawReveal((double)change.NewValue);
        }));



    void DrawReveal(double progress)
    {
        shell.Visibility = progress > 0 || opened ? Visibility.Visible : Visibility.Hidden;
        double edge = 1 - Math.Pow(1 - Math.Min(1, progress * 1.25), 2);
        double visible = Width * edge;
        shell.Clip = new RectangleGeometry(new Rect(Width - visible, 0, visible, Height));
        shell.Opacity = Math.Min(1, progress * 4);
        int count = row.Children.Count;
        for (int i = 0; i < count; i++)
        {
            var cell = (Border)row.Children[i];
            double rank = (count - i - 1) / (double)Math.Max(1, count - 1);
            double t = Math.Max(0, Math.Min(1, (progress - rank * .53) / .47));
            double ease = 1 - Math.Pow(1 - t, 3);
            cell.Opacity = ease;
            cell.IsHitTestVisible = opened && ease > .8;
            double shift = 8 * (1 - ease);
            ((MatrixTransform)cell.RenderTransform).Matrix = new Matrix(1, 0, 0, 1, shift, 0);
        }
    }

    void AnimateRow(bool show)
    {
        double current = (double)GetValue(RevealProperty);
        double target = show ? 1 : 0;
        BeginAnimation(RevealProperty, null);
        SetValue(RevealProperty, target);
        if (SystemParameters.ClientAreaAnimation && current != target)
        {
            var ms = (show ? 240 : 160) * Math.Abs(target - current);
            var animation = new DoubleAnimation(current, target, TimeSpan.FromMilliseconds(ms))
            {
                FillBehavior = FillBehavior.Stop
            };
            if (!show)
            {
                animation.Completed += delegate
                {
                    if (!opened)
                    {
                        Hide();
                    }
                };
            }
            BeginAnimation(RevealProperty, animation);
            DrawReveal(current);
        }
        else
        {
            DrawReveal(target);
            if (!show)
            {
                Hide();
            }
        }
    }

    void Expand(bool show)
    {
        opened = show;
        if (!show)
        {
            AnimateRow(false);
            return;
        }
        var scale = PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice;

        Height = button.Height / scale.M22;
        Top = button.Top / scale.M22;
        double x = button.Left / scale.M11;
        double space = x;
        const double slot = 44;
        foreach (FrameworkElement item in row.Children)
        {
            item.Width = slot;
        }
        double desired = row.Children.Count == 0 ? 240 : slot * row.Children.Count;
        double expanded = Math.Min(desired, Math.Max(slot, Math.Floor(space / slot) * slot));

        Width = expanded;
        Left = x - expanded;
        scroll.Width = expanded;
        scroll.ScrollToLeftEnd();
        if (!IsVisible)
        {
            Show();
        }
        AnimateRow(true);
        Topmost = false;
        Topmost = true;
    }
    void AddGame(Game game)
    {
        var tile = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(4),
            Background = Brushes.SlateGray, Cursor = Cursors.Hand };
        try
        {
            if (game.Icon != null)
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.UriSource = new Uri(Path.GetFullPath(game.Icon));
                image.EndInit();
                tile.Background = new ImageBrush(image);
            }
        }
        catch (Exception)
        {
            // Keep the title fallback for unreadable Steam thumbnails.
        }
        if (!(tile.Background is ImageBrush))
        {
            tile.Child = new TextBlock { Text = game.Name.FirstOrDefault().ToString(), Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }
        var cell = new Border
        {
            Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = game.Name,
            RenderTransformOrigin = new Point(.5,.5), RenderTransform = new MatrixTransform(),
            CornerRadius = new CornerRadius(5)
        };
        System.Windows.Automation.AutomationProperties.SetName(cell, game.Name);
        ToolTipService.SetInitialShowDelay(cell, 500);
        BindGame(cell, tile, game);
        cell.MouseLeftButtonUp += delegate
        {
            bool launchGame = false;
            if (held == cell && !moving)
            {
                var point = Mouse.GetPosition(cell);
                launchGame = new Rect(cell.RenderSize).Contains(point);
            }
            EndPress(true);
            if (!launchGame)
            {
                return;
            }
            try
            {
                Process.Start(new ProcessStartInfo(game.Uri) { UseShellExecute = true });
                Expand(false);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                tray.ShowBalloonTip(2500, Title, "Не вдалося відкрити Steam", Forms.ToolTipIcon.Error);
            }
        };
        row.Children.Add(cell);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr icon);

    readonly List<System.Drawing.Icon> frames = new List<System.Drawing.Icon>();
    readonly DispatcherTimer spinner = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
    System.Drawing.Icon original;
    int frame;
    bool refreshing;

    void Spin()
    {
        if (frames.Count == 0)
        {
            for (int i = 0; i < 12; i++)
            {
                using (var bmp = new System.Drawing.Bitmap(32,32))
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                using (var pen = new System.Drawing.Pen(System.Drawing.Color.White, 4))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.FillEllipse(System.Drawing.Brushes.Black, 0,0,32,32);
                    g.DrawArc(pen, 5,5,22,22,i * 30,250);
                    var handle = bmp.GetHicon();
                    using (var icon = System.Drawing.Icon.FromHandle(handle))
                    {
                        frames.Add((System.Drawing.Icon)icon.Clone());
                    }
                    DestroyIcon(handle);
                }
            }
        }
        var current = frames[frame++ % frames.Count];
        tray.Icon = current;
    }

    async void RefreshGames(bool manual = false)
    {
        if (refreshing)
        {
            return;
        }
        refreshing = true;
        try
        {
            if (manual)
            {
                Spin();
                spinner.Start();
            }
            var delay = System.Threading.Tasks.Task.Delay(manual ? 760 : 0);
            var games = await System.Threading.Tasks.Task.Run(() =>
            {
                return Library();
            });
            await delay;
            if (held != null || pinMenuOpen)
            {
                return;
            }
            var key = string.Join("|", games.Select(g => g.Id + g.Icon + g.Name + "|" + g.Played + "|" + g.Minutes));
            if (!manual && key == signature)
            {
                return;
            }
            signature = key;
            summary = games.Count == 0 ? "Ігор Steam не знайдено" : "Бібліотека Steam";
            caption.Text = summary;
            caption.Visibility = games.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            library = games;
            RenderOrder();
        }
        catch (Exception ex)
        {
            signature = null;
            caption.Visibility = Visibility.Visible;
            caption.Text = ex.Message;
            if (manual)
            {
                tray.ShowBalloonTip(2500, Title, ex.Message, Forms.ToolTipIcon.Error);
            }
        }
        finally
        {
            refreshing = false;
            if (manual)
            {
                spinner.Stop();
                tray.Icon = original;
            }
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern IntPtr FindWindow(string name, string title);

    void OpenLibrary()
    {
        var screen = Forms.Screen.PrimaryScreen;
        var area = screen.WorkingArea;
        var cursor = Forms.Cursor.Position;
        int height = Math.Max(32, screen.Bounds.Bottom - area.Bottom);
        button = new Rect(Math.Min(area.Right - 240, cursor.X), area.Bottom, 32, height);
        trayIcon = Rect.Empty;
        try
        {
            var bar = AutomationElement.FromHandle(FindWindow("Shell_TrayWnd", null));
            var edge = bar.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, "SystemTrayIcon"));
            var icon = bar.FindFirst(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.AutomationIdProperty, "NotifyItemIcon"),
                new PropertyCondition(AutomationElement.NameProperty, Title)));
            if (icon != null)
            {
                trayIcon = icon.Current.BoundingRectangle;
            }
            if (edge != null)
            {
                var rect = edge.Current.BoundingRectangle;
                if (!rect.IsEmpty && rect.Width > 0 && rect.Height > 0)
                {
                    button = rect;
                }
            }
        }
        catch (ElementNotAvailableException)
        {
            // Explorer may be rebuilding the tray.
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // Use the work area while Explorer is unavailable.
        }
        Expand(true);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern int GetWindowLong(IntPtr hwnd, int index);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    static readonly System.Threading.EventWaitHandle launch = new System.Threading.EventWaitHandle(
        false, System.Threading.EventResetMode.AutoReset, @"Local\GameIslandOpenLibrary");

    void Poll()
    {
        if (held != null || pinMenuOpen)
        {
            if (moving && held != null)
            {
                double x = Mouse.GetPosition(scroll).X;
                if (x < 12 || x > scroll.ActualWidth - 12)
                {
                    scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset + (x < 12 ? -12 : 12));
                    Slide(Mouse.GetPosition(row));
                }
            }
            return;
        }
        if (launch.WaitOne(0))
        {
            OpenLibrary();
            return;
        }
        if (opened && !IsMouseOver && Forms.Control.MouseButtons != Forms.MouseButtons.None)
        {
            var p = Forms.Cursor.Position;
            if (!trayIcon.Contains(p.X, p.Y))
            {
                Expand(false);
            }
        }
    }

    public Island()
    {
        Title = "Game Island";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = null;
        ResizeMode = ResizeMode.NoResize;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        Width = Math.Min(940, SystemParameters.PrimaryScreenWidth - 16);
        Height = 100;
        Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
        Top = SystemParameters.WorkArea.Bottom - Height;
        // Keep the spaces between icons interactive on the layered window.
        shell.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        shell.ClipToBounds = true;
        var grid = new Grid();
        scroll.Content = row;
        scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
        scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        scroll.HorizontalAlignment = HorizontalAlignment.Left;
        caption.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(scroll);
        grid.Children.Add(caption);
        grid.Children.Add(new Border
        {
            Width = 1, Height = 20,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromArgb(76, 255, 255, 255)),
            SnapsToDevicePixels = true,
            IsHitTestVisible = false
        });
        scroll.PreviewMouseWheel += (s,e) =>
        {
            scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - Math.Sign(e.Delta) * 88);
            e.Handled = true;
        };
        shell.Child = grid;
        Content = shell;
        shell.Visibility = Visibility.Hidden;
        SourceInitialized += delegate
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            const int extended = -20, toolWindow = 0x80;
            SetWindowLong(hwnd, extended, GetWindowLong(hwnd, extended) | toolWindow);
        };
        Loaded += delegate
        {
            if (!opened)
            {
                Hide();
            }
        };
        PreviewKeyDown += (sender, e) =>
        {
            if (e.Key == Key.Escape)
            {
                EndPress(false);
                Expand(false);
            }
        };
        var menu = new Forms.ContextMenuStrip();
        SetupSorting(menu);
        menu.Items.Add("Оновити ігри", null, delegate { RefreshGames(true); });
        menu.Items.Add("Вийти", null, delegate { Close(); });
        tray.ContextMenuStrip = menu;
        tray.Text = Title;
        original = System.Drawing.Icon.ExtractAssociatedIcon(Forms.Application.ExecutablePath);
        tray.Icon = original;
        spinner.Tick += delegate
        {
            Spin();
        };
        tray.MouseClick += (sender, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                if (opened)
                {
                    Expand(false);
                }
                else
                {
                    OpenLibrary();
                }
            }
        };
        tray.MouseDown += (sender, e) =>
        {
            if (opened && e.Button == Forms.MouseButtons.Right)
            {
                Expand(false);
            }
        };
        tray.Visible = true;
        Closed += delegate
        {
            spinner.Stop();
            tray.Dispose();
            original.Dispose();
            foreach (var icon in frames)
            {
                icon.Dispose();
            }
        };
        RefreshGames();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) };
        timer.Tick += delegate
        {
            if (!opened)
            {
                RefreshGames();
            }
        };
        timer.Start();
        var monitor = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        monitor.Tick += delegate { Poll(); };
        monitor.Start();
    }

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Contains("--check"))
        {
            foreach (var game in Library())
            {
                var image = new BitmapImage(new Uri(Path.GetFullPath(game.Icon)));
                Console.WriteLine("{0} {1} {2}px", game.Name, game.Uri, image.PixelWidth);
            }
            return;
        }
        bool first;
        using (var mutex = new System.Threading.Mutex(true, "Local\\GameIslandDesktop", out first))
        {
            if (first)
            {
                new Application().Run(new Island());
            }
            else
            {
                launch.Set();
            }
        }
    }
}
