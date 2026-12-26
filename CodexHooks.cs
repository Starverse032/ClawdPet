// Codex lifecycle hooks -> metadata only. Never return permission or turn decisions.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace ClawdPet
{
    static class CodexHooks
    {
        public const string Source = "codex-hook";
        public static readonly string[] Events = { "SessionStart", "UserPromptSubmit", "PreToolUse",
            "PermissionRequest", "PostToolUse", "PreCompact", "PostCompact", "Stop", "Interrupt", "SessionEnd" };

        public static string ThinkText(DateTime utc)
        {
            int index = (int)((utc.Ticks / (5 * TimeSpan.TicksPerSecond)) % Lines.Verbs.Length);
            return "ChatGPT · " + Lines.Verbs[index] + "…";
        }

        public static ClaudeEvent Parse(string input)
        {
            var json = new JavaScriptSerializer { MaxJsonLength = HookInput.MaxLength, RecursionLimit = 100 };
            var data = json.Deserialize<Dictionary<string, object>>(input);
            if (data == null || HookInput.Field(data, "agent_id", 200) != "") return null;
            string kind = HookInput.Field(data, "hook_event_name", 80), session = HookInput.Field(data, "session_id", 200);
            if (session.Length == 0 || Array.IndexOf(Events, kind) < 0) return null;
            // Discard prompts, transcript paths, model replies, tool arguments and results.
            return new ClaudeEvent { Source = Source, Session = Source + ":" + session,
                Event = kind, Turn = HookInput.Field(data, "turn_id", 200), Tool = HookInput.Field(data, "tool_name", 96),
                Notification = HookInput.Field(data, "source", 32), Ticks = DateTime.UtcNow.Ticks };
        }

        public static int Run() { return HookInput.Run(Parse); }

        public static ClaudeActivity Activity(ClaudeEvent ev, ClaudeActivity previous)
        {
            if (!ev.Session.StartsWith(Source + ":", StringComparison.Ordinal) || Array.IndexOf(Events, ev.Event) < 0) return null;
            if (previous != null)
            {
                if (previous.Ticks > ev.Ticks) return null;
                if (ev.Event == "SessionStart" && previous.Active) return null; // resume/compact during a turn
                if (ev.Event == "UserPromptSubmit" && !string.IsNullOrEmpty(ev.Turn) && previous.Turn == ev.Turn) return null; // dedupe native hook + watcher for same turn
                if (ev.Event != "UserPromptSubmit" && ev.Event != "SessionStart" && ev.Event != "SessionEnd")
                {
                    if (!string.IsNullOrEmpty(previous.Turn) && !string.IsNullOrEmpty(ev.Turn) && previous.Turn != ev.Turn) return null;
                    if (previous.Kind == "done" || previous.Kind == "interrupted" || previous.Kind == "ended") return null;
                }
            }
            var a = new ClaudeActivity { Source = Source, Event = ev.Event, Turn = ev.Turn,
                Ticks = ev.Ticks };
            switch (ev.Event)
            {
                case "SessionStart": a.Kind = "ready"; a.Text = "ChatGPT · 已连接～"; break;
                case "UserPromptSubmit": a.Kind = "working"; a.Text = "ChatGPT · 思考中…"; break;
                case "PreToolUse":
                    string tool = ev.Tool ?? "";
                    bool question = tool == "request_user_input" || tool == "request_user_input_async" ||
                        tool.EndsWith("__request_user_input", StringComparison.Ordinal) || tool == "AskUserQuestion";
                    a.Kind = question ? "waiting" : "working";
                    a.Text = question ? "ChatGPT · 等你回答～" : tool == "Bash" || tool == "exec_command" || tool == "exec" ?
                        "ChatGPT · 正在运行命令…" : tool == "apply_patch" ? "ChatGPT · 正在修改文件…" : "ChatGPT · 正在使用工具…";
                    break;
                case "PermissionRequest": a.Kind = "waiting"; a.Text = "ChatGPT · 等你确认～"; break;
                case "PostToolUse": a.Kind = "working"; a.Text = "ChatGPT · 继续处理中…"; break;
                case "PreCompact": a.Kind = "working"; a.Text = "ChatGPT · 正在整理上下文…"; break;
                case "PostCompact": a.Kind = "working"; a.Text = "ChatGPT · 继续思考中…"; break;
                case "Stop": a.Kind = "done"; a.Text = "ChatGPT · 回复完成啦！"; break;
                case "Interrupt": a.Kind = "interrupted"; a.Text = "ChatGPT · 本轮已停止"; break;
                case "SessionEnd": a.Kind = "ended"; a.Text = "ChatGPT · 会话已结束～"; break;
                default: return null;
            }
            if (a.Thinking) a.Text = ThinkText(new DateTime(ev.Ticks, DateTimeKind.Utc));
            return a;
        }
    }

    // Some desktop reply paths omit Stop. Reconcile only hook-started turns with
    // their local rollout completion record; never infer completion from silence.
    sealed class CodexCompletionMonitor
    {
        readonly string root;
        readonly Dictionary<string, Watch> watches = new Dictionary<string, Watch>();
        readonly Queue<ClaudeEvent> completed = new Queue<ClaudeEvent>();
        readonly object gate = new object();
        bool busy;
        DateTime nextPoll;
        sealed class Watch
        {
            public string Path, Turn;
            public long Length = -1, Written;
            public DateTime SearchAfter;
        }
        // Only the metadata prefix is retained. Text following turn_id is ignored,
        // including last_agent_message, even when it spans many megabytes.
        static readonly Regex Header = new Regex(@"^\s*\{\s*""timestamp""\s*:\s*""[^""]+""\s*,\s*(?:""ordinal""\s*:\s*\d+\s*,\s*)?""type""\s*:\s*""event_msg""\s*,\s*""payload""\s*:\s*\{\s*""type""\s*:\s*""task_complete""\s*,\s*(?:""root_turn_id""\s*:\s*(?:null|""[0-9a-fA-F-]+"")\s*,\s*)?""turn_id""\s*:\s*""(?<turn>[0-9a-fA-F-]+)""\s*[,}]", RegexOptions.CultureInvariant);

        public CodexCompletionMonitor() : this(Path.Combine(
            Environment.GetEnvironmentVariable("CODEX_HOME") ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex"), "sessions")) { }
        public CodexCompletionMonitor(string sessionsRoot) { root = sessionsRoot; }

        public List<ClaudeEvent> Poll(Dictionary<string, ClaudeActivity> sessions, DateTime utc)
        {
            var result = new List<ClaudeEvent>();
            lock (gate)
            {
                while (completed.Count > 0) result.Add(completed.Dequeue());
                if (busy || utc < nextPoll) return result;
                nextPoll = utc.AddSeconds(1);
                busy = true;
            }
            var active = new Dictionary<string, string>();
            foreach (var item in sessions)
                if (item.Value.Source == CodexHooks.Source && item.Value.Active && !string.IsNullOrEmpty(item.Value.Turn))
                    active[item.Key] = item.Value.Turn;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    var remove = new List<string>();
                    foreach (string key in watches.Keys) if (!active.ContainsKey(key)) remove.Add(key);
                    foreach (string key in remove) watches.Remove(key);
                    foreach (var item in active)
                    {
                        ClaudeEvent ev = Check(item.Key, item.Value, utc);
                        if (ev != null) lock (gate) completed.Enqueue(ev);
                    }
                }
                catch (Exception) { /* Optional reconciliation must not stop the pet. */ }
                finally { lock (gate) busy = false; }
            });
            return result;
        }

        // Called on the worker, or directly by the isolated regression tests.
        internal ClaudeEvent Check(string session, string turn, DateTime utc)
        {
            Guid id, turnId;
            string prefix = CodexHooks.Source + ":";
            if (!session.StartsWith(prefix, StringComparison.Ordinal) ||
                !Guid.TryParseExact(session.Substring(prefix.Length), "D", out id) ||
                !Guid.TryParseExact(turn, "D", out turnId)) return null;
            try
            {
                Watch watch;
                if (!watches.TryGetValue(session, out watch) || watch.Turn != turn)
                    watches[session] = watch = new Watch { Turn = turn };
                if (watch.Path == null || !File.Exists(watch.Path))
                {
                    if (utc < watch.SearchAfter) return null;
                    watch.SearchAfter = utc.AddSeconds(5);
                    if (!Directory.Exists(root)) return null;
                    string[] paths = Directory.GetFiles(root, "rollout-*-" + id.ToString("D") + ".jsonl", SearchOption.AllDirectories);
                    if (paths.Length != 1) return null;
                    watch.Path = paths[0];
                    watch.Length = -1;
                }
                var info = new FileInfo(watch.Path);
                if (watch.Length == info.Length && watch.Written == info.LastWriteTimeUtc.Ticks) return null;
                using (var stream = new FileStream(watch.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long length = stream.Length;
                    // Include the start of the first tail record, even for a very
                    // large final answer. Retain at most 1 KiB from each line.
                    long start = Math.Max(0, length - 65536);
                    byte[] block = new byte[4096];
                    while (start > 0)
                    {
                        long from = Math.Max(0, start - block.Length);
                        stream.Position = from;
                        int n = stream.Read(block, 0, (int)(start - from));
                        if (n == 0) return null; // concurrent truncation; retry next poll
                        int newline = Array.LastIndexOf(block, (byte)10, n - 1, n);
                        if (newline >= 0) { start = from + newline + 1; break; }
                        start = from;
                    }
                    stream.Position = start;
                    using (var reader = new StreamReader(stream, Encoding.UTF8, true, 4096))
                    {
                        var header = new StringBuilder(1024);
                        char[] chars = new char[4096];
                        int n;
                        while ((n = reader.Read(chars, 0, chars.Length)) > 0)
                            for (int i = 0; i < n; i++)
                            {
                                if (chars[i] == '\n')
                                {
                                    Match match = Header.Match(header.ToString());
                                    if (match.Success && match.Groups["turn"].Value == turn)
                                        return new ClaudeEvent { Source = CodexHooks.Source, Session = session,
                                            Turn = turn, Event = "Stop", Ticks = DateTime.UtcNow.Ticks };
                                    header.Length = 0;
                                }
                                else if (header.Length < 1024) header.Append(chars[i]);
                            }
                    }
                    watch.Length = length;
                    watch.Written = info.LastWriteTimeUtc.Ticks;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }
    }

    // Zero-config, read-only, metadata-only incremental watcher for Codex rollout logs.
    // Emits UserPromptSubmit / Stop / Interrupt for main user sessions only (subagents skipped).
    sealed class CodexSessionWatcher
    {
        readonly string root;
        readonly DateTime startedUtc;
        readonly Dictionary<string, FileWatch> watches = new Dictionary<string, FileWatch>(StringComparer.OrdinalIgnoreCase);
        readonly Queue<ClaudeEvent> pending = new Queue<ClaudeEvent>();
        readonly object gate = new object();
        bool seeded;
        bool busy;
        DateTime nextPoll;

        const long MaxBurstBytes = 4 * 1024 * 1024;
        const long BurstTailBytes = 65536;
        const int MaxHeaderBytes = 1024;
        const int MaxMetaBytes = 4096;

        sealed class FileWatch
        {
            public long Offset;
            public long Written;
            public bool MetaChecked;
            public bool IsSubagent;
            public string SessionId;
            public string LastTurn;
        }

        static readonly Regex EventMsgPrefix = new Regex(
            @"^\s*\{[^}]*""type""\s*:\s*""event_msg""",
            RegexOptions.CultureInvariant);
        static readonly Regex PayloadKind = new Regex(
            @"""type""\s*:\s*""(?<kind>task_started|task_complete|turn_aborted)""",
            RegexOptions.CultureInvariant);
        static readonly Regex TurnIdRegex = new Regex(
            @"""turn_id""\s*:\s*""(?<turn>[0-9a-fA-F-]+)""",
            RegexOptions.CultureInvariant);
        static readonly Regex SubagentMeta = new Regex(
            @"""parent_thread_id""\s*:\s*""|""source""\s*:\s*\{\s*""subagent""",
            RegexOptions.CultureInvariant);

        public CodexSessionWatcher()
            : this(Path.Combine(
                Environment.GetEnvironmentVariable("CODEX_HOME") ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex"),
                "sessions"), DateTime.UtcNow)
        {
        }

        public CodexSessionWatcher(string sessionsRoot, DateTime startUtc)
        {
            root = sessionsRoot;
            startedUtc = startUtc;
        }

        public List<ClaudeEvent> Poll(DateTime utc)
        {
            List<ClaudeEvent> result = new List<ClaudeEvent>();
            lock (gate)
            {
                while (pending.Count > 0) result.Add(pending.Dequeue());
                if (busy || utc < nextPoll) return result;
                nextPoll = utc.AddSeconds(1);
                busy = true;
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    List<ClaudeEvent> found = ScanOnce(utc);
                    if (found.Count > 0)
                    {
                        lock (gate)
                        {
                            for (int i = 0; i < found.Count; i++) pending.Enqueue(found[i]);
                        }
                    }
                }
                catch (Exception) { /* Optional read-only watcher must never stop the pet. */ }
                finally { lock (gate) busy = false; }
            });
            return result;
        }

        List<string> CandidateDirs(DateTime utc)
        {
            List<string> dirs = new List<string>();
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return dirs;
            dirs.Add(root);

            DateTime local = utc.ToLocalTime();
            DateTime[] dates = new DateTime[] { utc, utc.AddDays(-1), local, local.AddDays(-1) };
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            seen.Add(root);
            for (int i = 0; i < dates.Length; i++)
            {
                string d = Path.Combine(root,
                    dates[i].Year.ToString("D4"),
                    dates[i].Month.ToString("D2"),
                    dates[i].Day.ToString("D2"));
                if (seen.Add(d) && Directory.Exists(d)) dirs.Add(d);
            }
            return dirs;
        }

        static string ExtractSessionGuid(string filePath)
        {
            string name = Path.GetFileNameWithoutExtension(filePath);
            if (string.IsNullOrEmpty(name) || name.Length < 37) return null;
            string tail = name.Substring(name.Length - 36);
            if (name[name.Length - 37] != '-') return null;
            Guid g;
            if (!Guid.TryParseExact(tail, "D", out g)) return null;
            return tail;
        }

        static bool CheckSubagentHeader(string path, out bool checkedDone)
        {
            checkedDone = false;
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (fs.Length == 0) return false;
                    int toRead = (int)Math.Min(fs.Length, MaxMetaBytes);
                    byte[] buf = new byte[toRead];
                    int read = fs.Read(buf, 0, toRead);
                    if (read <= 0) return false;
                    int nl = Array.IndexOf(buf, (byte)10, 0, read);
                    if (nl < 0 && fs.Length < MaxMetaBytes) return false; // first line still being written
                    int len = nl >= 0 ? nl : read;
                    string meta = Encoding.UTF8.GetString(buf, 0, len);
                    checkedDone = true;
                    return SubagentMeta.IsMatch(meta);
                }
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        static ClaudeEvent ParseMetadataLine(string sessionId, string lineHeader, DateTime utc)
        {
            if (string.IsNullOrEmpty(lineHeader)) return null;
            int payloadIdx = lineHeader.IndexOf("\"payload\"", StringComparison.Ordinal);
            if (payloadIdx <= 0) return null;
            string prefix = lineHeader.Substring(0, payloadIdx);
            if (!EventMsgPrefix.IsMatch(prefix)) return null;

            string body = lineHeader.Substring(payloadIdx);
            Match kindMatch = PayloadKind.Match(body);
            if (!kindMatch.Success) return null;
            Match turnMatch = TurnIdRegex.Match(body);
            if (!turnMatch.Success) return null;

            string turn = turnMatch.Groups["turn"].Value;
            Guid turnGuid;
            if (!Guid.TryParseExact(turn, "D", out turnGuid)) return null;

            string kind = kindMatch.Groups["kind"].Value;
            string mapped = kind == "task_started" ? "UserPromptSubmit"
                : kind == "task_complete" ? "Stop"
                : kind == "turn_aborted" ? "Interrupt" : null;
            if (mapped == null) return null;

            return new ClaudeEvent
            {
                Source = CodexHooks.Source,
                Session = CodexHooks.Source + ":" + sessionId,
                Turn = turn,
                Event = mapped,
                Ticks = utc.Ticks
            };
        }

        internal List<ClaudeEvent> ScanOnce(DateTime utc)
        {
            List<ClaudeEvent> events = new List<ClaudeEvent>();
            List<string> dirs = CandidateDirs(utc);
            DateTime staleCutoff = utc.AddMinutes(-10);
            DateTime newFileThreshold = startedUtc.AddSeconds(-2);

            for (int d = 0; d < dirs.Count; d++)
            {
                string[] files;
                try { files = Directory.GetFiles(dirs[d], "rollout-*.jsonl"); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }

                for (int i = 0; i < files.Length; i++)
                {
                    string path = files[i];
                    FileInfo info;
                    try { info = new FileInfo(path); }
                    catch (Exception) { continue; }
                    if (!info.Exists || info.LastWriteTimeUtc < staleCutoff) continue;

                    string sid = ExtractSessionGuid(path);
                    if (sid == null) continue;

                    FileWatch watch;
                    if (!watches.TryGetValue(path, out watch))
                    {
                        watch = new FileWatch { SessionId = sid };
                        if (!seeded || info.CreationTimeUtc < newFileThreshold)
                        {
                            watch.Offset = info.Length;
                            watch.Written = info.LastWriteTimeUtc.Ticks;
                        }
                        else
                        {
                            watch.Offset = 0;
                            watch.Written = 0;
                        }
                        watches[path] = watch;
                        if (watch.Offset == info.Length)
                        {
                            bool done;
                            if (CheckSubagentHeader(path, out done)) watch.IsSubagent = true;
                            watch.MetaChecked = done;
                            continue;
                        }
                    }

                    if (!watch.MetaChecked)
                    {
                        bool done;
                        if (CheckSubagentHeader(path, out done)) watch.IsSubagent = true;
                        watch.MetaChecked = done;
                    }
                    if (watch.IsSubagent)
                    {
                        watch.Offset = info.Length;
                        watch.Written = info.LastWriteTimeUtc.Ticks;
                        continue;
                    }

                    long length = info.Length;
                    long written = info.LastWriteTimeUtc.Ticks;
                    if (length == watch.Offset && written == watch.Written) continue;
                    if (length < watch.Offset) watch.Offset = 0; // truncated

                    try
                    {
                        using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        {
                            length = fs.Length;
                            if (length < watch.Offset) watch.Offset = 0;
                            long startOffset = watch.Offset;
                            if (length - startOffset > MaxBurstBytes)
                            {
                                startOffset = Math.Max(0, length - BurstTailBytes);
                                fs.Position = startOffset;
                                int skipRead = (int)Math.Min(length - startOffset, BurstTailBytes);
                                byte[] skipBuf = new byte[skipRead];
                                int got = fs.Read(skipBuf, 0, skipRead);
                                int firstNl = got > 0 ? Array.IndexOf(skipBuf, (byte)10, 0, got) : -1;
                                if (firstNl < 0)
                                {
                                    watch.Offset = length;
                                    watch.Written = written;
                                    continue;
                                }
                                startOffset = startOffset + firstNl + 1;
                            }

                            fs.Position = startOffset;
                            byte[] ioBuf = new byte[4096];
                            byte[] lineBuf = new byte[MaxHeaderBytes];
                            int lineLen = 0;
                            long curOffset = startOffset;
                            long consumedOffset = startOffset;
                            int n;
                            while ((n = fs.Read(ioBuf, 0, ioBuf.Length)) > 0)
                            {
                                for (int b = 0; b < n; b++)
                                {
                                    byte ch = ioBuf[b];
                                    curOffset++;
                                    if (ch == 10)
                                    {
                                        string header = Encoding.UTF8.GetString(lineBuf, 0, lineLen);
                                        ClaudeEvent ev = ParseMetadataLine(watch.SessionId, header, utc);
                                        if (ev != null)
                                        {
                                            watch.LastTurn = ev.Turn;
                                            events.Add(ev);
                                        }
                                        lineLen = 0;
                                        consumedOffset = curOffset;
                                    }
                                    else if (lineLen < MaxHeaderBytes)
                                    {
                                        lineBuf[lineLen++] = ch;
                                    }
                                }
                            }
                            watch.Offset = consumedOffset;
                            watch.Written = written;
                        }
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }

            if (watches.Count > 128)
            {
                List<string> staleKeys = new List<string>();
                foreach (KeyValuePair<string, FileWatch> kv in watches)
                {
                    try
                    {
                        if (!File.Exists(kv.Key) || File.GetLastWriteTimeUtc(kv.Key) < utc.AddHours(-2))
                            staleKeys.Add(kv.Key);
                    }
                    catch (Exception) { staleKeys.Add(kv.Key); }
                }
                for (int i = 0; i < staleKeys.Count; i++) watches.Remove(staleKeys[i]);
            }

            seeded = true;
            return events;
        }
    }
}
