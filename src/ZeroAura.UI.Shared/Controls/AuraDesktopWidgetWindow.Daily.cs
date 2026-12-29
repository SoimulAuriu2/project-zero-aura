using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using ZeroAura.Core.Models;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.UI.Shared.Controls;

/// <summary>To-do, World Clock, Countdown, Habits, Sun &amp; Moon and Breathe, and the rule that widgets do not cover each other.</summary>
public sealed partial class AuraDesktopWidgetWindow
{
    private bool TakesTyping => _kind is WidgetKind.QuickNotes or WidgetKind.Tasks;

    public static void SetPosition(AuraWidgetConfig cfg, WidgetKind kind, double x, double y)
    {
        switch (kind)
        {
            case WidgetKind.AnalogClock: cfg.AnalogClockX = x; cfg.AnalogClockY = y; break;
            case WidgetKind.DigitalClock: cfg.ClockX = x; cfg.ClockY = y; break;
            case WidgetKind.SystemStats: cfg.StatsX = x; cfg.StatsY = y; break;
            case WidgetKind.Calendar: cfg.CalendarX = x; cfg.CalendarY = y; break;
            case WidgetKind.Battery: cfg.BatteryX = x; cfg.BatteryY = y; break;
            case WidgetKind.FocusTimer: cfg.FocusTimerX = x; cfg.FocusTimerY = y; break;
            case WidgetKind.QuickNotes: cfg.NotesX = x; cfg.NotesY = y; break;
            case WidgetKind.MediaPlayer: cfg.MediaPlayerX = x; cfg.MediaPlayerY = y; break;
            case WidgetKind.Weather: cfg.WeatherX = x; cfg.WeatherY = y; break;
            case WidgetKind.Storage: cfg.StorageX = x; cfg.StorageY = y; break;
            case WidgetKind.Network: cfg.NetworkX = x; cfg.NetworkY = y; break;
            case WidgetKind.Progress: cfg.ProgressX = x; cfg.ProgressY = y; break;
            default: cfg.SetPlace(kind.ToString(), x, y); break;
        }
    }

    /// <summary>Moves widgets that lie on top of another one to the closest free place. Locked ones stay, and <paramref name="gives"/> says who makes room first.</summary>
    public static bool SeparateFaces(AuraWidgetConfig cfg, Func<WidgetKind, bool> gives) =>
        SeparateFaces(cfg, gives, ScreenAreas.GetAll().Select(a => a.Bounds).ToList());

    public static bool SeparateFaces(AuraWidgetConfig cfg, Func<WidgetKind, bool> gives, IReadOnlyList<Rect> screens)
    {
        bool moved = false;
        bool Locked(WidgetKind kind) => cfg.LockedWidgets?.Contains(kind.ToString()) == true;
        var placed = new List<Rect>();
        foreach (var (kind, saved) in ShownFaces(cfg).OrderBy(f => Locked(f.Kind) ? 0 : gives(f.Kind) ? 2 : 1).ToList())
        {
            // The window shows an off-screen widget on the nearest screen, so that is where it counts.
            Rect face = ScreenAreas.KeepVisible(saved, screens);
            Rect free = Locked(kind) ? face : FreePlace(face, placed, screens);
            placed.Add(free);
            if (free == face) continue;
            SetPosition(cfg, kind, Math.Round(free.X - FacePadLeft), Math.Round(free.Y - FacePadTop));
            moved = true;
        }
        return moved;
    }

    /// <summary>The same place when nothing is there, else the closest one that is free.</summary>
    public static Rect FreePlace(Rect want, IReadOnlyList<Rect> taken, IReadOnlyList<Rect> screens)
    {
        const double gap = 10, touch = 4, dock = 84;
        bool Covers(Rect a, Rect b, double slack) =>
            a.Left < b.Right - slack && b.Left < a.Right - slack && a.Top < b.Bottom - slack && b.Top < a.Bottom - slack;
        if (!taken.Any(t => Covers(want, t, touch))) return want;

        var middle = new Point(want.X + want.Width / 2, want.Y + want.Height / 2);
        Rect screen = screens.FirstOrDefault(s => s.Contains(middle));
        if (screen.Width <= 0) return want;
        // The bottom strip belongs to the dock or taskbar.
        double right = screen.Right - want.Width - gap, bottom = screen.Bottom - dock - want.Height;
        var xs = taken.SelectMany(t => new[] { t.Left - want.Width - gap, t.Right + gap }).Concat(new[] { want.X, screen.Left + gap, right });
        var ys = taken.SelectMany(t => new[] { t.Top - want.Height - gap, t.Bottom + gap }).Concat(new[] { want.Y, screen.Top + gap, bottom }).ToList();
        Rect best = want;
        double closest = double.MaxValue;
        foreach (double x in xs)
        {
            if (x < screen.Left || x > right) continue;
            foreach (double y in ys)
            {
                if (y < screen.Top || y > bottom) continue;
                double far = (x - want.X) * (x - want.X) + (y - want.Y) * (y - want.Y);
                var spot = new Rect(x, y, want.Width, want.Height);
                if (far >= closest || taken.Any(t => Covers(spot, t, 0.5))) continue;
                closest = far;
                best = spot;
            }
        }
        return best;
    }

    private void AddKindItems(ContextMenu menu)
    {
        MenuItem Add(string text, Action onClick)
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => onClick();
            menu.Items.Add(item);
            return item;
        }

        switch (_kind)
        {
            case WidgetKind.Tasks:
                Add("Clear finished tasks", () => { DailyData.Tasks.RemoveAll(t => t.Done); DailyData.SaveTasks(); });
                break;
            case WidgetKind.WorldClock:
                var cities = new MenuItem { Header = "Cities (up to three)" };
                foreach (var (city, _) in DailyMath.Cities)
                {
                    var item = new MenuItem { Header = city, StaysOpenOnClick = true };
                    item.Click += (_, _) =>
                    {
                        var chosen = WidgetFaceHost.ChosenCities().ToList();
                        if (!chosen.Remove(city)) chosen.Add(city);
                        if (chosen.Count == 0) return;
                        DailyData.Items.Cities = chosen.Skip(Math.Max(0, chosen.Count - 3)).ToList();
                        DailyData.SaveItems();
                        CheckCities();
                    };
                    cities.Items.Add(item);
                }
                void CheckCities()
                {
                    var chosen = WidgetFaceHost.ChosenCities();
                    foreach (MenuItem item in cities.Items) item.IsChecked = chosen.Contains((string)item.Header);
                }
                menu.Opened += (_, _) => CheckCities();
                menu.Items.Add(cities);
                break;
            case WidgetKind.Countdown:
                Add("Set event...", PromptEvent);
                Add("Count to New Year", () => { DailyData.Items.EventDate = null; DailyData.SaveItems(); });
                break;
            case WidgetKind.Habits:
                Add("Edit habits...", PromptHabits);
                break;
            case WidgetKind.SunMoon:
                Add("Set city...", PromptWeatherCity);
                break;
            default:
                return;
        }
        menu.Items.Add(new Separator());
    }

    private void PromptEvent()
    {
        var items = DailyData.Items;
        var name = new TextBox { Text = items.EventDate == null ? string.Empty : items.EventName, FontSize = 13, Padding = new Thickness(8, 5, 8, 5), MaxLength = 40 };
        var date = new DatePicker { SelectedDate = DailyMath.TryDay(items.EventDate, out DateTime day) ? day : DateTime.Today.AddDays(7), FontSize = 13, Foreground = Brushes.Black };
        if (!Ask("Countdown", ("What are you waiting for?", name), ("Date:", date)) || date.SelectedDate is not { } picked) return;
        items.EventName = name.Text is { } typed && typed.Trim().Length > 0 ? typed.Trim() : "My event";
        string key = DailyMath.Key(picked);
        if (key != items.EventDate) items.EventSet = DailyMath.Key(DateTime.Today);
        items.EventDate = key;
        DailyData.SaveItems();
    }

    private void PromptHabits()
    {
        var old = WidgetFaceHost.MyHabits();
        var box = new TextBox { Text = string.Join(Environment.NewLine, old.Select(h => h.Name)), FontSize = 13, Padding = new Thickness(8, 5, 8, 5), AcceptsReturn = true, Height = 92, VerticalContentAlignment = VerticalAlignment.Top };
        if (!Ask("Habits", ("One habit per line, up to four:", box))) return;
        // A habit that keeps its name keeps its ticks.
        DailyData.Items.Habits = box.Text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Distinct().Take(4)
            .Select(n => old.FirstOrDefault(h => h.Name == n) ?? new HabitItem { Name = n }).ToList();
        DailyData.SaveItems();
    }

    private sealed partial class WidgetFaceHost
    {
        private SolidColorBrush Ink(byte alpha) => FrozenBrush(Color.FromArgb(alpha, _inkPrimary.R, _inkPrimary.G, _inkPrimary.B));
        private SolidColorBrush Accent(byte alpha) => FrozenBrush(Color.FromArgb(alpha, _accentColor.R, _accentColor.G, _accentColor.B));

        private TextBlock Title(string text, double size = 13, FontWeight? weight = null)
        {
            var tb = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);
            _plainTitles.Add(tb);
            return tb;
        }

        private TextBlock Note(string text = "", double size = 11, HorizontalAlignment side = HorizontalAlignment.Left)
        {
            var tb = new TextBlock { Text = text, FontSize = size, HorizontalAlignment = side, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);
            _plainNotes.Add(tb);
            return tb;
        }

        /// <summary>Rows are made again on every change, so they take their colors right away.</summary>
        private TextBlock RowText(string text, double size, bool strong) => new()
        {
            Text = text, FontSize = size, FontFamily = new FontFamily(_fontFamily), Foreground = FrozenBrush(strong ? _inkPrimary : _inkSecondary),
            FontWeight = strong ? FontWeights.Medium : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
        };

        /// <summary>Makes something clickable without starting a drag of the widget.</summary>
        private static T Tap<T>(T element, Action onClick) where T : FrameworkElement
        {
            element.Tag = "InteractiveWidgetControl";
            element.Cursor = Cursors.Hand;
            element.MouseLeftButtonUp += (_, e) => { e.Handled = true; onClick(); };
            return element;
        }

        private static readonly Geometry TickMark = Geometry.Parse("M 1,4.5 L 3.8,7.2 L 8.6,1.6");

        private Border Tick(double size, bool on, bool faint, double round) => new()
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(round), SnapsToDevicePixels = false,
            Background = on ? FrozenBrush(_accentColor) : Ink(faint ? (byte)22 : (byte)10),
            BorderThickness = new Thickness(on ? 0 : 1.3), BorderBrush = Ink(faint ? (byte)40 : (byte)120),
            Child = !on ? null : new System.Windows.Shapes.Path
            {
                Data = TickMark, Stroke = _isDark ? DarkBtnInkBrush : Brushes.White, StrokeThickness = 1.7, Width = size * 0.56, Height = size * 0.46, Stretch = Stretch.Uniform,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };

        private void FollowDailyData()
        {
            if (_interactive) DailyData.Changed += OnDailyChanged;
        }

        private void OnDailyChanged()
        {
            _habitDay = default;
            TickUpdate();
        }

        // ---- To-do

        private StackPanel? _taskRows;
        private TextBlock? _taskCount;

        private FrameworkElement BuildTasks()
        {
            _cardBorder = MakeGlassCard(274, 222, 22, new Thickness(16, 14, 16, 12));
            var layout = new DockPanel();
            _taskCount = Note(side: HorizontalAlignment.Right);
            var header = new Grid { Margin = new Thickness(2, 0, 2, 6), Children = { Title("To-do"), _taskCount } };
            DockPanel.SetDock(header, Dock.Top);
            layout.Children.Add(header);

            var hint = Note("Add a task", 12);
            hint.IsHitTestVisible = false;
            hint.Margin = new Thickness(3, 0, 0, 0);
            var box = new TextBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = 12, MaxLength = 200, VerticalContentAlignment = VerticalAlignment.Center, Cursor = Cursors.IBeam };
            box.TextChanged += (_, _) => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
            box.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter || string.IsNullOrWhiteSpace(box.Text)) return;
                e.Handled = true;
                DailyData.Tasks.Add(new StartTaskItem { Text = box.Text.Trim() });
                box.Text = string.Empty;
                DailyData.SaveTasks();
                (_taskRows?.Parent as ScrollViewer)?.ScrollToEnd();
            };
            var add = new Border { Height = 30, CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 0, 7, 0), Margin = new Thickness(0, 6, 0, 0), Child = new Grid { Children = { hint, box } } };
            _recolor.Add(() => { add.Background = Ink(20); box.Foreground = FrozenBrush(_inkPrimary); box.CaretBrush = FrozenBrush(_accentColor); });
            DockPanel.SetDock(add, Dock.Bottom);
            layout.Children.Add(add);

            _taskRows = new StackPanel();
            layout.Children.Add(new ScrollViewer { Content = _taskRows, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false });
            _cardBorder.Child = layout;
            FollowDailyData();
            return _cardBorder;
        }

        private void ShowTasks()
        {
            if (_taskRows == null || _taskCount == null) return;
            var tasks = _interactive ? DailyData.Tasks : new List<StartTaskItem>
            {
                new() { Text = "Water the plants", Done = true }, new() { Text = "Send the invoice" }, new() { Text = "Book train tickets" }, new() { Text = "Call the studio" }
            };
            int open = tasks.Count(t => !t.Done);
            _taskCount.Text = tasks.Count == 0 ? string.Empty : open == 0 ? "All done" : $"{open} left";
            _taskRows.Children.Clear();
            if (tasks.Count == 0) _taskRows.Children.Add(new Border { Padding = new Thickness(2, 8, 2, 0), Child = RowText("Nothing to do. Enjoy it.", 12, false) });
            foreach (var task in tasks)
            {
                var text = RowText(task.Text, 12.5, !task.Done);
                text.Margin = new Thickness(26, 0, 22, 0);
                text.ToolTip = task.Text.Length > 32 ? task.Text : null;
                if (task.Done) text.TextDecorations = TextDecorations.Strikethrough;
                var tick = Tick(16, task.Done, false, 8);
                tick.HorizontalAlignment = HorizontalAlignment.Left;
                tick.Margin = new Thickness(2, 0, 0, 0);
                var remove = Tap(new Border { Width = 20, Background = HitFill, HorizontalAlignment = HorizontalAlignment.Right, Visibility = Visibility.Hidden, ToolTip = "Remove", Child = new TextBlock { Text = "×", FontSize = 15, Foreground = FrozenBrush(_inkSecondary), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } },
                    () => { DailyData.Tasks.Remove(task); DailyData.SaveTasks(); });
                var row = Tap(new Grid { Height = 27, Background = HitFill, Children = { tick, text, remove } }, () => { task.Done = !task.Done; DailyData.SaveTasks(); });
                row.MouseEnter += (_, _) => remove.Visibility = Visibility.Visible;
                row.MouseLeave += (_, _) => remove.Visibility = Visibility.Hidden;
                _taskRows.Children.Add(row);
            }
        }

        // ---- World clock

        private readonly List<(FrameworkElement Row, Border Sky, TextBlock City, TextBlock Note, TextBlock Time)> _cityRows = new();

        public static IReadOnlyList<string> ChosenCities()
        {
            var saved = DailyData.Items.Cities?.Where(c => DailyMath.Cities.Any(k => k.City == c)).Take(3).ToList();
            return saved is { Count: > 0 } ? saved : new[] { "New York", "London", "Tokyo" };
        }

        private FrameworkElement BuildWorldClock()
        {
            _cardBorder = MakeGlassCard(250, 158, 22, new Thickness(18, 12, 18, 12));
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            for (int i = 0; i < 3; i++)
            {
                var sky = new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(4.5), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
                var city = Title(string.Empty, 13);
                var note = Note(size: 10.5);
                var time = Title(string.Empty, 22, FontWeights.Normal);
                time.HorizontalAlignment = HorizontalAlignment.Right;
                var row = new Grid { Height = 43, Children = { sky, new StackPanel { Margin = new Thickness(20, 0, 70, 0), VerticalAlignment = VerticalAlignment.Center, Children = { city, note } }, time } };
                _cityRows.Add((row, sky, city, note, time));
                stack.Children.Add(row);
            }
            _cardBorder.Child = stack;
            FollowDailyData();
            return _cardBorder;
        }

        private void ShowCities(DateTime now)
        {
            var chosen = _interactive ? ChosenCities() : new[] { "New York", "London", "Tokyo" };
            DateTime utc = _interactive ? now.ToUniversalTime() : new DateTime(2026, 9, 12, 13, 10, 0, DateTimeKind.Utc);
            for (int i = 0; i < _cityRows.Count; i++)
            {
                var (row, sky, city, note, time) = _cityRows[i];
                row.Visibility = i < chosen.Count ? Visibility.Visible : Visibility.Collapsed;
                if (i >= chosen.Count) continue;
                try
                {
                    var there = TimeZoneInfo.FindSystemTimeZoneById(DailyMath.Cities.First(c => c.City == chosen[i]).Zone);
                    var (clock, words, isDay) = DailyMath.DescribeCity(utc, there, _interactive ? TimeZoneInfo.Local : TimeZoneInfo.Utc);
                    city.Text = chosen[i];
                    note.Text = words;
                    time.Text = clock;
                    Color c = StandOut(isDay ? Color.FromRgb(0xF2, 0xB8, 0x4B) : Color.FromRgb(0x7C, 0x8C, 0xD6), 2.0);
                    if ((sky.Background as SolidColorBrush)?.Color != c) sky.Background = FrozenBrush(c);
                }
                catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { city.Text = chosen[i]; time.Text = "--:--"; }
            }
        }

        // ---- Countdown

        private TextBlock? _countName, _countNumber, _countUnit, _countDate;
        private System.Windows.Shapes.Path? _countRing;

        private FrameworkElement BuildCountdown()
        {
            _cardBorder = MakeGlassCard(226, 122, 22, new Thickness(18, 13, 16, 13));
            _countName = Title(string.Empty);
            _countNumber = Title(string.Empty, 38, FontWeights.Light);
            _countNumber.Margin = new Thickness(-1, -2, 0, -4);
            _countUnit = Note(size: 11.5);
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 62, 0), Children = { _countName, _countNumber, _countUnit } };
            var track = new Ellipse { StrokeThickness = 5, Width = 56, Height = 56 };
            _countRing = new System.Windows.Shapes.Path { StrokeThickness = 5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            _countDate = Note(size: 10.5, side: HorizontalAlignment.Center);
            _countDate.TextAlignment = TextAlignment.Center;
            _recolor.Add(() => { track.Stroke = Ink(38); _countRing.Stroke = FrozenBrush(_accentColor); });
            var ring = new Grid { Width = 56, Height = 56, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Children = { track, _countRing, _countDate } };
            _cardBorder.Child = new Grid { Children = { left, ring } };
            FollowDailyData();
            return _cardBorder;
        }

        private void ShowCountdown(DateTime now)
        {
            if (_countName == null || _countNumber == null || _countUnit == null || _countDate == null || _countRing == null) return;
            var items = _interactive ? DailyData.Items : new DailyItems { EventName = "Summer trip", EventSet = "2026-05-01", EventDate = "2026-07-04" };
            if (!_interactive) now = new DateTime(2026, 6, 10);
            var (name, number, unit, share) = DailyMath.DescribeCountdown(now, items.EventName, items.EventDate, items.EventSet);
            if (!DailyMath.TryDay(items.EventDate, out DateTime day)) day = new DateTime(now.Year + 1, 1, 1);
            _countName.Text = name;
            _countNumber.Text = number;
            _countNumber.FontSize = number.Length > 4 ? 28 : 38;
            _countUnit.Text = unit;
            _countDate.Text = day.ToString("MMM") + "\n" + day.Day;
            _countRing.Data = share <= 0.01 ? null : BuildArcGeometry(28, 28, 25.5, 0, 360 * share);
        }

        // ---- Habits

        private StackPanel? _habitRows;
        private DateTime _habitDay;

        public static List<HabitItem> MyHabits() => DailyData.Items.Habits ?? new List<HabitItem> { new() { Name = "Drink water" }, new() { Name = "Move" }, new() { Name = "Read" } };

        private FrameworkElement BuildHabits()
        {
            _cardBorder = MakeGlassCard(286, 176, 22, new Thickness(18, 14, 14, 12));
            _habitRows = new StackPanel();
            _cardBorder.Child = _habitRows;
            _recolor.Add(() => _habitDay = default);
            FollowDailyData();
            return _cardBorder;
        }

        private void ShowHabits(DateTime now)
        {
            if (_habitRows == null || _habitDay == now.Date) return;
            _habitDay = now.Date;
            var habits = _interactive ? MyHabits() : new List<HabitItem> { Demo("Drink water", 0, 1, 2, 3, 4, 5), Demo("Move", 0, 1, 3, 4), Demo("Read", 1, 2, 3, 6) };
            HabitItem Demo(string name, params int[] ago) => new() { Name = name, Days = ago.Select(a => DailyMath.Key(now.AddDays(-a))).ToList() };

            _habitRows.Children.Clear();
            Grid Row(FrameworkElement first, Func<int, FrameworkElement> cell, FrameworkElement last, double height)
            {
                var row = new Grid { Height = height };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.Children.Add(first);
                for (int i = 0; i < 8; i++)
                {
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(i < 7 ? 19.5 : 26) });
                    var item = i < 7 ? cell(i) : last;
                    Grid.SetColumn(item, i + 1);
                    row.Children.Add(item);
                }
                return row;
            }
            TextBlock Centered(string text, bool strong)
            {
                var tb = RowText(text, 10.5, strong);
                tb.HorizontalAlignment = HorizontalAlignment.Center;
                return tb;
            }

            var title = RowText("Habits", 13, true);
            title.FontWeight = FontWeights.SemiBold;
            _habitRows.Children.Add(Row(title, i => { var d = now.Date.AddDays(i - 6); return Centered(d.ToString("ddd").Substring(0, 1).ToUpper(CultureInfo.CurrentCulture), i == 6); }, Centered(string.Empty, false), 26));
            if (habits.Count == 0) _habitRows.Children.Add(RowText("Right-click to add a habit.", 12, false));
            foreach (var habit in habits)
            {
                var days = habit.Days ??= new List<string>();
                var name = RowText(habit.Name, 12.5, true);
                name.Margin = new Thickness(0, 0, 6, 0);
                name.ToolTip = habit.Name.Length > 14 ? habit.Name : null;
                int streak = DailyMath.Streak(days, now.Date);
                var count = Centered(streak > 0 ? streak.ToString(CultureInfo.CurrentCulture) : string.Empty, true);
                count.ToolTip = "Days in a row";
                _habitRows.Children.Add(Row(name, i =>
                {
                    DateTime d = now.Date.AddDays(i - 6);
                    string key = DailyMath.Key(d);
                    var cell = new Grid { Background = HitFill, ToolTip = d.ToString("dddd"), Children = { Tick(14.5, days.Contains(key), i < 6, 5) } };
                    return Tap(cell, () =>
                    {
                        if (!days.Remove(key)) days.Add(key);
                        DailyData.Items.Habits = habits;
                        DailyData.SaveItems();
                    });
                }, count, habits.Count > 3 ? 28 : 33));
            }
        }

        // ---- Sun and moon

        private TextBlock? _sunRise, _sunSet, _sunLength, _sunCity, _moonName;
        private System.Windows.Shapes.Path? _sunTrack, _sunDone, _moonLit;
        private Ellipse? _sunDot;
        private (double Lat, double Lon, string City)? _sunPlace;
        private DateTime _sunPlaceNext = DateTime.MinValue;

        private const double SunWidth = 150, SunHeight = 66;
        private static readonly Color SunColor = Color.FromRgb(0xF2, 0xB8, 0x4B);

        private FrameworkElement BuildSunMoon()
        {
            _cardBorder = MakeGlassCard(286, 160, 22, new Thickness(18, 13, 18, 13));
            _sunCity = Title("Sun & moon");
            _sunCity.MaxWidth = 150;
            _sunCity.HorizontalAlignment = HorizontalAlignment.Left;
            _sunLength = Note(side: HorizontalAlignment.Right);
            _sunTrack = new System.Windows.Shapes.Path { StrokeThickness = 2.5, StrokeDashArray = new DoubleCollection { 0.1, 2.4 }, StrokeDashCap = PenLineCap.Round };
            _sunDone = new System.Windows.Shapes.Path { StrokeThickness = 2.5, StrokeStartLineCap = PenLineCap.Round };
            _sunDot = new Ellipse { Width = 15, Height = 15 };
            var sky = new Canvas { Width = SunWidth, Height = SunHeight + 8, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 16), Children = { _sunTrack, _sunDone, _sunDot } };
            _sunRise = Note(size: 11);
            _sunSet = Note(size: 11, side: HorizontalAlignment.Right);
            var times = new Grid { Width = SunWidth, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Children = { _sunRise, _sunSet } };

            var moonDark = new Ellipse { Width = 46, Height = 46 };
            _moonLit = new System.Windows.Shapes.Path();
            _moonName = Note(size: 10.5, side: HorizontalAlignment.Center);
            _moonName.TextAlignment = TextAlignment.Center;
            _moonName.TextWrapping = TextWrapping.Wrap;
            var moon = new StackPanel { Width = 78, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Children = { new Grid { Width = 46, Height = 46, Margin = new Thickness(0, 0, 0, 6), Children = { moonDark, _moonLit } }, _moonName } };
            _moonName.Height = 30;
            _recolor.Add(() =>
            {
                _sunTrack.Stroke = Ink(110);
                _sunDone.Stroke = _sunDot.Fill = FrozenBrush(StandOut(SunColor, 2.0));
                moonDark.Fill = _isDark ? Ink(34) : FrozenBrush(Color.FromRgb(0x5B, 0x67, 0x86));
                _moonLit.Fill = FrozenBrush(_isDark ? Color.FromRgb(0xEE, 0xEC, 0xE2) : Color.FromRgb(0xFF, 0xFD, 0xF4));
            });
            _cardBorder.Child = new Grid { Children = { new Grid { VerticalAlignment = VerticalAlignment.Top, Children = { _sunCity, _sunLength } }, sky, times, moon } };
            return _cardBorder;
        }

        private void FindSunPlace()
        {
            // The place comes from the weather service's own saved answer, so this rarely goes online.
            if (!_interactive || _sunPlace != null || DateTime.UtcNow < _sunPlaceNext) return;
            _sunPlaceNext = DateTime.UtcNow.AddMinutes(5);
            string asked = _weatherCity;
            WeatherWidgetService.GetWeatherAsync(asked).ContinueWith(t => Root.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (asked != _weatherCity || t.Status != System.Threading.Tasks.TaskStatus.RanToCompletion || t.Result is not { Latitude: double lat, Longitude: double lon } found) return;
                _sunPlace = (lat, lon, found.City);
                TickUpdate();
            })));
        }

        // shortcut: times are in this computer's time zone, convert them when people set a city in another one.
        private void ShowSunMoon(DateTime now)
        {
            if (_sunRise == null || _sunSet == null || _sunLength == null || _sunCity == null || _moonName == null || _sunTrack == null || _sunDone == null || _sunDot == null || _moonLit == null) return;
            FindSunPlace();
            if (!_interactive) now = new DateTime(2026, 9, 21, 15, 20, 0, DateTimeKind.Local);
            var place = _interactive ? _sunPlace : (59.91, 10.75, "Oslo");

            double phase = DailyMath.MoonPhase(now.ToUniversalTime());
            _moonName.Text = DailyMath.MoonName(phase);
            _moonLit.Data = MoonShape(phase, 23, mirrored: place?.Item1 < 0);

            _sunTrack.Data ??= SunPath(1.0);
            bool alwaysUp = false;
            var times = place is { } p ? DailyMath.SunTimes(now, p.Item1, p.Item2, out alwaysUp) : null;
            _sunCity.Text = place?.Item3 ?? "Sun & moon";
            double share = -1;
            if (times is { } sun)
            {
                DateTime rise = _interactive ? sun.Rise.ToLocalTime() : sun.Rise.AddHours(2), set = _interactive ? sun.Set.ToLocalTime() : sun.Set.AddHours(2);
                TimeSpan length = set - rise;
                _sunRise.Text = "↑ " + rise.ToString("HH:mm", CultureInfo.InvariantCulture);
                _sunSet.Text = "↓ " + set.ToString("HH:mm", CultureInfo.InvariantCulture);
                _sunLength.Text = $"{(int)length.TotalHours} h {length.Minutes} min of light";
                share = (now - rise).TotalMinutes / length.TotalMinutes;
            }
            else
            {
                _sunRise.Text = place == null ? "Looking for your city" : alwaysUp ? "Sun is up all day" : "No sun today";
                _sunSet.Text = _sunLength.Text = string.Empty;
            }
            bool up = share >= 0 && share <= 1;
            _sunDot.Visibility = _sunDone.Visibility = up ? Visibility.Visible : Visibility.Collapsed;
            if (!up) return;
            share = Math.Round(share, 2);
            _sunDone.Data = SunPath(share);
            Point at = SunPoint(share);
            Canvas.SetLeft(_sunDot, at.X - 7.5);
            Canvas.SetTop(_sunDot, at.Y - 7.5);
        }

        private static Point SunPoint(double share) => new(SunWidth / 2 - Math.Cos(Math.PI * share) * (SunWidth / 2 - 8), 8 + SunHeight - Math.Sin(Math.PI * share) * (SunHeight - 4));

        private static Geometry SunPath(double share)
        {
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(SunPoint(0), false, false);
                int steps = Math.Max(1, (int)Math.Round(48 * share));
                for (int i = 1; i <= steps; i++) ctx.LineTo(SunPoint(share * i / steps), true, true);
            }
            geo.Freeze();
            return geo;
        }

        /// <summary>The lit part: half the disc's edge, closed by the shadow line, which is half an ellipse.</summary>
        private static Geometry MoonShape(double phase, double r, bool mirrored)
        {
            double cos = Math.Cos(2 * Math.PI * phase);
            bool rightLit = phase < 0.5 != mirrored;
            var edge = rightLit ? SweepDirection.Clockwise : SweepDirection.Counterclockwise;
            var other = rightLit ? SweepDirection.Counterclockwise : SweepDirection.Clockwise;
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(new Point(r, 0), true, true);
                ctx.ArcTo(new Point(r, 2 * r), new Size(r, r), 0, false, edge, true, false);
                ctx.ArcTo(new Point(r, 0), new Size(Math.Max(0.01, Math.Abs(cos) * r), r), 0, false, cos > 0 ? other : edge, true, false);
            }
            geo.Freeze();
            return geo;
        }

        // ---- Breathe

        private const double BreathSmall = 0.62;
        private bool _breathing;
        private DateTime _breathStart;
        private int _breathPhase = -1;
        private readonly ScaleTransform _breathScale = new(BreathSmall, BreathSmall);
        private TextBlock? _breathWord, _breathCount;

        private FrameworkElement BuildBreathe()
        {
            _cardBorder = MakeGlassCard(190, 190, 22, new Thickness(0));
            var halo = new Ellipse { Width = 150, Height = 150 };
            var ring = new Ellipse { Width = 122, Height = 122, StrokeThickness = 1.5 };
            _recolor.Add(() =>
            {
                halo.Fill = Accent(40);
                ring.Stroke = Accent(170);
                var glow = new RadialGradientBrush(Color.FromArgb(_isDark ? (byte)70 : (byte)25, _accentColor.R, _accentColor.G, _accentColor.B), Color.FromArgb(_isDark ? (byte)150 : (byte)80, _accentColor.R, _accentColor.G, _accentColor.B));
                glow.Freeze();
                ring.Fill = glow;
            });
            var bubble = new Grid { RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = _breathScale, Children = { halo, ring } };
            _breathWord = Title("Breathe", 14);
            _breathCount = Title("1 minute", 11.5, FontWeights.Medium);
            _breathCount.HorizontalAlignment = HorizontalAlignment.Center;
            _breathWord.HorizontalAlignment = HorizontalAlignment.Center;
            var words = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Children = { _breathWord, _breathCount } };
            var button = Tap(new Grid { Width = 150, Height = 150, Background = HitFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Children = { bubble, words } },
                () => { if (_breathing) StopBreathing("Breathe"); else StartBreathing(); });
            // Beside the card, not in it: the card's shadow would be drawn again for every frame.
            return new Grid { Children = { _cardBorder, button } };
        }

        private void StartBreathing()
        {
            _breathing = true;
            _breathStart = DateTime.UtcNow;
            _breathPhase = -1;
            StepBreathing();
            NeedsTicksChanged?.Invoke();
        }

        private void StopBreathing(string word)
        {
            if (!_breathing || _breathWord == null || _breathCount == null) return;
            _breathing = false;
            _breathWord.Text = word;
            _breathCount.Text = "1 minute";
            MoveBreath(BreathSmall, 0.6);
            NeedsTicksChanged?.Invoke();
        }

        private void StepBreathing()
        {
            if (!_breathing || _breathWord == null || _breathCount == null) return;
            if (DailyMath.BreathAt((int)Math.Round((DateTime.UtcNow - _breathStart).TotalSeconds)) is not { } step) { StopBreathing("Well done"); return; }
            _breathCount.Text = step.Left.ToString(CultureInfo.CurrentCulture);
            if (step.Phase == _breathPhase) return;
            _breathPhase = step.Phase;
            _breathWord.Text = step.Phase switch { 0 => "Breathe in", 1 => "Hold", _ => "Breathe out" };
            if (step.Phase != 1) MoveBreath(step.Phase == 0 ? 1.0 : BreathSmall, step.Left);
        }

        private void MoveBreath(double to, double seconds)
        {
            // With reduced motion the words and the count lead alone.
            if (AuraMotion.ShouldReduceMotion) return;
            var move = new DoubleAnimation(to, TimeSpan.FromSeconds(seconds)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            Timeline.SetDesiredFrameRate(move, 30);
            _breathScale.BeginAnimation(ScaleTransform.ScaleXProperty, move);
            _breathScale.BeginAnimation(ScaleTransform.ScaleYProperty, move);
        }
    }
}
