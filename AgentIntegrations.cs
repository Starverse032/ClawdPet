// Self-contained native Agent integration engine (Antigravity, Codex, Claude Code, Claude Desktop).
// Pure C# 5 / .NET Framework 4.x. Enables single-file exe operation with zero external .ps1 dependencies.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ClawdPet
{
    enum AgentKind
    {
        Antigravity = 0,
        Codex = 1,
        ClaudeCode = 2,
        ClaudeDesktop = 3
    }

    enum AgentStatusKind
    {
        NotConfigured = 0,
        Connected = 1,
        NeedsUpdate = 2,
        Partial = 3
    }

    class AgentStatus
    {
        public AgentKind Kind;
        public AgentStatusKind State;
        public string BadgeText;
        public string DetailLine;
        public string ConfigDir;
        public bool McpConnected;
        public bool HooksConnected;
    }

    class IntegrationResult
    {
        public bool Ok;
        public string Message;
        public string BackupPath;
        public string NextStepHint;
    }

    class AgentPaths
    {
        public string PetExePath;
        public string AntigravityConfigDir;
        public string CodexHomeDir;
        public string ClaudeCodeConfigDir;
        public string ClaudeDesktopConfigPath;
        public string CodexCliPath;

        public static AgentPaths Default()
        {
            string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            string codexHome = Environment.GetEnvironmentVariable("CODEX_HOME");
            if (string.IsNullOrEmpty(codexHome)) codexHome = Path.Combine(user, ".codex");

            string claudeDir = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
            if (string.IsNullOrEmpty(claudeDir)) claudeDir = Path.Combine(user, ".claude");

            string desktopCfg = Path.Combine(appData, @"Claude\claude_desktop_config.json");
            try
            {
                string modeFile = Path.Combine(localAppData, @"Claude\claude_desktop_config.json");
                if (File.Exists(modeFile))
                {
                    JavaScriptSerializer j = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 };
                    Dictionary<string, object> modeObj = j.Deserialize<Dictionary<string, object>>(File.ReadAllText(modeFile, Encoding.UTF8));
                    object dm;
                    if (modeObj != null && modeObj.TryGetValue("deploymentMode", out dm) && string.Equals(dm as string, "3p", StringComparison.OrdinalIgnoreCase))
                        desktopCfg = Path.Combine(localAppData, @"Claude-3p\claude_desktop_config.json");
                }
            }
            catch (Exception) { }

            return new AgentPaths
            {
                PetExePath = Path.GetFullPath(Application.ExecutablePath),
                AntigravityConfigDir = Path.Combine(user, @".gemini\config"),
                CodexHomeDir = codexHome,
                ClaudeCodeConfigDir = claudeDir,
                ClaudeDesktopConfigPath = desktopCfg,
                CodexCliPath = null
            };
        }
    }

    static class PrettyJson
    {
        public static object ParseObject(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new Dictionary<string, object>(StringComparer.Ordinal);
            JavaScriptSerializer ser = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024, RecursionLimit = 100 };
            object obj = ser.DeserializeObject(json);
            if (obj == null) return new Dictionary<string, object>(StringComparer.Ordinal);
            if (!(obj is IDictionary)) throw new InvalidOperationException("配置文件根节点必须是 JSON 对象。");
            return obj;
        }

        public static string Serialize(object value)
        {
            StringBuilder sb = new StringBuilder();
            WriteValue(sb, value, 0);
            return sb.ToString();
        }

        static void WriteIndent(StringBuilder sb, int depth)
        {
            for (int i = 0; i < depth; i++) sb.Append("  ");
        }

        static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        static void WriteValue(StringBuilder sb, object value, int depth)
        {
            if (value == null) { sb.Append("null"); return; }
            if (value is bool) { sb.Append((bool)value ? "true" : "false"); return; }
            string s = value as string;
            if (s != null) { WriteString(sb, s); return; }
            if (value is int || value is long || value is short || value is byte || value is uint || value is ulong)
            {
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
            }
            if (value is double || value is float || value is decimal)
            {
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
            }
            IDictionary dict = value as IDictionary;
            if (dict != null)
            {
                if (dict.Count == 0) { sb.Append("{}"); return; }
                sb.Append("{\n");
                int idx = 0;
                foreach (DictionaryEntry entry in dict)
                {
                    WriteIndent(sb, depth + 1);
                    WriteString(sb, Convert.ToString(entry.Key, CultureInfo.InvariantCulture));
                    sb.Append(": ");
                    WriteValue(sb, entry.Value, depth + 1);
                    if (++idx < dict.Count) sb.Append(',');
                    sb.Append('\n');
                }
                WriteIndent(sb, depth);
                sb.Append('}');
                return;
            }
            IEnumerable seq = value as IEnumerable;
            if (seq != null)
            {
                List<object> items = new List<object>();
                foreach (object item in seq) items.Add(item);
                if (items.Count == 0) { sb.Append("[]"); return; }
                sb.Append("[\n");
                for (int i = 0; i < items.Count; i++)
                {
                    WriteIndent(sb, depth + 1);
                    WriteValue(sb, items[i], depth + 1);
                    if (i < items.Count - 1) sb.Append(',');
                    sb.Append('\n');
                }
                WriteIndent(sb, depth);
                sb.Append(']');
                return;
            }
            WriteString(sb, Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        public static bool AtomicWriteJson(string path, string originalContent, object rootObj, out string backupPath)
        {
            backupPath = null;
            string after = Serialize(rootObj) + Environment.NewLine;
            string normBefore = (originalContent ?? "").Replace("\r\n", "\n");
            string normAfter = after.Replace("\r\n", "\n");
            if (File.Exists(path) && normBefore == normAfter) return false;

            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            if (File.Exists(path))
            {
                string current = File.ReadAllText(path, Encoding.UTF8);
                if (current != (originalContent ?? ""))
                    throw new IOException("配置文件在操作期间被其他程序修改，请重试。");
                backupPath = path + ".clawdpet-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-ffff", CultureInfo.InvariantCulture) + ".bak";
                File.Copy(path, backupPath, false);
            }
            string temp = path + ".clawdpet-" + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, after.Replace("\n", Environment.NewLine), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp)) try { File.Delete(temp); } catch (Exception) { }
            }
            return true;
        }
    }

    static class ShortcutHelper
    {
        public static IntegrationResult CreateDesktopShortcut(string exePath)
        {
            string link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "ClawdPet.lnk");
            return CreateShortcut(link, exePath, "Clawd 桌宠 v" + Program.Version, "已创建桌面快捷方式 ClawdPet.lnk");
        }

        public static IntegrationResult CreateStartMenuShortcut(string exePath)
        {
            string link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "ClawdPet.lnk");
            return CreateShortcut(link, exePath, "Clawd 桌宠 v" + Program.Version, "已创建开始菜单快捷方式 ClawdPet.lnk");
        }

        static IntegrationResult CreateShortcut(string linkPath, string exePath, string description, string okMessage)
        {
            try
            {
                string fullExe = Path.GetFullPath(exePath);
                string dir = Path.GetDirectoryName(linkPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return new IntegrationResult { Ok = false, Message = "当前系统不支持创建快捷方式。" };
                object shell = Activator.CreateInstance(shellType);
                object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { linkPath });
                Type scType = shortcut.GetType();
                scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { fullExe });
                scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(fullExe) });
                scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { fullExe + ",0" });
                scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description });
                scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
                return new IntegrationResult { Ok = true, Message = okMessage };
            }
            catch (Exception ex)
            {
                return new IntegrationResult { Ok = false, Message = "创建快捷方式失败：" + ex.Message };
            }
        }
    }

    static class AgentIntegrations
    {
        static readonly string[] AntigravityHookEvents = { "PreInvocation", "PreToolUse", "PostToolUse", "Stop" };
        static readonly string[] ClaudeHookEvents = {
            "SessionStart", "UserPromptSubmit", "PreToolUse", "PostToolUse", "PostToolUseFailure",
            "PermissionRequest", "Notification", "Stop", "StopFailure", "SessionEnd"
        };
        static readonly string[] CodexHookEvents = {
            "SessionStart", "UserPromptSubmit", "PreToolUse", "PermissionRequest", "PostToolUse",
            "PreCompact", "PostCompact", "Stop", "Interrupt", "SessionEnd"
        };

        // ------------------------------------------------------------------ Helpers
        static Dictionary<string, object> EnsureDict(IDictionary parent, string key, bool create)
        {
            if (parent.Contains(key))
            {
                object existing = parent[key];
                if (existing is Dictionary<string, object>) return (Dictionary<string, object>)existing;
                IDictionary other = existing as IDictionary;
                if (other != null)
                {
                    Dictionary<string, object> copy = new Dictionary<string, object>(StringComparer.Ordinal);
                    foreach (DictionaryEntry e in other) copy[Convert.ToString(e.Key)] = e.Value;
                    parent[key] = copy;
                    return copy;
                }
                throw new InvalidOperationException("现有配置中的 \"" + key + "\" 不是 JSON 对象，已停止修改。");
            }
            if (!create) return null;
            Dictionary<string, object> created = new Dictionary<string, object>(StringComparer.Ordinal);
            parent[key] = created;
            return created;
        }

        static Dictionary<string, object> AsDict(object obj)
        {
            if (obj is Dictionary<string, object>) return (Dictionary<string, object>)obj;
            IDictionary other = obj as IDictionary;
            if (other == null) return null;
            Dictionary<string, object> copy = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (DictionaryEntry e in other) copy[Convert.ToString(e.Key)] = e.Value;
            return copy;
        }

        static List<object> AsList(object obj)
        {
            if (obj == null || obj is string) return null;
            IEnumerable seq = obj as IEnumerable;
            if (seq == null) return null;
            List<object> list = new List<object>();
            foreach (object item in seq) list.Add(item);
            return list;
        }

        static string GetString(IDictionary dict, string key)
        {
            if (dict == null || !dict.Contains(key)) return null;
            return dict[key] as string;
        }

        static string ReadOrEmpty(string path)
        {
            return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : "";
        }

        static string[] StringArgs(IDictionary dict)
        {
            List<object> list = AsList(dict != null && dict.Contains("args") ? dict["args"] : null);
            if (list == null) return new string[0];
            string[] res = new string[list.Count];
            for (int i = 0; i < list.Count; i++) res[i] = list[i] as string ?? "";
            return res;
        }

        static bool SamePath(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
            catch (Exception) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
        }

        static bool IsOurDesktopMcp(IDictionary entry, string expectedArg)
        {
            string[] args = StringArgs(entry);
            return args.Length == 1 && string.Equals(args[0], expectedArg, StringComparison.Ordinal);
        }

        static bool IsOurCodexHookCommand(string command)
        {
            if (string.IsNullOrEmpty(command)) return false;
            return command.IndexOf("--codex-hook", StringComparison.OrdinalIgnoreCase) >= 0
                || command.IndexOf("Invoke-CodexHook.ps1", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static bool IsOurClaudeHookEntry(IDictionary hook)
        {
            if (GetString(hook, "type") != "command") return false;
            string[] args = StringArgs(hook);
            if (args.Length == 1 && args[0] == "--claude-hook") return true;
            return false;
        }

        static string MakeDirectCodexHookCommand(string petExe)
        {
            string full = Path.GetFullPath(petExe);
            if (IsSafeBarePath(full))
                return full + " --codex-hook";
            return "& '" + full.Replace("'", "''") + "' --codex-hook";
        }

        static bool IsSafeBarePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            for (int i = 0; i < path.Length; i++)
            {
                char c = path[i];
                bool ok = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')
                    || c == ':' || c == '\\' || c == '/' || c == '_' || c == '.' || c == '-';
                if (!ok) return false;
            }
            return true;
        }

        static string MakeNativeAntigravityHookCommand(string petExe, string eventName)
        {
            return "\"" + Path.GetFullPath(petExe) + "\" --antigravity-hook " + eventName;
        }

        // ------------------------------------------------------------------ Codex CLI discovery & process runner
        public static string FindCodexCli(AgentPaths paths)
        {
            if (!string.IsNullOrEmpty(paths.CodexCliPath) && File.Exists(paths.CodexCliPath))
                return paths.CodexCliPath;

            // 1. Check PATH
            string envPath = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in envPath.Split(';'))
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                try
                {
                    foreach (string name in new string[] { "codex.exe", "codex.cmd" })
                    {
                        string cand = Path.Combine(dir.Trim(), name);
                        if (File.Exists(cand)) return cand;
                    }
                }
                catch (Exception) { }
            }

            // 2. Parse CODEX_CLI_PATH from config.toml if present
            try
            {
                string cfg = Path.Combine(paths.CodexHomeDir, "config.toml");
                if (File.Exists(cfg))
                {
                    string txt = File.ReadAllText(cfg, Encoding.UTF8);
                    Match m = Regex.Match(txt, @"CODEX_CLI_PATH\s*=\s*['""]([^'""]+)['""]", RegexOptions.CultureInvariant);
                    if (m.Success)
                    {
                        string p = m.Groups[1].Value.Replace(@"\\", @"\");
                        if (File.Exists(p)) return p;
                    }
                }
            }
            catch (Exception) { }

            // 3. Fallback: Microsoft Store AppX package
            try
            {
                string loc;
                string err;
                int code = RunProcess("powershell.exe",
                    "-NoProfile -NonInteractive -Command \"(Get-AppxPackage -Name 'OpenAI.Codex' -ErrorAction SilentlyContinue | Select-Object -First 1).InstallLocation\"",
                    null, 8000, out loc, out err);
                if (code == 0 && !string.IsNullOrWhiteSpace(loc))
                {
                    string cand = Path.Combine(loc.Trim(), @"app\resources\codex.exe");
                    if (File.Exists(cand)) return cand;
                }
            }
            catch (Exception) { }
            return null;
        }

        static int RunProcess(string fileName, string arguments, Dictionary<string, string> envOverrides, int timeoutMs, out string stdout, out string stderr)
        {
            stdout = "";
            stderr = "";
            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false)
            };
            if (envOverrides != null)
            {
                foreach (KeyValuePair<string, string> kv in envOverrides)
                    psi.EnvironmentVariables[kv.Key] = kv.Value;
            }
            using (Process p = Process.Start(psi))
            {
                if (p == null) return -1;
                string o = p.StandardOutput.ReadToEnd();
                string e = p.StandardError.ReadToEnd();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch (Exception) { }
                    stderr = "命令执行超时";
                    return -1;
                }
                stdout = o ?? "";
                stderr = e ?? "";
                return p.ExitCode;
            }
        }

        static string QuoteArg(string value)
        {
            if (string.IsNullOrEmpty(value)) return "\"\"";
            if (value.IndexOfAny(new char[] { ' ', '\t', '"' }) < 0) return value;
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        // ------------------------------------------------------------------ Status detection
        public static AgentStatus[] DetectAll(AgentPaths paths)
        {
            if (paths == null) paths = AgentPaths.Default();
            return new AgentStatus[]
            {
                DetectAntigravity(paths),
                DetectCodex(paths),
                DetectClaudeCode(paths),
                DetectClaudeDesktop(paths)
            };
        }

        public static AgentStatus DetectAntigravity(AgentPaths paths)
        {
            string mcpPath = Path.Combine(paths.AntigravityConfigDir, "mcp_config.json");
            string hooksPath = Path.Combine(paths.AntigravityConfigDir, "hooks.json");
            string pet = Path.GetFullPath(paths.PetExePath);

            bool mcpOk = false, mcpOutdated = false;
            try
            {
                if (File.Exists(mcpPath))
                {
                    Dictionary<string, object> root = AsDict(PrettyJson.ParseObject(ReadOrEmpty(mcpPath)));
                    Dictionary<string, object> servers = root != null && root.ContainsKey("mcpServers") ? AsDict(root["mcpServers"]) : null;
                    Dictionary<string, object> entry = servers != null && servers.ContainsKey("clawdpet") ? AsDict(servers["clawdpet"]) : null;
                    if (entry != null && IsOurDesktopMcp(entry, "--desktop-mcp"))
                    {
                        mcpOk = true;
                        if (!SamePath(GetString(entry, "command"), pet)) mcpOutdated = true;
                    }
                }
            }
            catch (Exception) { }

            bool hooksOk = false, hooksOutdated = false;
            try
            {
                if (File.Exists(hooksPath))
                {
                    Dictionary<string, object> root = AsDict(PrettyJson.ParseObject(ReadOrEmpty(hooksPath)));
                    Dictionary<string, object> lc = root != null && root.ContainsKey("clawdpet-lifecycle") ? AsDict(root["clawdpet-lifecycle"]) : null;
                    if (lc != null)
                    {
                        int found = 0;
                        foreach (string ev in AntigravityHookEvents)
                        {
                            if (!lc.ContainsKey(ev)) continue;
                            found++;
                            string raw = PrettyJson.Serialize(lc[ev]);
                            string expected = MakeNativeAntigravityHookCommand(pet, ev);
                            string escaped = PrettyJson.Serialize(expected);
                            if (escaped.Length >= 2) escaped = escaped.Substring(1, escaped.Length - 2);
                            if (raw.IndexOf(escaped, StringComparison.OrdinalIgnoreCase) < 0
                                && raw.IndexOf(expected, StringComparison.OrdinalIgnoreCase) < 0)
                                hooksOutdated = true;
                        }
                        if (found > 0)
                        {
                            hooksOk = true;
                            if (found < AntigravityHookEvents.Length) hooksOutdated = true;
                        }
                    }
                }
            }
            catch (Exception) { }

            AgentStatus st = new AgentStatus
            {
                Kind = AgentKind.Antigravity,
                ConfigDir = paths.AntigravityConfigDir,
                McpConnected = mcpOk,
                HooksConnected = hooksOk
            };
            FillStatus(st, mcpOk, hooksOk, mcpOutdated || hooksOutdated, true, true);
            return st;
        }

        public static AgentStatus DetectCodex(AgentPaths paths)
        {
            string hooksPath = Path.Combine(paths.CodexHomeDir, "hooks.json");
            string tomlPath = Path.Combine(paths.CodexHomeDir, "config.toml");
            string pet = Path.GetFullPath(paths.PetExePath);
            string expectedCmd = MakeDirectCodexHookCommand(pet);

            bool hooksOk = false, hooksOutdated = false;
            try
            {
                if (File.Exists(hooksPath))
                {
                    Dictionary<string, object> root = AsDict(PrettyJson.ParseObject(ReadOrEmpty(hooksPath)));
                    Dictionary<string, object> hooks = root != null && root.ContainsKey("hooks") ? AsDict(root["hooks"]) : null;
                    if (hooks != null)
                    {
                        int matched = 0;
                        foreach (string ev in CodexHookEvents)
                        {
                            List<object> groups = hooks.ContainsKey(ev) ? AsList(hooks[ev]) : null;
                            if (groups == null) continue;
                            foreach (object g in groups)
                            {
                                Dictionary<string, object> gd = AsDict(g);
                                List<object> hs = gd != null && gd.ContainsKey("hooks") ? AsList(gd["hooks"]) : null;
                                if (hs == null) continue;
                                foreach (object h in hs)
                                {
                                    Dictionary<string, object> hd = AsDict(h);
                                    string cmd = GetString(hd, "command");
                                    string cmdWin = GetString(hd, "commandWindows");
                                    if (IsOurCodexHookCommand(cmd) || IsOurCodexHookCommand(cmdWin))
                                    {
                                        matched++;
                                        if (!string.Equals(cmd, expectedCmd, StringComparison.OrdinalIgnoreCase)
                                            || (!string.IsNullOrEmpty(cmdWin) && !string.Equals(cmdWin, expectedCmd, StringComparison.OrdinalIgnoreCase)))
                                            hooksOutdated = true;
                                        break;
                                    }
                                }
                            }
                        }
                        if (matched > 0)
                        {
                            hooksOk = true;
                            if (matched < CodexHookEvents.Length) hooksOutdated = true;
                        }
                    }
                }
            }
            catch (Exception) { }

            bool mcpOk = false, mcpOutdated = false;
            try
            {
                if (File.Exists(tomlPath))
                {
                    string txt = File.ReadAllText(tomlPath, Encoding.UTF8);
                    Match sec = Regex.Match(txt, @"\[mcp_servers\.clawdpet\]([\s\S]*?)(?=\r?\n\[|\z)", RegexOptions.CultureInvariant);
                    if (sec.Success)
                    {
                        string body = sec.Groups[1].Value;
                        if (body.IndexOf("--codex-mcp", StringComparison.Ordinal) >= 0)
                        {
                            mcpOk = true;
                            Match cm = Regex.Match(body, @"command\s*=\s*['""]([^'""]+)['""]", RegexOptions.CultureInvariant);
                            if (cm.Success)
                            {
                                string cmdPath = cm.Groups[1].Value.Replace(@"\\", @"\");
                                if (!SamePath(cmdPath, pet)) mcpOutdated = true;
                            }
                        }
                    }
                }
            }
            catch (Exception) { }

            AgentStatus st = new AgentStatus
            {
                Kind = AgentKind.Codex,
                ConfigDir = paths.CodexHomeDir,
                McpConnected = mcpOk,
                HooksConnected = hooksOk
            };
            FillStatus(st, mcpOk, hooksOk, mcpOutdated || hooksOutdated, true, true);
            return st;
        }

        public static AgentStatus DetectClaudeCode(AgentPaths paths)
        {
            string settingsPath = Path.Combine(paths.ClaudeCodeConfigDir, "settings.json");
            string pet = Path.GetFullPath(paths.PetExePath);
            bool hooksOk = false, outdated = false;
            try
            {
                if (File.Exists(settingsPath))
                {
                    Dictionary<string, object> root = AsDict(PrettyJson.ParseObject(ReadOrEmpty(settingsPath)));
                    Dictionary<string, object> hooks = root != null && root.ContainsKey("hooks") ? AsDict(root["hooks"]) : null;
                    if (hooks != null)
                    {
                        int matched = 0;
                        foreach (string ev in ClaudeHookEvents)
                        {
                            List<object> groups = hooks.ContainsKey(ev) ? AsList(hooks[ev]) : null;
                            if (groups == null) continue;
                            bool foundInEv = false;
                            foreach (object g in groups)
                            {
                                Dictionary<string, object> gd = AsDict(g);
                                List<object> hs = gd != null && gd.ContainsKey("hooks") ? AsList(gd["hooks"]) : null;
                                if (hs == null) continue;
                                foreach (object h in hs)
                                {
                                    Dictionary<string, object> hd = AsDict(h);
                                    if (IsOurClaudeHookEntry(hd))
                                    {
                                        foundInEv = true;
                                        if (!SamePath(GetString(hd, "command"), pet)) outdated = true;
                                        break;
                                    }
                                }
                            }
                            if (foundInEv) matched++;
                        }
                        if (matched > 0)
                        {
                            hooksOk = true;
                            if (matched < ClaudeHookEvents.Length) outdated = true;
                        }
                    }
                }
            }
            catch (Exception) { }

            AgentStatus st = new AgentStatus
            {
                Kind = AgentKind.ClaudeCode,
                ConfigDir = paths.ClaudeCodeConfigDir,
                HooksConnected = hooksOk
            };
            FillStatus(st, false, hooksOk, outdated, false, true);
            return st;
        }

        public static AgentStatus DetectClaudeDesktop(AgentPaths paths)
        {
            string cfgPath = paths.ClaudeDesktopConfigPath;
            string pet = Path.GetFullPath(paths.PetExePath);
            bool mcpOk = false, outdated = false;
            try
            {
                if (File.Exists(cfgPath))
                {
                    Dictionary<string, object> root = AsDict(PrettyJson.ParseObject(ReadOrEmpty(cfgPath)));
                    Dictionary<string, object> servers = root != null && root.ContainsKey("mcpServers") ? AsDict(root["mcpServers"]) : null;
                    Dictionary<string, object> entry = servers != null && servers.ContainsKey("clawdpet") ? AsDict(servers["clawdpet"]) : null;
                    if (entry != null && IsOurDesktopMcp(entry, "--desktop-mcp"))
                    {
                        mcpOk = true;
                        if (!SamePath(GetString(entry, "command"), pet)) outdated = true;
                    }
                }
            }
            catch (Exception) { }

            AgentStatus st = new AgentStatus
            {
                Kind = AgentKind.ClaudeDesktop,
                ConfigDir = Path.GetDirectoryName(cfgPath),
                McpConnected = mcpOk
            };
            FillStatus(st, mcpOk, false, outdated, true, false);
            return st;
        }

        static void FillStatus(AgentStatus st, bool mcpOk, bool hooksOk, bool outdated, bool hasMcp, bool hasHooks)
        {
            if (hasMcp && hasHooks)
            {
                if (mcpOk && hooksOk && !outdated)
                {
                    st.State = AgentStatusKind.Connected;
                    st.BadgeText = "已连接";
                    st.DetailLine = "MCP ✓ · Hooks ✓ · 路径已匹配当前程序";
                }
                else if ((mcpOk || hooksOk) && outdated)
                {
                    st.State = AgentStatusKind.NeedsUpdate;
                    st.BadgeText = "需更新";
                    st.DetailLine = "MCP " + (mcpOk ? "✓" : "○") + " · Hooks " + (hooksOk ? "✓" : "○") + " · 发现旧路径或旧版本";
                }
                else if (mcpOk || hooksOk)
                {
                    st.State = AgentStatusKind.Partial;
                    st.BadgeText = "部分接入";
                    st.DetailLine = "MCP " + (mcpOk ? "✓" : "○") + " · Hooks " + (hooksOk ? "✓" : "○") + " · 点击可补全";
                }
                else
                {
                    st.State = AgentStatusKind.NotConfigured;
                    st.BadgeText = "未配置";
                    st.DetailLine = "MCP ○ · Hooks ○ · 点击「一键接入」自动配置";
                }
            }
            else if (hasHooks)
            {
                if (hooksOk && !outdated)
                {
                    st.State = AgentStatusKind.Connected;
                    st.BadgeText = "已连接";
                    st.DetailLine = "Hooks ✓ (10 项) · 路径已匹配当前程序";
                }
                else if (hooksOk)
                {
                    st.State = AgentStatusKind.NeedsUpdate;
                    st.BadgeText = "需更新";
                    st.DetailLine = "Hooks 已存在但指向旧路径，点击更新";
                }
                else
                {
                    st.State = AgentStatusKind.NotConfigured;
                    st.BadgeText = "未配置";
                    st.DetailLine = "Hooks ○ · 点击「一键接入」写入配置";
                }
            }
            else
            {
                if (mcpOk && !outdated)
                {
                    st.State = AgentStatusKind.Connected;
                    st.BadgeText = "已连接";
                    st.DetailLine = "MCP ✓ · 路径已匹配当前程序";
                }
                else if (mcpOk)
                {
                    st.State = AgentStatusKind.NeedsUpdate;
                    st.BadgeText = "需更新";
                    st.DetailLine = "MCP 已存在但指向旧路径，点击更新";
                }
                else
                {
                    st.State = AgentStatusKind.NotConfigured;
                    st.BadgeText = "未配置";
                    st.DetailLine = "MCP ○ · 点击「一键接入」写入配置";
                }
            }
        }

        // ------------------------------------------------------------------ Antigravity
        public static IntegrationResult ConnectAntigravity(AgentPaths paths)
        {
            try
            {
                string pet = Path.GetFullPath(paths.PetExePath);
                string mcpPath = Path.Combine(paths.AntigravityConfigDir, "mcp_config.json");
                string hooksPath = Path.Combine(paths.AntigravityConfigDir, "hooks.json");

                string mcpBefore = ReadOrEmpty(mcpPath);
                Dictionary<string, object> mcpRoot = AsDict(PrettyJson.ParseObject(mcpBefore));
                Dictionary<string, object> servers = EnsureDict(mcpRoot, "mcpServers", true);
                if (servers.ContainsKey("clawdpet"))
                {
                    Dictionary<string, object> existing = AsDict(servers["clawdpet"]);
                    if (existing != null && !IsOurDesktopMcp(existing, "--desktop-mcp"))
                        return new IntegrationResult { Ok = false, Message = "mcp_config.json 中已存在同名但非 ClawdPet 的 clawdpet 服务，已停止修改。" };
                }
                Dictionary<string, object> mcpEntry = new Dictionary<string, object>(StringComparer.Ordinal);
                mcpEntry["command"] = pet;
                mcpEntry["args"] = new object[] { "--desktop-mcp" };
                servers["clawdpet"] = mcpEntry;

                string hooksBefore = ReadOrEmpty(hooksPath);
                Dictionary<string, object> hooksRoot = AsDict(PrettyJson.ParseObject(hooksBefore));
                Dictionary<string, object> spec = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (string ev in AntigravityHookEvents)
                {
                    Dictionary<string, object> h = new Dictionary<string, object>(StringComparer.Ordinal);
                    h["type"] = "command";
                    h["command"] = MakeNativeAntigravityHookCommand(pet, ev);
                    h["timeout"] = 3;
                    if (ev == "PreToolUse" || ev == "PostToolUse")
                    {
                        Dictionary<string, object> grp = new Dictionary<string, object>(StringComparer.Ordinal);
                        grp["matcher"] = "*";
                        grp["hooks"] = new object[] { h };
                        spec[ev] = new object[] { grp };
                    }
                    else
                    {
                        spec[ev] = new object[] { h };
                    }
                }
                hooksRoot["clawdpet-lifecycle"] = spec;

                string bak1, bak2;
                bool c1 = PrettyJson.AtomicWriteJson(mcpPath, mcpBefore, mcpRoot, out bak1);
                bool c2 = PrettyJson.AtomicWriteJson(hooksPath, hooksBefore, hooksRoot, out bak2);
                string bak = bak1 ?? bak2;
                return new IntegrationResult
                {
                    Ok = true,
                    BackupPath = bak,
                    Message = (c1 || c2) ? "已成功接入 Antigravity（MCP + 原生 Hooks）。" : "Antigravity 配置已是最新，无需改动。",
                    NextStepHint = "完全退出并重新打开 Antigravity，开启新对话即可自动联动。"
                };
            }
            catch (Exception ex)
            {
                return new IntegrationResult { Ok = false, Message = "接入 Antigravity 失败：" + ex.Message };
            }
        }

        public static IntegrationResult DisconnectAntigravity(AgentPaths paths)
        {
            try
            {
                string mcpPath = Path.Combine(paths.AntigravityConfigDir, "mcp_config.json");
                string hooksPath = Path.Combine(paths.AntigravityConfigDir, "hooks.json");
                bool changed = false;
                string bak = null;

                if (File.Exists(mcpPath))
                {
                    string before = ReadOrEmpty(mcpPath);
                    Dictionary<string, object> root = AsDict(PrettyJson.ParseObject(before));
                    Dictionary<string, object> servers = EnsureDict(root, "mcpServers", false);
                    if (servers != null && servers.ContainsKey("clawdpet"))
                    {
                        Dictionary<string, object> existing = AsDict(servers["clawdpet"]);
                        if (existing != null && IsOurDesktopMcp(existing, "--desktop-mcp"))
                        {
                            servers.Remove("clawdpet");
                            string b1;
                            if (PrettyJson.AtomicWriteJson(mcpPath, before, root, out b1)) { changed = true; bak = bak ?? b1; }
                        }
                    }
                }
                if (File.Exists(hooksPath))
                {
                    string before = ReadOrEmpty(hooksPath);
                    Dictionary<string, object> root = AsDict(PrettyJson.ParseObject(before));
                    if (root.ContainsKey("clawdpet-lifecycle"))
                    {
                        root.Remove("clawdpet-lifecycle");
                        string b2;
                        if (PrettyJson.AtomicWriteJson(hooksPath, before, root, out b2)) { changed = true; bak = bak ?? b2; }
                    }
                }
                return new IntegrationResult
                {
                    Ok = true,
                    BackupPath = bak,
                    Message = changed ? "已解除 Antigravity 接入（已保留其他 MCP 与 Hooks）。" : "未发现可移除的 Antigravity ClawdPet 配置。",
                    NextStepHint = "重启 Antigravity 后生效。"
                };
            }
            catch (Exception ex)
            {
                return new IntegrationResult { Ok = false, Message = "解除 Antigravity 接入失败：" + ex.Message };
            }
        }

        // ------------------------------------------------------------------ Codex / ChatGPT
        public static IntegrationResult ConnectCodexHooks(AgentPaths paths)
        {
            try
            {
                string pet = Path.GetFullPath(paths.PetExePath);
                string hooksPath = Path.Combine(paths.CodexHomeDir, "hooks.json");
                string cmd = MakeDirectCodexHookCommand(pet);

                string before = ReadOrEmpty(hooksPath);
                Dictionary<string, object> root = AsDict(PrettyJson.ParseObject(before));
                Dictionary<string, object> hooks = EnsureDict(root, "hooks", true);

                foreach (string ev in CodexHookEvents)
                {
                    List<object> kept = new List<object>();
                    if (hooks.ContainsKey(ev))
                    {
                        List<object> groups = AsList(hooks[ev]);
                        if (groups != null)
                        {
                            foreach (object g in groups)
                            {
                                Dictionary<string, object> gd = AsDict(g);
                                if (gd == null || !gd.ContainsKey("hooks"))
                                    throw new InvalidOperationException("hooks.json 中 \"" + ev + "\" 格式异常，已停止修改。");
                                List<object> hs = AsList(gd["hooks"]);
                                List<object> rem = new List<object>();
                                if (hs != null)
                                {
                                    foreach (object h in hs)
                                    {
                                        Dictionary<string, object> hd = AsDict(h);
                                        string hc = GetString(hd, "command");
                                        string hcw = GetString(hd, "commandWindows");
                                        if (hd != null && GetString(hd, "type") == "command"
                                            && (IsOurCodexHookCommand(hc) || IsOurCodexHookCommand(hcw)))
                                            continue;
                                        rem.Add(h);
                                    }
                                }
                                if (rem.Count > 0)
                                {
                                    gd["hooks"] = rem.ToArray();
                                    kept.Add(gd);
                                }
                            }
                        }
                    }
                    Dictionary<string, object> newHook = new Dictionary<string, object>(StringComparer.Ordinal);
                    newHook["type"] = "command";
                    newHook["command"] = cmd;
                    newHook["commandWindows"] = cmd;
                    newHook["timeout"] = 3;
                    Dictionary<string, object> newGroup = new Dictionary<string, object>(StringComparer.Ordinal);
                    newGroup["hooks"] = new object[] { newHook };
                    kept.Add(newGroup);
                    hooks[ev] = kept.ToArray();
                }

                string bak;
                bool changed = PrettyJson.AtomicWriteJson(hooksPath, before, root, out bak);
                return new IntegrationResult
                {
                    Ok = true,
                    BackupPath = bak,
                    Message = changed ? "已写入 10 项 Codex 生命周期 Hooks（单文件直连）。" : "Codex Hooks 已是最新，无需改动。",
                    NextStepHint = "请在 Codex 中输入 /hooks 审阅并信任 ClawdPet 的 10 个 Hooks。"
                };
            }
            catch (Exception ex)
            {
                return new IntegrationResult { Ok = false, Message = "配置 Codex Hooks 失败：" + ex.Message };
            }
        }

        public static IntegrationResult DisconnectCodexHooks(AgentPaths paths)
        {
            try
            {
                string hooksPath = Path.Combine(paths.CodexHomeDir, "hooks.json");
                if (!File.Exists(hooksPath))
                    return new IntegrationResult { Ok = true, Message = "未发现 Codex hooks.json。" };

                string before = ReadOrEmpty(hooksPath);
                Dictionary<string, object> root = AsDict(PrettyJson.ParseObject(before));
                Dictionary<string, object> hooks = EnsureDict(root, "hooks", false);
                if (hooks == null)
                    return new IntegrationResult { Ok = true, Message = "未发现可移除的 Codex Hooks。" };

                foreach (string ev in CodexHookEvents)
                {
                    if (!hooks.ContainsKey(ev)) continue;
                    List<object> groups = AsList(hooks[ev]);
                    List<object> kept = new List<object>();
                    if (groups != null)
                    {
                        foreach (object g in groups)
                        {
                            Dictionary<string, object> gd = AsDict(g);
                            if (gd == null || !gd.ContainsKey("hooks")) { kept.Add(g); continue; }
                            List<object> hs = AsList(gd["hooks"]);
                            List<object> rem = new List<object>();
                            if (hs != null)
                            {
                                foreach (object h in hs)
                                {
                                    Dictionary<string, object> hd = AsDict(h);
                                    string hc = GetString(hd, "command");
                                    string hcw = GetString(hd, "commandWindows");
                                    if (hd != null && GetString(hd, "type") == "command"
                                        && (IsOurCodexHookCommand(hc) || IsOurCodexHookCommand(hcw)))
                                        continue;
                                    rem.Add(h);
                                }
                            }
                            if (rem.Count > 0)
                            {
                                gd["hooks"] = rem.ToArray();
                                kept.Add(gd);
                            }
                        }
                    }
                    if (kept.Count > 0) hooks[ev] = kept.ToArray();
                    else hooks.Remove(ev);
                }
                if (hooks.Count == 0) root.Remove("hooks");

                string bak;
                bool changed = PrettyJson.AtomicWriteJson(hooksPath, before, root, out bak);
                return new IntegrationResult
                {
                    Ok = true,
                    BackupPath = bak,
                    Message = changed ? "已移除 ClawdPet 的 Codex Hooks（已保留其他 Hooks）。" : "未发现 ClawdPet Codex Hooks。"
                };
            }
            catch (Exception ex)
            {
                return new IntegrationResult { Ok = false, Message = "移除 Codex Hooks 失败：" + ex.Message };
            }
        }

        public static IntegrationResult ConnectCodexMcp(AgentPaths paths)
        {
            try
            {
                string pet = Path.GetFullPath(paths.PetExePath);
                string cli = FindCodexCli(paths);
                if (string.IsNullOrEmpty(cli))
                    return new IntegrationResult { Ok = false, Message = "未找到 Codex CLI / Codex Desktop（codex.exe），请先安装 Codex。" };

                Dictionary<string, string> env = new Dictionary<string, string> { { "CODEX_HOME", paths.CodexHomeDir } };
                string listOut, listErr;
                int listCode = RunProcess(cli, "mcp list --json", env, 15000, out listOut, out listErr);
                if (listCode != 0)
                    return new IntegrationResult { Ok = false, Message = "读取 Codex MCP 列表失败：" + (string.IsNullOrWhiteSpace(listErr) ? listOut : listErr).Trim() };

                bool needRemove = false;
                JavaScriptSerializer ser = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
                List<object> servers = AsList(ser.DeserializeObject(listOut));
                if (servers != null)
                {
                    foreach (object item in servers)
                    {
                        Dictionary<string, object> s = AsDict(item);
                        if (s == null || GetString(s, "name") != "clawdpet") continue;
                        Dictionary<string, object> tr = AsDict(s.ContainsKey("transport") ? s["transport"] : null);
                        if (tr == null || !IsOurDesktopMcp(tr, "--codex-mcp"))
                            return new IntegrationResult { Ok = false, Message = "Codex 中已存在同名但非 ClawdPet 的 clawdpet MCP 服务，已停止修改。" };
                        if (SamePath(GetString(tr, "command"), pet))
                        {
                            object en;
                            bool disabled = s.TryGetValue("enabled", out en) && en is bool && !(bool)en;
                            if (disabled)
                                return new IntegrationResult { Ok = false, Message = "Codex 中 clawdpet 已配置但被禁用，请在 Codex 设置 → MCP 服务器中启用。" };
                            return new IntegrationResult { Ok = true, Message = "Codex MCP 已连接且路径一致。", NextStepHint = "新开对话即可使用 clawdpet 工具。" };
                        }
                        needRemove = true;
                        break;
                    }
                }

                string cfgPath = Path.Combine(paths.CodexHomeDir, "config.toml");
                string bak = null;
                if (File.Exists(cfgPath))
                {
                    bak = cfgPath + ".clawdpet-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-ffff", CultureInfo.InvariantCulture) + ".bak";
                    File.Copy(cfgPath, bak, false);
                }
                string o, e;
                if (needRemove) RunProcess(cli, "mcp remove clawdpet", env, 15000, out o, out e);
                int addCode = RunProcess(cli, "mcp add clawdpet -- " + QuoteArg(pet) + " --codex-mcp", env, 15000, out o, out e);
                if (addCode != 0)
                    return new IntegrationResult { Ok = false, BackupPath = bak, Message = "注册 Codex MCP 失败：" + (string.IsNullOrWhiteSpace(e) ? o : e).Trim() };

                return new IntegrationResult
                {
                    Ok = true,
                    BackupPath = bak,
                    Message = needRemove ? "已更新 Codex MCP 路径。" : "已成功注册 Codex MCP 服务 clawdpet。",
                    NextStepHint = "在 Codex「设置 → MCP 服务器」刷新或新开聊天后生效。"
                };
            }
            catch (Exception ex)
            {
                return new IntegrationResult { Ok = false, Message = "接入 Codex MCP 失败：" + ex.Message };
            }
        }

        public static IntegrationResult DisconnectCodexMcp(AgentPaths paths)
        {
            try
            {
                string cli = FindCodexCli(paths);
                if (string.IsNullOrEmpty(cli))
                    return new IntegrationResult { Ok = false, Message = "未找到 codex.exe，无法移除 MCP 配置。" };
                Dictionary<string, string> env = new Dictionary<string, string> { { "CODEX_HOME", paths.CodexHomeDir } };
                string listOut, listErr;
                if (RunProcess(cli, "mcp list --json", env, 15000, out listOut, out listErr) != 0)
                    return new IntegrationResult { Ok = false, Message = "读取 Codex MCP 配置失败。" };

                JavaScriptSerializer ser = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
                List<object> servers = AsList(ser.DeserializeObject(listOut));
                bool found = false;
                if (servers != null)
                {
                    foreach (object item in servers)
                    {
                        Dictionary<string, object> s = AsDict(item);
                        if (s == null || GetString(s, "name") != "clawdpet") continue;
                        Dictionary<string, object> tr = AsDict(s.ContainsKey("transport") ? s["transport"] : null);
                        if (tr == null || !IsOurDesktopMcp(tr, "--codex-mcp"))
                            return new IntegrationResult { Ok = false, Message = "同名服务并非 ClawdPet，已拒绝移除。" };
                        found = true;
                        break;
                    }
                }
                if (!found) return new IntegrationResult { Ok = true, Message = "Codex 中未发现 ClawdPet MCP 服务。" };

                string cfgPath = Path.Combine(paths.CodexHomeDir, "config.toml");
                string bak = null;
                if (File.Exists(cfgPath))
                {
                    bak = cfgPath + ".clawdpet-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-ffff", CultureInfo.InvariantCulture) + ".bak";
                    File.Copy(cfgPath, bak, false);
                }
                string o, e;
                int rc = RunProcess(cli, "mcp remove clawdpet", env, 15000, out o, out e);
                return new IntegrationResult
                {
                    Ok = rc == 0,
                    BackupPath = bak,
                    Message = rc == 0 ? "已移除 Codex MCP 服务 clawdpet。" : "移除 Codex MCP 失败：" + (string.IsNullOrWhiteSpace(e) ? o : e).Trim()
                };
            }
            catch (Exception ex)
            {
                return new IntegrationResult { Ok = false, Message = "移除 Codex MCP 失败：" + ex.Message };
            }
        }

        public static IntegrationResult ConnectCodexAll(AgentPaths paths)
        {
            IntegrationResult hr = ConnectCodexHooks(paths);
            IntegrationResult mr = ConnectCodexMcp(paths);
            if (hr.Ok && mr.Ok)
            {
                return new IntegrationResult
                {
                    Ok = true,
                    BackupPath = hr.BackupPath ?? mr.BackupPath,
                    Message = "已成功接入 Codex（10 项 Hooks + MCP）。",
                    NextStepHint = "请在 Codex 输入 /hooks 审阅信任 10 个 Hooks，并刷新 MCP 设置。"
                };
            }
            if (hr.Ok && !mr.Ok)
            {
                return new IntegrationResult
                {
                    Ok = true,
                    BackupPath = hr.BackupPath,
                    Message = "Hooks 已成功接入；MCP 提示：" + mr.Message,
                    NextStepHint = "输入 /hooks 信任 10 个 Hooks 后即可自动联动。"
                };
            }
            return hr.Ok ? mr : hr;
        }

        public static IntegrationResult DisconnectCodexAll(AgentPaths paths)
        {
            IntegrationResult hr = DisconnectCodexHooks(paths);
            IntegrationResult mr = DisconnectCodexMcp(paths);
            if (!hr.Ok && !mr.Ok) return hr;
            return new IntegrationResult
            {
                Ok = true,
                BackupPath = hr.BackupPath ?? mr.BackupPath,
                Message = mr.Ok ? "已解除 Codex Hooks 与 MCP 接入。" : "已移除 Hooks；MCP 提示：" + mr.Message
            };
        }

        // ------------------------------------------------------------------ Claude Code
        public static IntegrationResult ConnectClaudeCode(AgentPaths paths)
        {
            try
            {
                string pet = Path.GetFullPath(paths.PetExePath);
                string settingsPath = Path.Combine(paths.ClaudeCodeConfigDir, "settings.json");
                string before = ReadOrEmpty(settingsPath);
                Dictionary<string, object> root = AsDict(PrettyJson.ParseObject(before));
                Dictionary<string, object> hooks = EnsureDict(root, "hooks", true);

                foreach (string ev in ClaudeHookEvents)
                {
                    List<object> kept = new List<object>();
                    if (hooks.ContainsKey(ev))
                    {
                        List<object> groups = AsList(hooks[ev]);
                        if (groups != null)
                        {
                            foreach (object g in groups)
                            {
                                Dictionary<string, object> gd = AsDict(g);
                                if (gd == null || !gd.ContainsKey("hooks")) { kept.Add(g); continue; }
                                List<object> hs = AsList(gd["hooks"]);
                                List<object> rem = new List<object>();
                                if (hs != null)
                                {
                                    foreach (object h in hs)
                                    {
                                        Dictionary<string, object> hd = AsDict(h);
                                        if (hd != null && IsOurClaudeHookEntry(hd)) continue;
                                        rem.Add(h);
                                    }
                                }
                                if (rem.Count > 0)
                                {
                                    gd["hooks"] = rem.ToArray();
                                    kept.Add(gd);
                                }
                            }
                        }
                    }
                    Dictionary<string, object> nh = new Dictionary<string, object>(StringComparer.Ordinal);
                    nh["type"] = "command";
                    nh["command"] = pet;
                    nh["args"] = new object[] { "--claude-hook" };
                    nh["timeout"] = 3;
                    Dictionary<string, object> ng = new Dictionary<string, object>(StringComparer.Ordinal);
                    ng["hooks"] = new object[] { nh };
                    kept.Add(ng);
                    hooks[ev] = kept.ToArray();
                }

                string bak;
                bool changed = PrettyJson.AtomicWriteJson(settingsPath, before, root, out bak);
                string warn = "";
                object v1, v2;
                if ((root.TryGetValue("disableAllHooks", out v1) && v1 is bool && (bool)v1)
                    || (root.TryGetValue("allowManagedHooksOnly", out v2) && v2 is bool && (bool)v2))
                    warn = "（注意：现有配置限制了 Hooks，已原样保留该限制）";

                return new IntegrationResult
                {
                    Ok = true,
                    BackupPath = bak,
                    Message = (changed ? "已接入 Claude Code（10 项状态 Hooks）。" : "Claude Code Hooks 已是最新。") + warn,
                    NextStepHint = "重新打开终端 / VS Code / Desktop Code 页会话后生效。"
                };
            }
            catch (Exception ex)
            {
                return new IntegrationResult { Ok = false, Message = "接入 Claude Code 失败：" + ex.Message };
            }
        }

        public static IntegrationResult DisconnectClaudeCode(AgentPaths paths)
        {
            try
            {
                string settingsPath = Path.Combine(paths.ClaudeCodeConfigDir, "settings.json");
                if (!File.Exists(settingsPath))
                    return new IntegrationResult { Ok = true, Message = "未发现 Claude Code settings.json。" };

                string before = ReadOrEmpty(settingsPath);
                Dictionary<string, object> root = AsDict(PrettyJson.ParseObject(before));
                Dictionary<string, object> hooks = EnsureDict(root, "hooks", false);
                if (hooks == null)
                    return new IntegrationResult { Ok = true, Message = "未发现可移除的 Claude Code Hooks。" };

                foreach (string ev in ClaudeHookEvents)
                {
                    if (!hooks.ContainsKey(ev)) continue;
                    List<object> groups = AsList(hooks[ev]);
                    List<object> kept = new List<object>();
                    if (groups != null)
                    {
                        foreach (object g in groups)
                        {
                            Dictionary<string, object> gd = AsDict(g);
                            if (gd == null || !gd.ContainsKey("hooks")) { kept.Add(g); continue; }
                            List<object> hs = AsList(gd["hooks"]);
                            List<object> rem = new List<object>();
                            if (hs != null)
                            {
                                foreach (object h in hs)
                                {
                                    Dictionary<string, object> hd = AsDict(h);
                                    if (hd != null && IsOurClaudeHookEntry(hd)) continue;
                                    rem.Add(h);
                                }
                            }
                            if (rem.Count > 0)
                            {
                                gd["hooks"] = rem.ToArray();
                                kept.Add(gd);
                            }
                        }
                    }
                    if (kept.Count > 0) hooks[ev] = kept.ToArray();
                    else hooks.Remove(ev);
                }
                if (hooks.Count == 0) root.Remove("hooks");

                string bak;
                bool changed = PrettyJson.AtomicWriteJson(settingsPath, before, root, out bak);
                return new IntegrationResult
                {
                    Ok = true,
                    BackupPath = bak,
                    Message = changed ? "已移除 ClawdPet 的 Claude Code Hooks（已保留其他设置）。" : "未发现 ClawdPet Claude Code Hooks。"
                };
            }
            catch (Exception ex)
            {
                return new IntegrationResult { Ok = false, Message = "解除 Claude Code 接入失败：" + ex.Message };
            }
        }

        // ------------------------------------------------------------------ Claude Desktop (Chat)
        public static IntegrationResult ConnectClaudeDesktop(AgentPaths paths)
        {
            try
            {
                string pet = Path.GetFullPath(paths.PetExePath);
                string cfgPath = paths.ClaudeDesktopConfigPath;
                string before = ReadOrEmpty(cfgPath);
                Dictionary<string, object> root = AsDict(PrettyJson.ParseObject(before));
                Dictionary<string, object> servers = EnsureDict(root, "mcpServers", true);

                if (servers.ContainsKey("clawdpet"))
                {
                    Dictionary<string, object> existing = AsDict(servers["clawdpet"]);
                    if (existing != null && !IsOurDesktopMcp(existing, "--desktop-mcp"))
                        return new IntegrationResult { Ok = false, Message = "Claude Desktop 中已存在同名但非 ClawdPet 的 clawdpet 服务，已停止修改。" };
                }
                Dictionary<string, object> entry = new Dictionary<string, object>(StringComparer.Ordinal);
                entry["command"] = pet;
                entry["args"] = new object[] { "--desktop-mcp" };
                servers["clawdpet"] = entry;

                string bak;
                bool changed = PrettyJson.AtomicWriteJson(cfgPath, before, root, out bak);
                return new IntegrationResult
                {
                    Ok = true,
                    BackupPath = bak,
                    Message = changed ? "已注册 Claude Desktop 本地 MCP 服务 clawdpet。" : "Claude Desktop MCP 已是最新。",
                    NextStepHint = "完全退出（含托盘）并重启 Claude Desktop 后在聊天中即可调用。"
                };
            }
            catch (Exception ex)
            {
                return new IntegrationResult { Ok = false, Message = "接入 Claude Desktop 失败：" + ex.Message };
            }
        }

        public static IntegrationResult DisconnectClaudeDesktop(AgentPaths paths)
        {
            try
            {
                string cfgPath = paths.ClaudeDesktopConfigPath;
                if (!File.Exists(cfgPath))
                    return new IntegrationResult { Ok = true, Message = "未发现 Claude Desktop 配置文件。" };

                string before = ReadOrEmpty(cfgPath);
                Dictionary<string, object> root = AsDict(PrettyJson.ParseObject(before));
                Dictionary<string, object> servers = EnsureDict(root, "mcpServers", false);
                if (servers == null || !servers.ContainsKey("clawdpet"))
                    return new IntegrationResult { Ok = true, Message = "未发现可移除的 Claude Desktop MCP。" };

                Dictionary<string, object> existing = AsDict(servers["clawdpet"]);
                if (existing != null && !IsOurDesktopMcp(existing, "--desktop-mcp"))
                    return new IntegrationResult { Ok = false, Message = "同名服务并非 ClawdPet，已拒绝移除。" };

                servers.Remove("clawdpet");
                if (servers.Count == 0) root.Remove("mcpServers");

                string bak;
                bool changed = PrettyJson.AtomicWriteJson(cfgPath, before, root, out bak);
                return new IntegrationResult
                {
                    Ok = true,
                    BackupPath = bak,
                    Message = changed ? "已解除 Claude Desktop MCP 接入（已保留其他服务器）。" : "未发现 ClawdPet Claude Desktop MCP。"
                };
            }
            catch (Exception ex)
            {
                return new IntegrationResult { Ok = false, Message = "解除 Claude Desktop 接入失败：" + ex.Message };
            }
        }
    }
}
