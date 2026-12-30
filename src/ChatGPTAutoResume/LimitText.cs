using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace ChatGPTAutoResume
{
    /// <summary>使用量の上限を知らせる文章の判定と、回復時刻の読み取り。</summary>
    internal static class LimitText
    {
        private const RegexOptions IgnoreCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

        private static readonly Regex Limit = new Regex(
            @"^\W*you(?:['’]ve|\s+have)\s+(?:hit|reached)\s+(?:your|the)\b.{0,60}\blimit" +
            @"|^\W*you(?:['’]re|\s+are)\s+out\s+of\b.{0,40}\busage" +
            @"|\busage\s+limit\s+reached\b" +
            @"|^.{0,20}(?:利用|使用)(?:量の)?(?:上限|制限)に達したため[、,]?\s*(?:\d{1,2}:\d{2})?\s*(?:$|.{0,40}(?:利用|使用)できません)" +
            @"|(?:上限|制限)に(?:達し(?:ました|ています)|到達しました)(?=[\s。、．！!（(・]|$)" +
            @"|(?:使用量|利用量|使用枠|利用枠).{0,12}(?:使い切りました|なくなりました)(?=[\s。、．！!（(・]|$)",
            IgnoreCase);

        private static readonly Regex[] Relative =
        {
            new Regex(
                @"\bin\s+(?:(?<d>\d+)\s*d(?:ays?)?\b[\s,]*)?(?:(?<h>\d+)\s*h(?:ours?|rs?)?\b[\s,]*(?:and\s+)?)?(?:(?<m>\d+)\s*m(?:in(?:ute)?s?)?\b)?",
                IgnoreCase),
            new Regex(@"(?:(?<d>\d+)\s*日\s*)?(?:(?<h>\d+)\s*時間\s*)?(?:(?<m>\d+)\s*分\s*)?後", IgnoreCase),
        };

        private static readonly Regex Clock = new Regex(
            @"(?<ja>午前|午後)?\s*(?<!\d)(?<h>\d{1,2})(?::(?<m>\d{2})|時(?!間)(?:(?<m>\d{1,2})分)?|(?=\s*[ap]\.?m\b))(?:\s*(?<ap>[ap])\.?m\b)?",
            IgnoreCase);

        private static readonly string[] Months =
            { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };

        private static readonly Regex[] Dates = CreateDates();

        private static Regex[] CreateDates()
        {
            var month = "(?<mon>" + string.Join("|", Months) + @")[a-z]*\.?";
            return new[]
            {
                new Regex(@"\b" + month + @"\s+(?<day>\d{1,2})(?:st|nd|rd|th)?\b(?:,?\s+(?<y>\d{4})\b)?"),
                new Regex(@"\b(?<day>\d{1,2})(?:st|nd|rd|th)?\s+" + month + @"(?:,?\s+(?<y>\d{4})\b)?"),
                new Regex(@"(?:(?<y>\d{4})年\s*)?(?<mon>\d{1,2})月\s*(?<day>\d{1,2})日"),
                new Regex(@"\b(?<y>\d{4})[/-](?<mon>\d{1,2})[/-](?<day>\d{1,2})\b"),
            };
        }

        public static bool IsLimit(string text) => text.Length <= 300 && Limit.IsMatch(text);

        /// <summary>文中の回復時刻を返す。読み取れなければ null。</summary>
        public static DateTime? ParseReset(string text, DateTime now)
        {
            foreach (var regex in Relative)
            {
                foreach (Match match in regex.Matches(text))
                {
                    if (match.Groups["d"].Success || match.Groups["h"].Success || match.Groups["m"].Success)
                    {
                        return now.AddDays(Number(match, "d")).AddHours(Number(match, "h")).AddMinutes(Number(match, "m"));
                    }
                }
            }

            var date = Dates.Select(regex => regex.Match(text)).FirstOrDefault(match => match.Success);
            var clock = Clock.Match(text);
            if (!clock.Success)
            {
                // 「次回リセットは1月3日です」のように日付だけなら、その日が終わるまで待つ。
                return date == null ? null : FromDate(date, 0, 0, now)?.AddDays(1);
            }

            var hour = Number(clock, "h");
            var minute = Number(clock, "m");
            var ap = clock.Groups["ap"].Value.ToLowerInvariant();
            var ja = clock.Groups["ja"].Value;
            if ((ap == "p" || ja == "午後") && hour < 12)
            {
                hour += 12;
            }
            else if ((ap == "a" || ja == "午前") && hour == 12)
            {
                hour = 0;
            }

            if (hour > 23 || minute > 59)
            {
                return null;
            }

            if (date != null)
            {
                return FromDate(date, hour, minute, now);
            }

            var today = now.Date.AddHours(hour).AddMinutes(minute);
            if (Regex.IsMatch(text, "tomorrow|明日", IgnoreCase))
            {
                return today.AddDays(1);
            }

            // 時刻だけの表示は5時間枠とみなす。翌日にすると6時間を超えるなら、すでに過ぎた時刻として返す。
            return today < now && (today.AddDays(1) - now).TotalHours <= 6 ? today.AddDays(1) : today;
        }

        private static DateTime? FromDate(Match date, int hour, int minute, DateTime now)
        {
            var name = date.Groups["mon"].Value;
            var month = char.IsDigit(name[0]) ? Number(date, "mon") : Array.IndexOf(Months, name) + 1;
            var hasYear = date.Groups["y"].Success;
            var year = hasYear ? Number(date, "y") : now.Year;
            var day = Number(date, "day");
            if (year < 2000 || month < 1 || month > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
            {
                return null;
            }

            var result = new DateTime(year, month, day, hour, minute, 0);

            // 年の表記がない年またぎ（12月に「1月2日」と出る場合）
            return !hasYear && (now - result).TotalDays > 180 ? result.AddYears(1) : result;
        }

        private static int Number(Match match, string group) =>
            match.Groups[group].Success ? int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture) : 0;
    }
}
