// Native Antigravity lifecycle hooks -> metadata only -> desktop pet.
// Always prints "{}" to stdout and exits 0 so it never blocks Antigravity.
// C# 5 / .NET Framework 4.x.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace ClawdPet
{
    static class AntigravityHooks
    {
        public const string Source = "antigravity-hook";
        public static readonly string[] Events = new string[]
        {
            "PreInvocation", "PreToolUse", "PostToolUse", "PermissionRequest", "Notification", "Stop", "SessionEnd"
        };

        public static string ThinkText(DateTime utc)
        {
            int index = (int)((utc.Ticks / (5 * TimeSpan.TicksPerSecond)) % Lines.Verbs.Length);
            return "Antigravity · " + Lines.Verbs[index] + "…";
        }

        public static string ToolText(string name)
        {
            if (string.IsNullOrEmpty(name)) return "正在调用工具…";
            string lower = name.ToLowerInvariant();
            if (lower.IndexOf("read_file") >= 0 || lower.IndexOf("view_file") >= 0) return "正在读文件…";
            if (lower.IndexOf("write_file") >= 0 || lower.IndexOf("edit_file") >= 0 || lower.IndexOf("patch") >= 0) return "正在写代码…";
            if (lower.IndexOf("run_command") >= 0 || lower.IndexOf("bash") >= 0 || lower.IndexOf("shell") >= 0) return "正在运行命令…";
            if (lower.IndexOf("search_web") >= 0 || lower.IndexOf("read_url") >= 0 || lower.IndexOf("search_docs") >= 0) return "正在查资料…";
            if (lower.IndexOf("grep") >= 0 || lower.IndexOf("find") >= 0 || lower.IndexOf("list_dir") >= 0) return "正在查找代码…";
            if (lower.IndexOf("browser") >= 0) return "正在操控浏览器…";
            if (lower.IndexOf("subagent") >= 0 || lower.IndexOf("swarm") >= 0 || lower.IndexOf("workflow") >= 0) return "正在安排子任务…";
            return "正在调用工具…";
        }

        static bool BoolField(Dictionary<string, object> data, string key, bool defaultValue)
        {
            object value;
            if (!data.TryGetValue(key, out value) || value == null) return defaultValue;
            if (value is bool) return (bool)value;
            string s = value as string;
            if (s != null)
            {
                if (string.Equals(s, "false", StringComparison.OrdinalIgnoreCase)) return false;
                if (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)) return true;
            }
            return defaultValue;
        }

        public static ClaudeEvent Parse(string input)
        {
            return Parse(input, null);
        }

        public static ClaudeEvent Parse(string input, string eventArg)
        {
            if (string.IsNullOrWhiteSpace(input)) return null;
            JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = HookInput.MaxLength, RecursionLimit = 100 };
            Dictionary<string, object> data = json.Deserialize<Dictionary<string, object>>(input);
            if (data == null) return null;

            string ev = !string.IsNullOrEmpty(eventArg) ? eventArg : HookInput.Field(data, "hook_event_name", 80);
            if (Array.IndexOf(Events, ev) < 0) return null;

            string session = HookInput.Field(data, "conversationId", 200);
            if (session.Length == 0) session = HookInput.Field(data, "conversation_id", 200);
            if (session.Length == 0) session = HookInput.Field(data, "session_id", 200);
            if (session.Length == 0) return null;

            string tool = HookInput.Field(data, "tool_name", 96);
            if (tool.Length == 0) tool = HookInput.Field(data, "toolName", 96);

            string notice = "";
            if (ev == "Stop")
            {
                bool fullyIdle = BoolField(data, "fullyIdle", true);
                object errVal;
                bool hasError = data.TryGetValue("error", out errVal) && errVal != null && !(errVal is string && ((string)errVal).Length == 0);
                string reason = HookInput.Field(data, "terminationReason", 64);
                if (!fullyIdle) notice = "not_idle";
                else if (hasError) notice = "error";
                else if (reason == "model_stop") notice = "model_stop";
                else notice = "idle";
            }
            else if (ev == "Notification")
            {
                notice = HookInput.Field(data, "notification_type", 96);
            }

            // Discard prompts, replies, paths, tool arguments, and raw error payloads.
            return new ClaudeEvent
            {
                Source = Source,
                Session = Source + ":" + session,
                Event = ev,
                Tool = tool,
                Notification = notice,
                Ticks = DateTime.UtcNow.Ticks
            };
        }

        public static int Run(string eventArg)
        {
            try
            {
                string input;
                using (StreamReader reader = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false), true))
                    input = HookInput.Read(reader);
                ClaudeEvent ev = input == null ? null : Parse(input, eventArg);
                if (ev != null)
                {
                    ClaudeLink.WriteEvent(ClaudeLink.DataDir, ev);
                    if (ev.Event == "PreInvocation" || ev.Event == "PreToolUse")
                        ClaudeLink.EnsurePetRunning();
                }
            }
            catch (Exception) { /* Hook failures must never affect Antigravity. */ }
            finally
            {
                try
                {
                    using (StreamWriter output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true })
                        output.WriteLine("{}");
                }
                catch (Exception) { }
            }
            return 0;
        }

        public static ClaudeActivity Activity(ClaudeEvent ev, ClaudeActivity previous)
        {
            if (ev == null || string.IsNullOrEmpty(ev.Session)) return null;
            if (!ev.Session.StartsWith(Source + ":", StringComparison.Ordinal)) return null;
            if (Array.IndexOf(Events, ev.Event) < 0) return null;
            if (previous != null && previous.Ticks > ev.Ticks) return null;

            long startTicks = (previous != null && previous.Active && previous.StartTicks > 0) ? previous.StartTicks : ev.Ticks;
            ClaudeActivity a = new ClaudeActivity
            {
                Source = Source,
                Brand = "antigravity",
                Event = ev.Event,
                Ticks = ev.Ticks,
                StartTicks = startTicks
            };

            switch (ev.Event)
            {
                case "PreInvocation":
                    a.Kind = "working";
                    a.Text = ThinkText(new DateTime(ev.Ticks, DateTimeKind.Utc));
                    a.Expires = ev.Ticks + 120L * TimeSpan.TicksPerSecond;
                    break;
                case "PreToolUse":
                    string t = ev.Tool ?? "";
                    bool ask = string.Equals(t, "ask_question", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(t, "AskUserQuestion", StringComparison.OrdinalIgnoreCase);
                    a.Kind = ask ? "waiting" : "working";
                    a.Text = ask ? "Antigravity · 等你回答～" : "Antigravity · " + ToolText(t);
                    a.Expires = ev.Ticks + 120L * TimeSpan.TicksPerSecond;
                    break;
                case "PostToolUse":
                    a.Kind = "working";
                    a.Text = ThinkText(new DateTime(ev.Ticks, DateTimeKind.Utc));
                    a.Expires = ev.Ticks + 120L * TimeSpan.TicksPerSecond;
                    break;
                case "PermissionRequest":
                    a.Kind = "waiting";
                    a.Text = "Antigravity · 等你确认～";
                    break;
                case "Notification":
                    if (ev.Notification == "permission_prompt" || ev.Notification == "agent_needs_input" || ev.Notification == "elicitation_dialog")
                    {
                        a.Kind = "waiting";
                        a.Text = "Antigravity · 正在等你～";
                    }
                    else if (ev.Notification == "idle_prompt")
                    {
                        if (previous != null && previous.Active) return null;
                        a.Kind = "ready";
                        a.Text = "Antigravity · 等你提问～";
                    }
                    else return null;
                    break;
                case "Stop":
                    if (ev.Notification == "not_idle") return null;
                    if (ev.Notification == "error")
                    {
                        a.Kind = "error";
                        a.Text = "Antigravity 遇到错误，去看一下吧～";
                        a.Expires = ev.Ticks + 12L * TimeSpan.TicksPerSecond;
                    }
                    else if (ev.Notification == "model_stop")
                    {
                        a.Kind = "done";
                        a.Text = "Antigravity · 回复完成啦！";
                        a.Expires = ev.Ticks + 8L * TimeSpan.TicksPerSecond;
                    }
                    else
                    {
                        a.Kind = "ended";
                        a.Text = "Antigravity · 已就绪";
                        a.Expires = ev.Ticks + 1L * TimeSpan.TicksPerSecond;
                    }
                    break;
                case "SessionEnd":
                    a.Kind = "ended";
                    a.Text = "Antigravity · 会话已结束～";
                    break;
                default:
                    return null;
            }
            return a;
        }
    }
}
