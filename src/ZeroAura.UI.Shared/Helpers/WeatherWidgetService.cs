using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace ZeroAura.UI.Shared.Helpers;

[DataContract]
public sealed class WeatherSnapshot
{
    [DataMember(Name = "city")]
    public string City { get; set; } = string.Empty;

    [DataMember(Name = "tempC")]
    public double TemperatureC { get; set; }

    [DataMember(Name = "windKmh")]
    public double WindKmh { get; set; }

    [DataMember(Name = "weatherCode")]
    public int WeatherCode { get; set; }

    [DataMember(Name = "isDay")]
    public bool IsDay { get; set; } = true;

    [DataMember(Name = "fetchedUtc")]
    public string FetchedUtc { get; set; } = string.Empty;

    [DataMember(Name = "queryCity")]
    public string QueryCity { get; set; } = string.Empty;

    [DataMember(Name = "lat", EmitDefaultValue = false)]
    public double? Latitude { get; set; }

    [DataMember(Name = "lon", EmitDefaultValue = false)]
    public double? Longitude { get; set; }
}

/// <summary>
/// Lightweight Open-Meteo weather client with zero API key, 15-minute local JSON cache,
/// and automatic approximate city lookup via ipwho.is when no custom city is configured.
/// </summary>
public static class WeatherWidgetService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    // Shorter than the widget's 20-minute timer, or every second refresh would still find a fresh cache.
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(15);

    public static (string Label, string IconKind) DescribeWmoCode(int code, bool isDay)
    {
        return code switch
        {
            0 => (isDay ? "Clear sky" : "Clear night", isDay ? "Clear" : "ClearNight"),
            1 => (isDay ? "Mainly clear" : "Mostly clear", isDay ? "Clear" : "ClearNight"),
            2 => ("Partly cloudy", "PartlyCloudy"),
            3 => ("Overcast", "Cloudy"),
            45 or 48 => ("Fog", "Fog"),
            51 or 53 or 55 or 56 or 57 => ("Drizzle", "Rain"),
            61 or 63 or 65 or 66 or 67 or 80 or 81 or 82 => ("Rain", "Rain"),
            71 or 73 or 75 or 77 or 85 or 86 => ("Snow", "Snow"),
            95 or 96 or 99 => ("Thunderstorm", "Storm"),
            _ => ("Fair", isDay ? "PartlyCloudy" : "ClearNight")
        };
    }

    public static async Task<WeatherSnapshot?> GetWeatherAsync(string? cityOverride, bool forceRefresh = false)
    {
        string normalizedQuery = (cityOverride ?? string.Empty).Trim();
        var cached = LoadCache();
        if (!forceRefresh && cached != null &&
            string.Equals(cached.QueryCity ?? string.Empty, normalizedQuery, StringComparison.OrdinalIgnoreCase) &&
            DateTime.TryParse(cached.FetchedUtc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out DateTime dt) &&
            DateTime.UtcNow - dt < CacheDuration)
        {
            return cached;
        }

        try
        {
            double lat;
            double lon;
            string cityName;

            if (!string.IsNullOrEmpty(normalizedQuery))
            {
                string geoUrl = "https://geocoding-api.open-meteo.com/v1/search?name=" + Uri.EscapeDataString(normalizedQuery) + "&count=1";
                string geoJson = await Http.GetStringAsync(geoUrl).ConfigureAwait(false);
                if (TryExtractDouble(geoJson, "\"latitude\"", out double gLat) &&
                    TryExtractDouble(geoJson, "\"longitude\"", out double gLon))
                {
                    lat = gLat;
                    lon = gLon;
                    cityName = TryExtractString(geoJson, "\"name\"") ?? normalizedQuery;
                }
                else
                {
                    return cached;
                }
            }
            else
            {
                string ipJson = string.Empty;
                try { ipJson = await Http.GetStringAsync("https://ipwho.is/").ConfigureAwait(false); }
                catch { }
                if (TryExtractDouble(ipJson, "\"latitude\"", out double iLat) &&
                    TryExtractDouble(ipJson, "\"longitude\"", out double iLon))
                {
                    lat = iLat;
                    lon = iLon;
                    cityName = TryExtractString(ipJson, "\"city\"") ?? "My location";
                }
                else if (cached is { QueryCity: "", Latitude: double lastLat, Longitude: double lastLon })
                {
                    lat = lastLat;
                    lon = lastLon;
                    cityName = cached.City;
                }
                else
                {
                    return cached;
                }
            }

            string url = string.Format(
                CultureInfo.InvariantCulture,
                "https://api.open-meteo.com/v1/forecast?latitude={0:F4}&longitude={1:F4}&current=temperature_2m,weather_code,wind_speed_10m,is_day",
                lat,
                lon);
            string json = await Http.GetStringAsync(url).ConfigureAwait(false);

            int currentIdx = json.IndexOf("\"current\"", StringComparison.OrdinalIgnoreCase);
            string currentSlice = currentIdx >= 0 ? json.Substring(currentIdx) : json;
            if (!TryExtractDouble(currentSlice, "\"temperature_2m\"", out double tempC)) return cached;

            TryExtractDouble(currentSlice, "\"wind_speed_10m\"", out double wind);
            TryExtractDouble(currentSlice, "\"weather_code\"", out double wmo);
            TryExtractDouble(currentSlice, "\"is_day\"", out double isDayNum);

            var snap = new WeatherSnapshot
            {
                City = cityName,
                TemperatureC = tempC,
                WindKmh = wind,
                WeatherCode = (int)Math.Round(wmo),
                IsDay = isDayNum >= 0.5,
                FetchedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                QueryCity = normalizedQuery,
                Latitude = lat,
                Longitude = lon
            };
            SaveCache(snap);
            return snap;
        }
        catch
        {
            return cached;
        }
    }

    private static bool TryExtractDouble(string json, string key, out double value)
    {
        value = 0;
        var m = Regex.Match(json, Regex.Escape(key) + @"\s*:\s*(-?\d+(?:\.\d+)?)", RegexOptions.CultureInvariant);
        return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static string? TryExtractString(string json, string key)
    {
        var m = Regex.Match(json, Regex.Escape(key) + @"\s*:\s*""([^""]+)""", RegexOptions.CultureInvariant);
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }

    private static string GetCachePath()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZeroAura", "weather-cache.json");
    }

    private static WeatherSnapshot? LoadCache()
    {
        try
        {
            string p = GetCachePath();
            if (!File.Exists(p)) return null;
            using var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read);
            var ser = new DataContractJsonSerializer(typeof(WeatherSnapshot));
            return ser.ReadObject(fs) as WeatherSnapshot;
        }
        catch { return null; }
    }

    private static void SaveCache(WeatherSnapshot snap)
    {
        try
        {
            string p = GetCachePath();
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            using var ms = new MemoryStream();
            var ser = new DataContractJsonSerializer(typeof(WeatherSnapshot));
            ser.WriteObject(ms, snap);
            File.WriteAllText(p, Encoding.UTF8.GetString(ms.ToArray()), new UTF8Encoding(false));
        }
        catch { }
    }
}
