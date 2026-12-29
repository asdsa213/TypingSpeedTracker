using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace TypingSpeedTracker
{
    public enum SpeedUnit
    {
        Kpm = 0, // 键/分钟 (Keystrokes Per Minute)
        Wpm = 1  // 词/分钟 (Words Per Minute, 按国际通用 5 键 = 1 词)
    }

    public class DayStat
    {
        public string Date { get; set; } // yyyy-MM-dd
        public long ValidKeystrokes { get; set; }
        public long Backspaces { get; set; }
        public long TotalRawKeystrokes { get; set; }
        public double ActiveSeconds { get; set; }
        public int BurstCount { get; set; }
        public double PeakKpm { get; set; }
        public long[] HourlyKeys { get; set; }
        public double[] HourlyActiveSeconds { get; set; }

        public DayStat()
        {
            Date = string.Empty;
            HourlyKeys = new long[24];
            HourlyActiveSeconds = new double[24];
        }

        public DayStat(string date)
            : this()
        {
            Date = date;
        }

        public double AverageKpm
        {
            get
            {
                if (ActiveSeconds <= 0.001 || ValidKeystrokes <= 0)
                {
                    return 0.0;
                }
                return ValidKeystrokes / (ActiveSeconds / 60.0);
            }
        }

        public double BackspaceRate
        {
            get
            {
                long total = ValidKeystrokes + Backspaces;
                if (total <= 0)
                {
                    return 0.0;
                }
                return (double)Backspaces / total;
            }
        }

        public double GetHourAverageKpm(int hour)
        {
            if (hour < 0 || hour >= 24)
            {
                return 0.0;
            }
            if (HourlyActiveSeconds == null || HourlyKeys == null)
            {
                return 0.0;
            }
            double sec = HourlyActiveSeconds[hour];
            long keys = HourlyKeys[hour];
            if (sec <= 0.001 || keys <= 0)
            {
                return 0.0;
            }
            return keys / (sec / 60.0);
        }

        public DayStat Clone()
        {
            DayStat copy = new DayStat(Date);
            copy.ValidKeystrokes = ValidKeystrokes;
            copy.Backspaces = Backspaces;
            copy.TotalRawKeystrokes = TotalRawKeystrokes;
            copy.ActiveSeconds = ActiveSeconds;
            copy.BurstCount = BurstCount;
            copy.PeakKpm = PeakKpm;
            if (HourlyKeys != null)
            {
                Array.Copy(HourlyKeys, copy.HourlyKeys, Math.Min(24, HourlyKeys.Length));
            }
            if (HourlyActiveSeconds != null)
            {
                Array.Copy(HourlyActiveSeconds, copy.HourlyActiveSeconds, Math.Min(24, HourlyActiveSeconds.Length));
            }
            return copy;
        }
    }

    public class BurstSummary
    {
        public DateTime EndTime { get; set; }
        public int ValidKeystrokes { get; set; }
        public int Backspaces { get; set; }
        public double ActiveSeconds { get; set; }
        public double AverageKpm { get; set; }
        public double PeakKpm { get; set; }
    }

    public class StatsDatabase
    {
        public int Version { get; set; }
        public SpeedUnit PreferredUnit { get; set; }
        public Dictionary<string, DayStat> Days { get; set; }

        public StatsDatabase()
        {
            Version = 1;
            PreferredUnit = SpeedUnit.Kpm;
            Days = new Dictionary<string, DayStat>(StringComparer.Ordinal);
        }

        public DayStat GetOrCreateDay(string dateKey)
        {
            DayStat stat;
            if (!Days.TryGetValue(dateKey, out stat))
            {
                stat = new DayStat(dateKey);
                Days[dateKey] = stat;
            }
            else
            {
                if (stat.HourlyKeys == null || stat.HourlyKeys.Length != 24)
                {
                    stat.HourlyKeys = new long[24];
                }
                if (stat.HourlyActiveSeconds == null || stat.HourlyActiveSeconds.Length != 24)
                {
                    stat.HourlyActiveSeconds = new double[24];
                }
            }
            return stat;
        }

        public List<DayStat> GetSortedDays()
        {
            return Days.Values
                .OrderBy(d => d.Date, StringComparer.Ordinal)
                .Select(d => d.Clone())
                .ToList();
        }
    }

    public static class SpeedFormatHelper
    {
        public static double ConvertSpeed(double kpm, SpeedUnit unit)
        {
            if (unit == SpeedUnit.Wpm)
            {
                return kpm / 5.0;
            }
            return kpm;
        }

        public static string GetUnitLabel(SpeedUnit unit)
        {
            return unit == SpeedUnit.Wpm ? "词/分" : "键/分";
        }

        public static string GetUnitShortCode(SpeedUnit unit)
        {
            return unit == SpeedUnit.Wpm ? "WPM" : "KPM";
        }

        public static string FormatSpeed(double kpm, SpeedUnit unit)
        {
            double val = ConvertSpeed(kpm, unit);
            if (val <= 0.05)
            {
                return "0";
            }
            return Math.Round(val, 1).ToString("0.#", CultureInfo.InvariantCulture);
        }

        public static string FormatDuration(double seconds)
        {
            if (seconds < 1.0)
            {
                return "0 秒";
            }
            int totalSec = (int)Math.Round(seconds);
            int hours = totalSec / 3600;
            int mins = (totalSec % 3600) / 60;
            int secs = totalSec % 60;
            if (hours > 0)
            {
                return mins > 0
                    ? string.Format("{0}小时{1}分", hours, mins)
                    : string.Format("{0}小时", hours);
            }
            if (mins > 0)
            {
                return secs > 0
                    ? string.Format("{0}分{1}秒", mins, secs)
                    : string.Format("{0}分钟", mins);
            }
            return string.Format("{0}秒", secs);
        }
    }

    public static class StatsStorage
    {
        public static string ResolveDataDirectory(string overrideDir)
        {
            if (!string.IsNullOrEmpty(overrideDir))
            {
                Directory.CreateDirectory(overrideDir);
                return overrideDir;
            }

            // 优先使用程序同级的 data 目录（便携，方便用户直接查看与备份）
            try
            {
                string exeDir = AppDomain.CurrentDomain.BaseDirectory;
                string portableDir = Path.Combine(exeDir, "data");
                Directory.CreateDirectory(portableDir);
                string probe = Path.Combine(portableDir, ".write_test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return portableDir;
            }
            catch
            {
                // 若程序在只读目录（例如 Program Files），回退到当前用户 LocalAppData
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string fallbackDir = Path.Combine(localAppData, "TypingSpeedTracker");
                Directory.CreateDirectory(fallbackDir);
                return fallbackDir;
            }
        }

        public static string GetDatabasePath(string dataDir)
        {
            return Path.Combine(dataDir, "typing_stats.json");
        }

        public static StatsDatabase Load(string filePath)
        {
            StatsDatabase db = TryLoadFile(filePath);
            if (db != null)
            {
                return db;
            }

            string bakPath = filePath + ".bak";
            if (File.Exists(bakPath))
            {
                db = TryLoadFile(bakPath);
                if (db != null)
                {
                    return db;
                }
            }

            return new StatsDatabase();
        }

        private static StatsDatabase TryLoadFile(string path)
        {
            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json))
                {
                    return null;
                }
                return ParseDatabaseJson(json);
            }
            catch
            {
                return null;
            }
        }

        public static void Save(string filePath, StatsDatabase db)
        {
            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = SerializeDatabaseJson(db);
            string tmpPath = filePath + ".tmp";
            string bakPath = filePath + ".bak";

            File.WriteAllText(tmpPath, json, new UTF8Encoding(false));

            if (File.Exists(filePath))
            {
                try
                {
                    File.Replace(tmpPath, filePath, bakPath, true);
                    return;
                }
                catch
                {
                    try
                    {
                        File.Copy(filePath, bakPath, true);
                    }
                    catch
                    {
                    }
                    File.Delete(filePath);
                }
            }

            File.Move(tmpPath, filePath);
        }

        public static void ExportCsv(string csvPath, IEnumerable<DayStat> days)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("日期,平均速度(键/分),最高速度(键/分),平均速度(词/分),最高速度(词/分),有效打字时长(秒),有效按键数,退格数,原始总按键数,有效打字段数,退格率(%)");

            foreach (DayStat d in days.OrderByDescending(x => x.Date, StringComparer.Ordinal))
            {
                sb.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "{0},{1:0.0},{2:0.0},{3:0.0},{4:0.0},{5:0.1},{6},{7},{8},{9},{10:0.1}",
                    d.Date,
                    d.AverageKpm,
                    d.PeakKpm,
                    d.AverageKpm / 5.0,
                    d.PeakKpm / 5.0,
                    d.ActiveSeconds,
                    d.ValidKeystrokes,
                    d.Backspaces,
                    d.TotalRawKeystrokes,
                    d.BurstCount,
                    d.BackspaceRate * 100.0);
                sb.AppendLine();
            }

            // 带 UTF-8 BOM，Excel 双击打开中文不会乱码
            File.WriteAllText(csvPath, sb.ToString(), new UTF8Encoding(true));
        }

        // 手写极简、可读、零依赖的 JSON 序列化与反序列化，确保输出整洁、方便用户审计
        public static string SerializeDatabaseJson(StatsDatabase db)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"version\": {0},\r\n", db.Version);
            sb.AppendFormat("  \"preferredUnit\": \"{0}\",\r\n", db.PreferredUnit == SpeedUnit.Wpm ? "WPM" : "KPM");
            sb.AppendLine("  \"days\": [");

            List<DayStat> ordered = db.Days.Values
                .OrderBy(d => d.Date, StringComparer.Ordinal)
                .ToList();

            for (int i = 0; i < ordered.Count; i++)
            {
                DayStat d = ordered[i];
                sb.AppendLine("    {");
                sb.AppendFormat("      \"date\": \"{0}\",\r\n", EscapeJson(d.Date));
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"validKeystrokes\": {0},\r\n", d.ValidKeystrokes);
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"backspaces\": {0},\r\n", d.Backspaces);
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"totalRawKeystrokes\": {0},\r\n", d.TotalRawKeystrokes);
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"activeSeconds\": {0:0.###},\r\n", d.ActiveSeconds);
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"burstCount\": {0},\r\n", d.BurstCount);
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"peakKpm\": {0:0.##},\r\n", d.PeakKpm);

                sb.Append("      \"hourlyKeys\": [");
                for (int h = 0; h < 24; h++)
                {
                    if (h > 0) sb.Append(", ");
                    long val = (d.HourlyKeys != null && h < d.HourlyKeys.Length) ? d.HourlyKeys[h] : 0;
                    sb.Append(val.ToString(CultureInfo.InvariantCulture));
                }
                sb.AppendLine("],");

                sb.Append("      \"hourlyActiveSeconds\": [");
                for (int h = 0; h < 24; h++)
                {
                    if (h > 0) sb.Append(", ");
                    double val = (d.HourlyActiveSeconds != null && h < d.HourlyActiveSeconds.Length) ? d.HourlyActiveSeconds[h] : 0.0;
                    sb.Append(val.ToString("0.###", CultureInfo.InvariantCulture));
                }
                sb.AppendLine("]");

                sb.Append(i < ordered.Count - 1 ? "    },\r\n" : "    }\r\n");
            }

            sb.AppendLine("  ]");
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        public static StatsDatabase ParseDatabaseJson(string json)
        {
            SimpleJsonParser parser = new SimpleJsonParser(json);
            object rootObj = parser.ParseValue();
            Dictionary<string, object> root = rootObj as Dictionary<string, object>;
            if (root == null)
            {
                throw new FormatException("Invalid JSON root");
            }

            StatsDatabase db = new StatsDatabase();
            db.Version = GetInt(root, "version", 1);

            string unitStr = GetString(root, "preferredUnit", "KPM");
            db.PreferredUnit = string.Equals(unitStr, "WPM", StringComparison.OrdinalIgnoreCase)
                ? SpeedUnit.Wpm
                : SpeedUnit.Kpm;

            object daysObj;
            if (root.TryGetValue("days", out daysObj))
            {
                List<object> daysList = daysObj as List<object>;
                if (daysList != null)
                {
                    foreach (object item in daysList)
                    {
                        Dictionary<string, object> dMap = item as Dictionary<string, object>;
                        if (dMap == null) continue;
                        string date = GetString(dMap, "date", string.Empty);
                        if (string.IsNullOrEmpty(date)) continue;

                        DayStat stat = new DayStat(date);
                        stat.ValidKeystrokes = GetLong(dMap, "validKeystrokes", 0);
                        stat.Backspaces = GetLong(dMap, "backspaces", 0);
                        stat.TotalRawKeystrokes = GetLong(dMap, "totalRawKeystrokes", 0);
                        stat.ActiveSeconds = GetDouble(dMap, "activeSeconds", 0.0);
                        stat.BurstCount = GetInt(dMap, "burstCount", 0);
                        stat.PeakKpm = GetDouble(dMap, "peakKpm", 0.0);

                        object hkObj;
                        if (dMap.TryGetValue("hourlyKeys", out hkObj))
                        {
                            List<object> arr = hkObj as List<object>;
                            if (arr != null)
                            {
                                for (int h = 0; h < Math.Min(24, arr.Count); h++)
                                {
                                    stat.HourlyKeys[h] = ToLong(arr[h], 0);
                                }
                            }
                        }

                        object hsObj;
                        if (dMap.TryGetValue("hourlyActiveSeconds", out hsObj))
                        {
                            List<object> arr = hsObj as List<object>;
                            if (arr != null)
                            {
                                for (int h = 0; h < Math.Min(24, arr.Count); h++)
                                {
                                    stat.HourlyActiveSeconds[h] = ToDouble(arr[h], 0.0);
                                }
                            }
                        }

                        db.Days[date] = stat;
                    }
                }
            }

            return db;
        }

        private static string GetString(Dictionary<string, object> map, string key, string fallback)
        {
            object v;
            if (map.TryGetValue(key, out v) && v != null)
            {
                return Convert.ToString(v, CultureInfo.InvariantCulture);
            }
            return fallback;
        }

        private static int GetInt(Dictionary<string, object> map, string key, int fallback)
        {
            object v;
            if (map.TryGetValue(key, out v) && v != null)
            {
                return (int)ToLong(v, fallback);
            }
            return fallback;
        }

        private static long GetLong(Dictionary<string, object> map, string key, long fallback)
        {
            object v;
            if (map.TryGetValue(key, out v) && v != null)
            {
                return ToLong(v, fallback);
            }
            return fallback;
        }

        private static double GetDouble(Dictionary<string, object> map, string key, double fallback)
        {
            object v;
            if (map.TryGetValue(key, out v) && v != null)
            {
                return ToDouble(v, fallback);
            }
            return fallback;
        }

        private static long ToLong(object v, long fallback)
        {
            if (v is long) return (long)v;
            if (v is int) return (int)v;
            if (v is double) return (long)Math.Round((double)v);
            long parsed;
            if (long.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out parsed))
            {
                return parsed;
            }
            return fallback;
        }

        private static double ToDouble(object v, double fallback)
        {
            if (v is double) return (double)v;
            if (v is long) return (long)v;
            if (v is int) return (int)v;
            double parsed;
            if (double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out parsed))
            {
                return parsed;
            }
            return fallback;
        }

        private class SimpleJsonParser
        {
            private readonly string _s;
            private int _pos;

            public SimpleJsonParser(string s)
            {
                _s = s;
                _pos = 0;
            }

            public object ParseValue()
            {
                SkipWhitespace();
                if (_pos >= _s.Length) return null;
                char c = _s[_pos];
                if (c == '{') return ParseObject();
                if (c == '[') return ParseArray();
                if (c == '"') return ParseString();
                if (c == 't' || c == 'f') return ParseBool();
                if (c == 'n') return ParseNull();
                return ParseNumber();
            }

            private Dictionary<string, object> ParseObject()
            {
                Dictionary<string, object> dict = new Dictionary<string, object>(StringComparer.Ordinal);
                _pos++; // '{'
                SkipWhitespace();
                if (_pos < _s.Length && _s[_pos] == '}')
                {
                    _pos++;
                    return dict;
                }

                while (_pos < _s.Length)
                {
                    SkipWhitespace();
                    string key = ParseString();
                    SkipWhitespace();
                    if (_pos < _s.Length && _s[_pos] == ':') _pos++;
                    object val = ParseValue();
                    dict[key] = val;
                    SkipWhitespace();
                    if (_pos < _s.Length && _s[_pos] == ',')
                    {
                        _pos++;
                        continue;
                    }
                    if (_pos < _s.Length && _s[_pos] == '}')
                    {
                        _pos++;
                        break;
                    }
                    throw new FormatException("Invalid JSON object");
                }
                return dict;
            }

            private List<object> ParseArray()
            {
                List<object> list = new List<object>();
                _pos++; // '['
                SkipWhitespace();
                if (_pos < _s.Length && _s[_pos] == ']')
                {
                    _pos++;
                    return list;
                }

                while (_pos < _s.Length)
                {
                    list.Add(ParseValue());
                    SkipWhitespace();
                    if (_pos < _s.Length && _s[_pos] == ',')
                    {
                        _pos++;
                        continue;
                    }
                    if (_pos < _s.Length && _s[_pos] == ']')
                    {
                        _pos++;
                        break;
                    }
                    throw new FormatException("Invalid JSON array");
                }
                return list;
            }

            private string ParseString()
            {
                if (_pos >= _s.Length || _s[_pos] != '"')
                {
                    throw new FormatException("Expected string");
                }
                _pos++;
                StringBuilder sb = new StringBuilder();
                while (_pos < _s.Length)
                {
                    char c = _s[_pos++];
                    if (c == '"') return sb.ToString();
                    if (c == '\\' && _pos < _s.Length)
                    {
                        char esc = _s[_pos++];
                        if (esc == '"' || esc == '\\' || esc == '/') sb.Append(esc);
                        else if (esc == 'b') sb.Append('\b');
                        else if (esc == 'f') sb.Append('\f');
                        else if (esc == 'n') sb.Append('\n');
                        else if (esc == 'r') sb.Append('\r');
                        else if (esc == 't') sb.Append('\t');
                        else if (esc == 'u' && _pos + 4 <= _s.Length)
                        {
                            string hex = _s.Substring(_pos, 4);
                            _pos += 4;
                            sb.Append((char)Convert.ToInt32(hex, 16));
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                throw new FormatException("Unterminated string");
            }

            private object ParseNumber()
            {
                int start = _pos;
                bool isFloat = false;
                if (_pos < _s.Length && _s[_pos] == '-') _pos++;
                while (_pos < _s.Length)
                {
                    char c = _s[_pos];
                    if (c >= '0' && c <= '9')
                    {
                        _pos++;
                    }
                    else if (c == '.' || c == 'e' || c == 'E' || c == '+' || c == '-')
                    {
                        isFloat = true;
                        _pos++;
                    }
                    else
                    {
                        break;
                    }
                }
                string token = _s.Substring(start, _pos - start);
                if (!isFloat)
                {
                    long lval;
                    if (long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out lval))
                    {
                        return lval;
                    }
                }
                return double.Parse(token, NumberStyles.Float, CultureInfo.InvariantCulture);
            }

            private object ParseBool()
            {
                if (_s.Substring(_pos).StartsWith("true", StringComparison.Ordinal))
                {
                    _pos += 4;
                    return true;
                }
                if (_s.Substring(_pos).StartsWith("false", StringComparison.Ordinal))
                {
                    _pos += 5;
                    return false;
                }
                throw new FormatException("Invalid boolean");
            }

            private object ParseNull()
            {
                if (_s.Substring(_pos).StartsWith("null", StringComparison.Ordinal))
                {
                    _pos += 4;
                    return null;
                }
                throw new FormatException("Invalid null");
            }

            private void SkipWhitespace()
            {
                while (_pos < _s.Length && char.IsWhiteSpace(_s[_pos]))
                {
                    _pos++;
                }
            }
        }
    }
}
