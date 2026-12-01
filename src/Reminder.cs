using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AIUsageManager
{
    // One まだのこと from the reminder script: the line as the script printed it (for 済み), its time ("HH:MM" or null)
    // and its text after the time.
    internal sealed class ReminderItem
    {
        public string Line, Time, Text;
    }

    // The list format the reminder script prints, read the same way as the Stream Deck plugin reads it
    // (streamdeck/src/reminder.js; both are tested against tests/data/reminder-list-sample.txt).
    internal static class ReminderList
    {
        static readonly Regex TimeAtStart = new Regex(@"^([01][0-9]|2[0-3]):[0-5][0-9](?: |$)", RegexOptions.CultureInvariant);

        public static List<ReminderItem> Parse(string output)
        {
            var items = new List<ReminderItem>();
            foreach (string raw in (output ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                var visible = new StringBuilder(raw.Length);
                foreach (char c in raw) visible.Append(c < ' ' || c == '\u007f' ? ' ' : c);
                string line = visible.ToString().Trim(' ');
                string time = null, text = line;
                Match m = TimeAtStart.Match(line);
                if (m.Success) { time = line.Substring(0, 5); text = line.Substring(5).Trim(' '); }
                if (text.Length == 0) continue;
                items.Add(new ReminderItem { Line = raw.Trim(' ', '\t'), Time = time, Text = text });
            }
            return items;
        }

        // An item with a time is due from that minute of the day on.
        public static bool IsDue(ReminderItem item, DateTime now)
        {
            if (item == null || item.Time == null) return false;
            int minutes = int.Parse(item.Time.Substring(0, 2), CultureInfo.InvariantCulture) * 60 + int.Parse(item.Time.Substring(3, 2), CultureInfo.InvariantCulture);
            return now.Hour * 60 + now.Minute >= minutes;
        }
    }

    // The まだのこと window's arguments, the link that opens a diary page in Obsidian, and the 着手 record.
    internal static class ReminderNote
    {
        public const string Argument = "--reminder", NoteArgument = "--reminder-note";
        public const string MissingList = "settings.ini に now_doing_reminder がありません";

        public static string ObsidianLink(string notePath)
        {
            return "obsidian://open?path=" + Uri.EscapeDataString(notePath);
        }

        public static string[] StartEntry(DateTime time, string text)
        {
            return NowDoingNote.TwoLines(time, "着手: " + text, NowDoingNote.Mark);
        }
    }
}
