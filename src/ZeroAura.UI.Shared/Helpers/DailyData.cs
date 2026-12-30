using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using ZeroAura.Core.Serialization;

namespace ZeroAura.UI.Shared.Helpers;

[DataContract]
internal sealed class StartTaskItem
{
    [DataMember(Name = "text")]
    public string Text { get; set; } = string.Empty;

    [DataMember(Name = "done")]
    public bool Done { get; set; }
}

[DataContract]
public sealed class HabitItem
{
    [DataMember(Name = "name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Ticked days as yyyy-MM-dd.</summary>
    [DataMember(Name = "days")]
    public List<string>? Days { get; set; }
}

[DataContract]
public sealed class DailyItems
{
    [DataMember(Name = "habits", EmitDefaultValue = false)]
    public List<HabitItem>? Habits { get; set; }

    [DataMember(Name = "cities", EmitDefaultValue = false)]
    public List<string>? Cities { get; set; }

    [DataMember(Name = "eventName", EmitDefaultValue = false)]
    public string? EventName { get; set; }

    [DataMember(Name = "eventDate", EmitDefaultValue = false)]
    public string? EventDate { get; set; }

    [DataMember(Name = "eventSet", EmitDefaultValue = false)]
    public string? EventSet { get; set; }
}

/// <summary>
/// What the user keeps in the to-do, habit, countdown and city widgets. It has its own files, so it never travels
/// with a shared preset. UI thread only.
/// </summary>
internal static class DailyData
{
    public static event Action? Changed;

    private static List<StartTaskItem>? _tasks;
    private static DailyItems? _items;

    /// <summary>One list for the To-do widget and the Start menu.</summary>
    public static List<StartTaskItem> Tasks => _tasks ??= (Load<List<StartTaskItem>>("start-tasks.json") ?? new()).Where(t => t?.Text != null).ToList();
    public static DailyItems Items => _items ??= Load<DailyItems>("daily.json") ?? new DailyItems();

    public static void SaveTasks() => Save("start-tasks.json", Tasks);
    public static void SaveItems() => Save("daily.json", Items);

    private static string PathOf(string file) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZeroAura", file);

    private static T? Load<T>(string file) where T : class
    {
        string path = PathOf(file);
        try { return File.Exists(path) ? AuraJson.Deserialize<T>(File.ReadAllText(path)) : null; }
        catch
        {
            // The next save would replace a file that could not be read, so keep a copy.
            try { File.Copy(path, path + ".unreadable", overwrite: true); } catch { }
            return null;
        }
    }

    private static void Save<T>(string file, T value) where T : class
    {
        try { AtomicFile.WriteAllText(PathOf(file), AuraJson.Serialize(value)); }
        catch (Exception ex) // HandledErrorLog writes it to the log
        {
            System.Windows.MessageBox.Show($"Your change could not be saved, so it will be gone after ZERO AURA restarts.\n\n{ex.Message}", "ZERO AURA",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
        }
        Changed?.Invoke();
    }
}

/// <summary>The dates, times and sky behind the daily widgets. No clock or files in here, so it can be tested.</summary>
public static class DailyMath
{
    public static readonly IReadOnlyList<(string City, string Zone)> Cities = new[]
    {
        ("Los Angeles", "Pacific Standard Time"), ("Denver", "Mountain Standard Time"), ("Chicago", "Central Standard Time"),
        ("New York", "Eastern Standard Time"), ("São Paulo", "E. South America Standard Time"), ("London", "GMT Standard Time"),
        ("Paris", "Romance Standard Time"), ("Berlin", "W. Europe Standard Time"), ("Bucharest", "GTB Standard Time"),
        ("Cairo", "Egypt Standard Time"), ("Johannesburg", "South Africa Standard Time"), ("Istanbul", "Turkey Standard Time"),
        ("Moscow", "Russian Standard Time"), ("Dubai", "Arabian Standard Time"), ("Mumbai", "India Standard Time"),
        ("Bangkok", "SE Asia Standard Time"), ("Singapore", "Singapore Standard Time"), ("Shanghai", "China Standard Time"),
        ("Tokyo", "Tokyo Standard Time"), ("Seoul", "Korea Standard Time"), ("Sydney", "AUS Eastern Standard Time"),
        ("Auckland", "New Zealand Standard Time")
    };

    public static string Key(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static bool TryDay(string? key, out DateTime day) =>
        DateTime.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day);

    public static (string Time, string Note, bool IsDay) DescribeCity(DateTime utc, TimeZoneInfo there, TimeZoneInfo here)
    {
        DateTime far = TimeZoneInfo.ConvertTimeFromUtc(utc, there), near = TimeZoneInfo.ConvertTimeFromUtc(utc, here);
        double hours = (far - near).TotalHours;
        string note = hours == 0 ? "Same time" : (hours > 0 ? "+" : "−") + Math.Abs(hours).ToString("0.##", CultureInfo.CurrentCulture) + " h";
        if (far.Date > near.Date) note += ", tomorrow";
        else if (far.Date < near.Date) note += ", yesterday";
        return (far.ToString("HH:mm", CultureInfo.InvariantCulture), note, far.Hour >= 7 && far.Hour < 19);
    }

    /// <summary>Without an own event it counts to the next New Year.</summary>
    public static (string Name, string Number, string Unit, double Share) DescribeCountdown(DateTime today, string? name, string? eventDay, string? setDay)
    {
        today = today.Date;
        DateTime start;
        if (!TryDay(eventDay, out DateTime day))
        {
            start = new DateTime(today.Year, 1, 1);
            day = start.AddYears(1);
            name = "New Year " + day.Year;
        }
        else if (!TryDay(setDay, out start)) start = today;
        int left = (int)(day - today).TotalDays;
        double share = left <= 0 ? 1.0 : (day - start).TotalDays <= 0 ? 0.0 : Math.Max(0.0, Math.Min(1.0, (today - start).TotalDays / (day - start).TotalDays));
        string unit = left == 0 ? string.Empty : (Math.Abs(left) == 1 ? "day" : "days") + (left > 0 ? " to go" : " ago");
        return (name ?? string.Empty, left == 0 ? "Today" : Math.Abs(left).ToString(CultureInfo.CurrentCulture), unit, share);
    }

    /// <summary>Days in a row. Today only counts once it is ticked, and does not break the row before that.</summary>
    public static int Streak(ICollection<string> days, DateTime today)
    {
        DateTime day = days.Contains(Key(today)) ? today : today.AddDays(-1);
        int count = 0;
        while (days.Contains(Key(day))) { count++; day = day.AddDays(-1); }
        return count;
    }

    /// <summary>Sunrise and sunset in UTC, within a couple of minutes. Null when the sun stays up or down all day.</summary>
    public static (DateTime Rise, DateTime Set)? SunTimes(DateTime day, double latitude, double longitude, out bool alwaysUp)
    {
        alwaysUp = false;
        double Rad(double degrees) => degrees * Math.PI / 180.0;
        double noon = (day.Date - new DateTime(2000, 1, 1)).TotalDays - longitude / 360.0;
        double anomaly = Rad((357.5291 + 0.98560028 * noon) % 360);
        double center = 1.9148 * Math.Sin(anomaly) + 0.02 * Math.Sin(2 * anomaly) + 0.0003 * Math.Sin(3 * anomaly);
        double sun = Rad((anomaly * 180 / Math.PI + center + 282.9372) % 360);
        double transit = noon + 0.0053 * Math.Sin(anomaly) - 0.0069 * Math.Sin(2 * sun);
        double tilt = Math.Asin(Math.Sin(sun) * Math.Sin(Rad(23.4397)));
        double cos = (Math.Sin(Rad(-0.833)) - Math.Sin(Rad(latitude)) * Math.Sin(tilt)) / (Math.Cos(Rad(latitude)) * Math.Cos(tilt));
        if (double.IsNaN(cos) || Math.Abs(cos) > 1) { alwaysUp = cos < -1; return null; }
        double half = Math.Acos(cos) / (2 * Math.PI);
        var epoch = new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        return (epoch.AddDays(transit - half), epoch.AddDays(transit + half));
    }

    /// <summary>0 is new moon, 0.5 is full moon.</summary>
    public static double MoonPhase(DateTime utc)
    {
        double turns = (utc - new DateTime(2000, 1, 6, 18, 14, 0, DateTimeKind.Utc)).TotalDays / 29.530588853;
        return turns - Math.Floor(turns);
    }

    public static string MoonName(double phase) => ((int)Math.Round(phase * 8) % 8) switch
    {
        0 => "New moon", 1 => "Waxing crescent", 2 => "First quarter", 3 => "Waxing gibbous",
        4 => "Full moon", 5 => "Waning gibbous", 6 => "Last quarter", _ => "Waning crescent"
    };

    public const int BreathRounds = 4;

    /// <summary>In for 4 seconds, hold for 4, out for 6. Null when the minute is over.</summary>
    public static (int Phase, int Left)? BreathAt(int second)
    {
        if (second < 0 || second >= BreathRounds * 14) return null;
        int at = second % 14;
        return at < 4 ? (0, 4 - at) : at < 8 ? (1, 8 - at) : (2, 14 - at);
    }
}
