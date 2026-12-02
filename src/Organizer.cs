using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Yxrvis {
    public sealed class Entry {
        public string Id { get; set; }
        public string Kind { get; set; }
        public string Text { get; set; }
        public bool Done { get; set; }
        public long CreatedUtc { get; set; }
        public long DueUtc { get; set; }
    }

    public sealed class Notebook {
        public List<Entry> Items { get; set; }
        public bool ReadAloud { get; set; }
        public bool HandsFree { get; set; }
        public string MicrophoneId { get; set; }
        public string SpeakerId { get; set; }
        public bool UsePreviousVoice { get; set; }
        public bool AmericanVoice { get; set; }
        public int VoicePace { get; set; }
        public bool UseGpuModel { get; set; }
        public string SyncDevice { get; set; }
        public List<ChatExchange> Chats { get; set; }
        public List<SyncRow> SyncRows { get; set; }
        public Notebook() { Items = new List<Entry>(); }
    }

    internal sealed class Organizer {
        readonly string path;
        internal Notebook Data { get; private set; }
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };
        internal Organizer(string root) {
            Directory.CreateDirectory(root);
            path = Path.Combine(root, "workspace.json");
            Data = File.Exists(path) ? json.Deserialize<Notebook>(File.ReadAllText(path)) : new Notebook();
            if (Data == null || Data.Items == null || Data.Items.Any(x => x == null || x.Id == null || x.Text == null))
                throw new InvalidDataException("The saved workspace could not be read. Your file is still in " + root);
        }
        internal void Change(Action<Notebook> edit) {
            // Publish the in-memory edit only after the new file is in place.
            Notebook next = json.Deserialize<Notebook>(json.Serialize(Data));
            edit(next);
            string stage = path + ".new";
            File.WriteAllText(stage, json.Serialize(next));
            if (File.Exists(path)) File.Replace(stage, path, path + ".bak");
            else File.Move(stage, path);
            Data = next;
        }
        internal void Add(string kind, string text, DateTime? due) {
            Change(d => d.Items.Add(new Entry {
                Id = Guid.NewGuid().ToString("N"), Text = text.Trim(), Kind = kind,
                CreatedUtc = DateTime.UtcNow.Ticks, DueUtc = due.HasValue ? due.Value.ToUniversalTime().Ticks : 0
            }));
        }
        internal void Done(string id, bool value) {
            Change(d => d.Items.First(e => e.Id == id).Done = value);
        }
        internal void Remove(string id) { Change(d => d.Items.RemoveAll(e => e.Id == id)); }
        internal static string When(long ticks) {
            return new DateTime(ticks, DateTimeKind.Utc).ToLocalTime().ToString("ddd, MMM d · h:mm tt");
        }
        internal string List(string kind, int limit) {
            var rows = Data.Items.Where(e => e.Kind == kind && !e.Done);
            rows = kind == "Reminder" ? rows.OrderBy(e => e.DueUtc) : rows.OrderByDescending(e => e.CreatedUtc);
            var all = rows.ToList();
            if (all.Count == 0) return "No " + (kind == "Task" ? "open tasks" : kind.ToLowerInvariant() + "s") + " yet.";
            var lines = all.Take(limit).Select(e => "• " + e.Text + (kind == "Reminder" ? "  (" + When(e.DueUtc) + ")" : ""));
            return String.Join("\n", lines) + (all.Count > limit ? "\n+" + (all.Count-limit) + " more in " + kind + "s." : "");
        }
        internal string Brief() {
            return "Here’s your day, " + DateTime.Now.ToString("dddd, MMMM d") + ".\n\nOpen tasks\n" +
                List("Task", 5) + "\n\nUpcoming reminders\n" + List("Reminder", 4);
        }
    }

    internal sealed class Commands {
        internal const string Introduction="Hello, I'm Vespr, your desktop companion. I can help you plan your day, keep track of tasks, and summarize documents.";
        readonly Organizer book;
        const RegexOptions Flags = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline;
        const string Relative = @"in\s+(?<n>\d{1,6})\s*(?<unit>minutes?|mins?|hours?|hrs?|days?)";
        const string AtClock = @"(?:(?<day>today|tomorrow)\s+)?at\s+(?<clock>\d{1,2}(?::\d{2})?\s*(?:am|pm)?)";
        internal Commands(Organizer book) { this.book = book; }
        internal const string ReminderHelp = "Try “Remind me in 20 minutes to stretch” or “Remind me tomorrow at 9 am to call Sam.”";
        internal string Run(string raw) {
            string input=raw.Trim();
            const string address=@"(?:(?:hey|hi|hello)[\s,]+)?(?:vespr|vesper|yxrvis|yarvis)\b";
            if(Regex.IsMatch(input,"^"+address+@"[\s,.!?]*$",Flags))return Introduction;
            string s = Regex.Replace(input, "^(?:"+address+@"[\s,:.!?–—-]+)?(?:please\s+)?", "", Flags);
            string q = s.TrimEnd('?', '.', '!').Trim();
            if(Regex.IsMatch(q,@"^(?:who are you|what(?:['’]s| is) your name|introduce yourself)$",Flags))return Introduction;
            if (Regex.IsMatch(q, @"^(?:what(?:'s| is) (?:my |on my )?(?:agenda|schedule)(?: today| for today)?|(?:plan|show|summarize) my day|daily (?:brief|briefing)|my day)$", Flags)) return book.Brief();
            if (Regex.IsMatch(q, @"^(?:help|what can you do|show commands)$", Flags))
                return "You can say or type:\n• Add a task to book the dentist\n• Note: the parking spot is B12\n• Remind me in 20 minutes to stretch\n• Show my tasks\n• Plan my day\n\nWith Local AI installed, you can also ask me to draft, summarize, or brainstorm.";
            if (Regex.IsMatch(q, @"^(?:what time is it|(?:what(?:'s| is) )?the (?:current )?time|time)$", Flags)) return "It’s " + DateTime.Now.ToString("h:mm tt") + ".";
            if (Regex.IsMatch(q, @"^(?:what(?:'s| is) (?:today's|the) date|what day is it|today's date|date)$", Flags)) return DateTime.Now.ToString("dddd, MMMM d, yyyy") + ".";
            Match list = Regex.Match(q, @"^(?:(?:show|list|read)(?: me)?\s+(?:(?:my|all|the)\s+)?|my\s+)(?<kind>tasks|notes|reminders)$", Flags);
            if (list.Success) { string k = list.Groups["kind"].Value.ToLowerInvariant(); return book.List(k == "tasks" ? "Task" : k == "notes" ? "Note" : "Reminder", 12); }
            Match task = Regex.Match(s, @"^(?:(?:add|create|save)\s+(?:a\s+)?(?:task|todo|to-do)(?:\s+to)?|task|todo)\s*(?::\s*|\s+)(?<body>.+)$", Flags);
            if (task.Success) return Save("Task", task.Groups["body"].Value);
            Match note = Regex.Match(s, @"^(?:note|(?:add|save|take|make|write)(?:\s+a)?\s+note(?:\s+that)?|remember\s+that)\s*(?::\s*|\s+)(?<body>.+)$", Flags);
            if (note.Success) return Save("Note", note.Groups["body"].Value);
            Match reminder = Regex.Match(s, @"^(?:remind me|set (?:a )?reminder)\b[\s:]*([\s\S]*)$", Flags);
            if (!reminder.Success) return null;
            string body = reminder.Groups[1].Value.Trim().TrimEnd('.', '?');
            string time = "(?:" + Relative + "|" + AtClock + ")";
            Match m = Regex.Match(body, "^" + time + @"\s+(?:to\s+|that\s+)?(?<body>.+)$", Flags);
            if (!m.Success) m = Regex.Match(body, @"^(?:to\s+)?(?<body>.+?)\s+" + time + "$", Flags);
            if (!m.Success) return ReminderHelp;
            DateTime due;
            DateTime now = DateTime.Now;
            if (m.Groups["n"].Success) {
                int amount = Int32.Parse(m.Groups["n"].Value);
                string unit = m.Groups["unit"].Value.ToLowerInvariant();
                long minutes = (long)amount * (unit.StartsWith("d") ? 1440 : unit.StartsWith("h") ? 60 : 1);
                if (minutes == 0 || minutes > 525600) return "Choose a time between one minute and one year from now.";
                due = now.AddMinutes(minutes);
            } else {
                DateTime clock;
                string c = Regex.Replace(m.Groups["clock"].Value, @"\s+", "").ToUpperInvariant();
                if (!DateTime.TryParseExact(c, new[]{"%H", "H:mm", "htt", "h:mmtt"}, CultureInfo.InvariantCulture, DateTimeStyles.None, out clock)) return ReminderHelp;
                string day = m.Groups["day"].Value.ToLowerInvariant();
                due = now.Date.Add(clock.TimeOfDay);
                if (day == "tomorrow" || (day == "" && due <= now)) due = due.AddDays(1);
                if (due <= now || TimeZoneInfo.Local.IsInvalidTime(due)) return "Choose a future time that exists on your local clock.";
            }
            string content = m.Groups["body"].Value.Trim();
            book.Add("Reminder", content, due);
            return "Reminder set for " + Organizer.When(due.ToUniversalTime().Ticks) + ".\n" + content;
        }
        string Save(string kind, string body) {
            book.Add(kind, body, null);
            return (kind == "Note" ? "Note saved." : "Task added.") + "\n" + body.Trim();
        }
    }
}
