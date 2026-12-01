using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AIUsageManager
{
    // What the いまやってること key shows: the last 📝 record of today's 日中ログ, or that there is none yet today.
    // `Day` is the day of the diary it was read from.
    internal sealed class NowDoingLast
    {
        public bool None;
        public string Time, Text;
        public DateTimeOffset At;
        public DateTime Day;
    }

    // The tray app reads today's diary with the window's own reading (NowDoingNote.Look) and keeps the last record for
    // the shared data. Only the reading the window already does is used: no rule about the diary is added here.
    internal static class NowDoingCurrent
    {
        public const int TextLength = 100;

        // The last record; None when today's diary has no record or does not exist yet; null when there is nothing to
        // show (no now_doing_note, or a setting written wrong). A diary that cannot be read for a moment (busy, another
        // encoding, no heading) keeps `previous` when it is from today, so the key does not flicker to 今日はまだ.
        public static NowDoingLast Read(NowDoingSettings settings, DateTime now, NowDoingLast previous)
        {
            if (settings == null || string.IsNullOrEmpty(settings.Note)) return null;
            DateTime day = now.Date;
            NowDoingView view = NowDoingNote.Look(settings, now);
            switch (view.Failure)
            {
                case NowDoingFailure.None: return Last(view.Records, day);
                case NowDoingFailure.NoNote: return new NowDoingLast { None = true, Day = day };
                case NowDoingFailure.NoSetting:
                case NowDoingFailure.BadSetting: return null;
                default: return previous != null && previous.Day == day ? previous : null;
            }
        }

        // A time the key can show: half-width HH:MM, 00:00 to 23:59. The diary's own reading also takes other digits
        // (full-width ones typed with the IME), which are skipped here rather than read.
        static readonly Regex ShownTime = new Regex(@"^([01][0-9]|2[0-3]):[0-5][0-9]$", RegexOptions.CultureInvariant);

        // The record with the latest start time; on a tie the later one in the file.
        public static NowDoingLast Last(IList<NowDoingRecord> records, DateTime day)
        {
            NowDoingRecord best = null;
            foreach (NowDoingRecord record in records ?? new NowDoingRecord[0])
                if (record.Time != null && ShownTime.IsMatch(record.Time) && (best == null || string.CompareOrdinal(record.Time, best.Time) >= 0)) best = record;
            if (best == null) return new NowDoingLast { None = true, Day = day };
            int hour = int.Parse(best.Time.Substring(0, 2), CultureInfo.InvariantCulture), minute = int.Parse(best.Time.Substring(3, 2), CultureInfo.InvariantCulture);
            return new NowDoingLast { Time = best.Time, Text = Clean(best.Text), At = new DateTimeOffset(day.AddHours(hour).AddMinutes(minute)), Day = day };
        }

        // Control characters become spaces; at most 100 characters, never cut between the two halves of a surrogate pair.
        public static string Clean(string text)
        {
            var visible = new StringBuilder();
            foreach (char c in text ?? "") visible.Append(char.IsControl(c) ? ' ' : c);
            string cleaned = visible.ToString().Trim();
            if (cleaned.Length > TextLength) cleaned = cleaned.Substring(0, char.IsHighSurrogate(cleaned[TextLength - 1]) ? TextLength - 1 : TextLength);
            return cleaned;
        }
    }
}
