using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;

namespace Tessa
{
    public class CalEvent
    {
        public DateTime Start, End;
        public bool AllDay;
        public string Title = "", Location = "";
        public string TimeText => AllDay ? "Tüm gün" : $"{Start:HH:mm} – {End:HH:mm}";
        public string Display => Title;
    }

    /// <summary>
    /// Google Takvim'in "iCal biçimindeki gizli adres"inden (.ics) etkinlikleri okur.
    /// Sadece okuma; OAuth gerektirmez. Samsung Takvim Google hesabıyla senkronsa oradaki etkinlikler de gelir.
    /// </summary>
    public class CalendarService
    {
        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        static string CacheFile(int i) => Path.Combine(Settings.Dir, $"cal_{i}.ics");

        List<RawEvent> _raw = new List<RawEvent>();
        public DateTime? LastSync;

        public void LoadCache(int count)
        {
            var all = new List<RawEvent>();
            for (int i = 0; i < count; i++)
                try { if (File.Exists(CacheFile(i))) all.AddRange(Ics.Parse(File.ReadAllText(CacheFile(i)))); } catch { }
            _raw = all;
        }

        public async Task<string> SyncAsync(List<string> urls)
        {
            urls = urls.Select(u => u.Trim()).Where(u => u.Length > 0).ToList();
            if (urls.Count == 0) { _raw = new List<RawEvent>(); return "Takvim bağlı değil"; }

            var all = new List<RawEvent>();
            int ok = 0;
            for (int i = 0; i < urls.Count; i++)
            {
                try
                {
                    var url = urls[i].StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)
                        ? "https://" + urls[i].Substring(9) : urls[i];
                    var text = await Http.GetStringAsync(url);
                    if (!text.Contains("BEGIN:VCALENDAR")) continue;
                    Directory.CreateDirectory(Settings.Dir);
                    File.WriteAllText(CacheFile(i), text);
                    all.AddRange(Ics.Parse(text));
                    ok++;
                }
                catch
                {
                    try { if (File.Exists(CacheFile(i))) all.AddRange(Ics.Parse(File.ReadAllText(CacheFile(i)))); } catch { }
                }
            }
            _raw = all;
            LastSync = DateTime.Now;
            return ok == urls.Count ? $"Senkron: {DateTime.Now:HH:mm}" : $"{ok}/{urls.Count} takvim alınabildi";
        }

        /// <summary>[from, to) aralığındaki tüm etkinlikler (tekrarlar açılmış halde).</summary>
        public List<CalEvent> Between(DateTime from, DateTime to)
        {
            var res = new List<CalEvent>();
            var overrides = new HashSet<string>(_raw.Where(r => r.RecurrenceId.HasValue)
                .Select(r => r.Uid + "|" + r.RecurrenceId.Value.ToString("yyyyMMddHHmm")));

            foreach (var r in _raw)
            {
                if (r.Cancelled) continue;
                var dur = r.End - r.Start;
                if (dur < TimeSpan.Zero) dur = TimeSpan.Zero;

                foreach (var st in Ics.Expand(r, from - dur, to))
                {
                    if (r.RecurrenceId == null && r.Rrule != null &&
                        overrides.Contains(r.Uid + "|" + st.ToString("yyyyMMddHHmm"))) continue;
                    if (r.ExDates.Contains(st)) continue;
                    var en = st + dur;
                    if (en <= from && !(dur == TimeSpan.Zero && st >= from)) continue;
                    if (st >= to) continue;
                    res.Add(new CalEvent { Start = st, End = en, AllDay = r.AllDay, Title = r.Summary, Location = r.Location });
                }
            }
            return res.OrderBy(e => e.AllDay ? 0 : 1).ThenBy(e => e.Start).ToList();
        }

        public List<CalEvent> On(DateTime day) => Between(day.Date, day.Date.AddDays(1));
    }

    public class RawEvent
    {
        public string Uid = "", Summary = "", Location = "", Rrule;
        public DateTime Start, End;
        public bool AllDay, Cancelled;
        public DateTime? RecurrenceId;
        public HashSet<DateTime> ExDates = new HashSet<DateTime>();
    }

    static class Ics
    {
        public static List<RawEvent> Parse(string text)
        {
            var list = new List<RawEvent>();
            // satır katlamayı aç (RFC 5545: boşluk/tab ile başlayan satır öncekinin devamı)
            var lines = new List<string>();
            foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
            {
                if ((raw.StartsWith(" ") || raw.StartsWith("\t")) && lines.Count > 0)
                    lines[^1] += raw.Substring(1);
                else lines.Add(raw);
            }

            RawEvent ev = null;
            bool hasEnd = false;
            TimeSpan? duration = null;
            int depth = 0; // VEVENT içindeki VALARM vb.

            foreach (var line in lines)
            {
                if (line == "BEGIN:VEVENT") { ev = new RawEvent(); hasEnd = false; duration = null; depth = 0; continue; }
                if (ev == null) continue;
                if (line.StartsWith("BEGIN:")) { depth++; continue; }
                if (line.StartsWith("END:") && line != "END:VEVENT") { depth--; continue; }
                if (line == "END:VEVENT")
                {
                    if (!hasEnd) ev.End = duration.HasValue ? ev.Start + duration.Value : (ev.AllDay ? ev.Start.AddDays(1) : ev.Start);
                    if (ev.Start != default) list.Add(ev);
                    ev = null;
                    continue;
                }
                if (depth > 0) continue;

                int colon = FindColon(line);
                if (colon < 0) continue;
                var left = line.Substring(0, colon);
                var value = line.Substring(colon + 1);
                var parts = left.Split(';');
                var name = parts[0].ToUpperInvariant();
                string tzid = null; bool isDate = false;
                foreach (var p in parts.Skip(1))
                {
                    var kv = p.Split('=', 2);
                    if (kv.Length != 2) continue;
                    if (kv[0].Equals("TZID", StringComparison.OrdinalIgnoreCase)) tzid = kv[1].Trim('"');
                    if (kv[0].Equals("VALUE", StringComparison.OrdinalIgnoreCase) && kv[1].Equals("DATE", StringComparison.OrdinalIgnoreCase)) isDate = true;
                }

                switch (name)
                {
                    case "UID": ev.Uid = value; break;
                    case "SUMMARY": ev.Summary = Unescape(value); break;
                    case "LOCATION": ev.Location = Unescape(value); break;
                    case "STATUS": ev.Cancelled = value.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase); break;
                    case "RRULE": ev.Rrule = value; break;
                    case "DTSTART":
                        ev.Start = ParseDate(value, tzid, isDate, out var allDay);
                        ev.AllDay = allDay;
                        break;
                    case "DTEND":
                        ev.End = ParseDate(value, tzid, isDate, out _);
                        hasEnd = true;
                        break;
                    case "DURATION": duration = ParseDuration(value); break;
                    case "RECURRENCE-ID": ev.RecurrenceId = ParseDate(value, tzid, isDate, out _); break;
                    case "EXDATE":
                        foreach (var v in value.Split(','))
                            try { ev.ExDates.Add(ParseDate(v, tzid, isDate, out _)); } catch { }
                        break;
                }
            }
            return list;
        }

        static int FindColon(string line)
        {
            bool q = false;
            for (int i = 0; i < line.Length; i++)
            {
                if (line[i] == '"') q = !q;
                else if (line[i] == ':' && !q) return i;
            }
            return -1;
        }

        static string Unescape(string s) =>
            s.Replace("\\n", " ").Replace("\\N", " ").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\");

        static DateTime ParseDate(string v, string tzid, bool isDate, out bool allDay)
        {
            v = v.Trim();
            allDay = isDate || v.Length == 8;
            if (allDay)
                return DateTime.ParseExact(v.Substring(0, 8), "yyyyMMdd", CultureInfo.InvariantCulture);

            bool utc = v.EndsWith("Z");
            var dt = DateTime.ParseExact(v.TrimEnd('Z').Substring(0, 15), "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);
            if (utc) return DateTime.SpecifyKind(dt, DateTimeKind.Utc).ToLocalTime();
            if (tzid != null)
            {
                var tz = FindTz(tzid);
                if (tz != null)
                {
                    try { return TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(dt, DateTimeKind.Unspecified), tz, TimeZoneInfo.Local); }
                    catch { }
                }
            }
            return dt;
        }

        static readonly Dictionary<string, TimeZoneInfo> TzCache = new Dictionary<string, TimeZoneInfo>();
        static TimeZoneInfo FindTz(string id)
        {
            if (TzCache.TryGetValue(id, out var c)) return c;
            TimeZoneInfo tz = null;
            try { tz = TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch
            {
                try { if (TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var w)) tz = TimeZoneInfo.FindSystemTimeZoneById(w); } catch { }
            }
            TzCache[id] = tz;
            return tz;
        }

        static TimeSpan? ParseDuration(string v)
        {
            // P1D, PT1H30M, P1W ...
            try
            {
                bool neg = v.StartsWith("-");
                v = v.TrimStart('+', '-').TrimStart('P');
                var t = TimeSpan.Zero; var num = "";
                bool inTime = false;
                foreach (var ch in v)
                {
                    if (char.IsDigit(ch)) { num += ch; continue; }
                    int n = num.Length > 0 ? int.Parse(num) : 0; num = "";
                    switch (ch)
                    {
                        case 'T': inTime = true; break;
                        case 'W': t += TimeSpan.FromDays(7 * n); break;
                        case 'D': t += TimeSpan.FromDays(n); break;
                        case 'H': t += TimeSpan.FromHours(n); break;
                        case 'M': if (inTime) t += TimeSpan.FromMinutes(n); break;
                        case 'S': t += TimeSpan.FromSeconds(n); break;
                    }
                }
                return neg ? -t : t;
            }
            catch { return null; }
        }

        static readonly Dictionary<string, DayOfWeek> Days = new Dictionary<string, DayOfWeek>
        {
            ["MO"] = DayOfWeek.Monday, ["TU"] = DayOfWeek.Tuesday, ["WE"] = DayOfWeek.Wednesday,
            ["TH"] = DayOfWeek.Thursday, ["FR"] = DayOfWeek.Friday, ["SA"] = DayOfWeek.Saturday, ["SU"] = DayOfWeek.Sunday,
        };

        /// <summary>Etkinliğin [from, to) aralığına düşebilecek başlangıç zamanları.</summary>
        public static IEnumerable<DateTime> Expand(RawEvent e, DateTime from, DateTime to)
        {
            if (string.IsNullOrEmpty(e.Rrule) || e.RecurrenceId.HasValue)
            {
                yield return e.Start;
                yield break;
            }

            var rule = e.Rrule.Split(';').Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
                .ToDictionary(p => p[0].ToUpperInvariant(), p => p[1]);
            var freq = rule.GetValueOrDefault("FREQ", "DAILY");
            int interval = int.TryParse(rule.GetValueOrDefault("INTERVAL", "1"), out var iv) && iv > 0 ? iv : 1;
            int? count = int.TryParse(rule.GetValueOrDefault("COUNT", ""), out var cnt) ? cnt : null;
            DateTime? until = null;
            if (rule.TryGetValue("UNTIL", out var u)) { try { until = ParseDate(u, null, false, out _); } catch { } }
            var byDay = rule.TryGetValue("BYDAY", out var bd) ? bd.Split(',') : Array.Empty<string>();
            int? byMonthDay = int.TryParse(rule.GetValueOrDefault("BYMONTHDAY", ""), out var bmd) ? bmd : null;

            int produced = 0;
            var tod = e.Start.TimeOfDay;

            for (int k = 0; k < 3000; k++)
            {
                var batch = new List<DateTime>();
                switch (freq)
                {
                    case "DAILY":
                        batch.Add(e.Start.AddDays((double)k * interval));
                        break;
                    case "WEEKLY":
                        if (byDay.Length == 0) batch.Add(e.Start.AddDays(7.0 * k * interval));
                        else
                        {
                            var weekStart = e.Start.Date.AddDays(-(((int)e.Start.DayOfWeek + 6) % 7)).AddDays(7.0 * k * interval);
                            foreach (var d in byDay)
                            {
                                var key = d.Length >= 2 ? d[^2..] : d;
                                if (!Days.TryGetValue(key, out var dow)) continue;
                                var day = weekStart.AddDays(((int)dow + 6) % 7) + tod;
                                if (day >= e.Start) batch.Add(day);
                            }
                            batch.Sort();
                        }
                        break;
                    case "MONTHLY":
                        {
                            var m = new DateTime(e.Start.Year, e.Start.Month, 1).AddMonths(k * interval);
                            if (byDay.Length > 0)
                            {
                                foreach (var d in byDay)
                                {
                                    var key = d[^2..];
                                    if (!Days.TryGetValue(key, out var dow)) continue;
                                    int.TryParse(d[..^2], out var nth);
                                    if (nth == 0) nth = 1;
                                    var x = NthWeekday(m, dow, nth);
                                    if (x.HasValue && x.Value + tod >= e.Start) batch.Add(x.Value + tod);
                                }
                            }
                            else
                            {
                                int dayNum = byMonthDay ?? e.Start.Day;
                                int dim = DateTime.DaysInMonth(m.Year, m.Month);
                                if (dayNum < 0) dayNum = dim + dayNum + 1;
                                if (dayNum >= 1 && dayNum <= dim) batch.Add(m.AddDays(dayNum - 1) + tod);
                            }
                            batch.Sort();
                        }
                        break;
                    case "YEARLY":
                        {
                            int y = e.Start.Year + k * interval;
                            if (e.Start.Month == 2 && e.Start.Day == 29 && !DateTime.IsLeapYear(y)) break;
                            batch.Add(new DateTime(y, e.Start.Month, e.Start.Day) + tod);
                        }
                        break;
                    default:
                        yield return e.Start;
                        yield break;
                }

                foreach (var t in batch)
                {
                    if (until.HasValue && t > until.Value) yield break;
                    if (count.HasValue && produced >= count.Value) yield break;
                    produced++;
                    if (t >= to) yield break;
                    if (t >= from) yield return t;
                }
                // tekrar dönemi sorgu aralığını çoktan geçtiyse dur
                if (batch.Count == 0 && freq != "YEARLY" && freq != "MONTHLY") continue;
            }
        }

        static DateTime? NthWeekday(DateTime monthStart, DayOfWeek dow, int nth)
        {
            int dim = DateTime.DaysInMonth(monthStart.Year, monthStart.Month);
            if (nth > 0)
            {
                var first = monthStart.AddDays(((int)dow - (int)monthStart.DayOfWeek + 7) % 7);
                var r = first.AddDays(7 * (nth - 1));
                return r.Month == monthStart.Month ? r : null;
            }
            var last = monthStart.AddDays(dim - 1);
            var l = last.AddDays(-(((int)last.DayOfWeek - (int)dow + 7) % 7));
            var res = l.AddDays(7 * (nth + 1));
            return res.Month == monthStart.Month ? res : null;
        }
    }
}
