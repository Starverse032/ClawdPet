using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using ClawdPet;

class FeatureTests
{
    static int checks;
    static void Check(bool value, string name)
    {
        if (!value) throw new Exception("FAIL: " + name);
        checks++;
        Console.WriteLine("PASS " + name);
    }

    static int Main(string[] args)
    {
        string tempDir = Path.Combine(args.Length > 0 ? args[0] : Path.GetTempPath(), "feature-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            // 1. Skins & Themes
            Check(Skins.All.Length == 7, "7 skin palettes defined");
            Check(Skins.Get(PetSkin.Classic).Body == Color.FromArgb(215, 119, 87), "Classic skin keeps original #D77757");
            Check(Skins.Get(PetSkin.Obsidian).Eye == Color.FromArgb(255, 184, 108), "Obsidian skin uses warm amber eyes");
            Check(Accessories.Names.Length == 8, "8 accessories defined");
            UiPalette light = ThemeHelper.GetPalette(UiThemeMode.Light);
            UiPalette dark = ThemeHelper.GetPalette(UiThemeMode.Dark);
            Check(!light.IsDark && dark.IsDark, "Light and Dark palettes distinct");
            Check(ThemeHelper.BrandColor("antigravity") == Color.FromArgb(91, 140, 255), "Antigravity brand color");
            Check(ThemeHelper.BrandColor("chatgpt") == Color.FromArgb(16, 163, 127), "ChatGPT brand color");
            Check(ThemeHelper.BrandColor("claude") == Color.FromArgb(215, 119, 87), "Claude brand color");

            // 2. SoundFx WAV synthesis
            foreach (SoundKind k in Enum.GetValues(typeof(SoundKind)))
            {
                byte[] wav = SoundFx.GetWav(k);
                Check(wav != null && wav.Length > 44 && wav[0] == 'R' && wav[1] == 'I' && wav[2] == 'F' && wav[3] == 'F',
                    "WAV header valid for " + k);
            }

            // 3. PetStats & leveling & persistence
            string statsPath = Path.Combine(tempDir, "stats.ini");
            PetStats st = new PetStats(statsPath);
            Check(st.Level == 1 && st.Xp == 0, "stats starts at Lv.1");
            bool up = st.AddXp(35);
            Check(up && st.Level == 2, "adding XP levels up to Lv.2");
            st.RecordPet();
            st.RecordCoffee();
            st.RecordPomodoro();
            st.RecordAiDone();
            st.RecordTick(120, false);
            st.Save();

            PetStats st2 = new PetStats(statsPath);
            st2.Load();
            Check(st2.PetsCount == 1 && st2.CoffeeCount == 1 && st2.PomodorosDone == 1 && st2.AiTasksDone == 1,
                "stats persisted and loaded cleanly");
            Check(st2.TodaySeconds >= 119 && st2.TotalSeconds >= 119, "active duration persisted");
            Check(st2.Xp == st.Xp && st2.Level == st.Level, "XP and level persisted");

            // 4. PomodoroTimer state machine
            PomodoroTimer pm = new PomodoroTimer();
            Check(pm.State == PomoState.Idle, "pomodoro starts idle");
            pm.StartFocus(10);
            Check(pm.State == PomoState.Focus && pm.FormatRemaining() == "10:00", "focus starts at 10:00");
            pm.TogglePause();
            Check(pm.State == PomoState.Paused, "pomodoro pauses");
            Check(pm.Tick(100) == PomoEvent.None, "paused timer does not advance");
            pm.TogglePause();
            Check(pm.State == PomoState.Focus, "pomodoro resumes");
            Check(pm.Tick(305) == PomoEvent.FiveMinLeft, "5-minute warning fires");
            Check(pm.Tick(300) == PomoEvent.FocusCompleted && pm.State == PomoState.Idle, "focus completes cleanly");
            pm.StartBreak(5);
            Check(pm.State == PomoState.Break && pm.Tick(301) == PomoEvent.BreakCompleted, "break completes cleanly");

            // 5. AntigravityHooks parsing, privacy & lifecycle
            ClaudeEvent agStart = AntigravityHooks.Parse(
                "{\"conversationId\":\"11111111-2222-3333-4444-555555555555\",\"prompt\":\"TOP_SECRET_PROMPT\"}",
                "PreInvocation");
            Check(agStart != null && agStart.Source == AntigravityHooks.Source && agStart.Event == "PreInvocation",
                "Antigravity PreInvocation parsed");
            Check(agStart.Session == "antigravity-hook:11111111-2222-3333-4444-555555555555", "Antigravity session scoped");

            ClaudeEvent agTool = AntigravityHooks.Parse(
                "{\"conversationId\":\"11111111-2222-3333-4444-555555555555\",\"tool_name\":\"edit_file\",\"tool_input\":\"SECRET_CODE\"}",
                "PreToolUse");
            Check(agTool != null && agTool.Tool == "edit_file", "Antigravity PreToolUse parsed");

            ClaudeLink link = new ClaudeLink(tempDir);
            link.Accept(agStart);
            link.Select(new DateTime(agStart.Ticks, DateTimeKind.Utc));
            Check(link.Current != null && link.Current.Thinking && link.Current.Brand == "antigravity",
                "Antigravity working state active");

            link.Accept(agTool);
            link.Select(new DateTime(agTool.Ticks, DateTimeKind.Utc));
            Check(link.Current != null && link.Current.Text.Contains("写代码"), "Antigravity edit_file shows writing text");

            ClaudeEvent agAsk = AntigravityHooks.Parse(
                "{\"conversationId\":\"11111111-2222-3333-4444-555555555555\",\"tool_name\":\"ask_question\"}",
                "PreToolUse");
            link.Accept(agAsk);
            link.Select(new DateTime(agAsk.Ticks, DateTimeKind.Utc));
            Check(link.Current != null && link.Current.Kind == "waiting", "Antigravity ask_question enters waiting");

            ClaudeEvent agStopPartial = AntigravityHooks.Parse(
                "{\"conversationId\":\"11111111-2222-3333-4444-555555555555\",\"fullyIdle\":false,\"terminationReason\":\"model_stop\"}",
                "Stop");
            link.Accept(agStopPartial);
            link.Select(new DateTime(agStopPartial.Ticks, DateTimeKind.Utc));
            Check(link.Current != null && link.Current.Active, "Antigravity partial Stop keeps active");

            ClaudeEvent agStopDone = AntigravityHooks.Parse(
                "{\"conversationId\":\"11111111-2222-3333-4444-555555555555\",\"fullyIdle\":true,\"terminationReason\":\"model_stop\"}",
                "Stop");
            link.Accept(agStopDone);
            link.Select(new DateTime(agStopDone.Ticks, DateTimeKind.Utc));
            Check(link.Current != null && link.Current.Kind == "done" && link.Current.Text.Contains("Antigravity"),
                "Antigravity Stop model_stop shows done");

            // 6. PetSettings v2 & v1 compatibility
            string oldIni = Path.Combine(tempDir, "old.ini");
            File.WriteAllText(oldIni, "Size=4\r\nFollow=1\r\nQuiet=0\r\nWalkOnWindows=1\r\nHideFullscreen=1\r\nReminders=1\r\nClaudeEnabled=1\r\n", Encoding.UTF8);
            PetSettings v1 = PetSettings.LoadFrom(oldIni);
            Check(v1.Size == 4 && v1.Follow && v1.Skin == PetSkin.Classic && v1.OpacityPercent == 100 && v1.RemindMinutes == 45,
                "v1 settings.ini loads safely with v2 defaults");

            string newIni = Path.Combine(tempDir, "new.ini");
            v1.Skin = PetSkin.Obsidian;
            v1.Accessory = PetAccessory.Crown;
            v1.Theme = UiThemeMode.Dark;
            v1.OpacityPercent = 85;
            v1.RemindMinutes = 30;
            v1.SoundEnabled = true;
            v1.GhostMode = true;
            v1.SaveTo(newIni);
            PetSettings v2 = PetSettings.LoadFrom(newIni);
            Check(v2.Skin == PetSkin.Obsidian && v2.Accessory == PetAccessory.Crown && v2.Theme == UiThemeMode.Dark
                && v2.OpacityPercent == 85 && v2.RemindMinutes == 30 && v2.SoundEnabled && v2.GhostMode,
                "v2 settings roundtrip preserved");

            // 7. SafeTrayText truncation <= 63 chars
            string longText = new string('A', 120);
            string safe = PetContext.SafeTrayText(longText);
            Check(safe.Length <= 63 && safe.EndsWith("…"), "SafeTrayText truncates safely <= 63 chars");
            Check(PetContext.SafeTrayText("hello") == "hello", "SafeTrayText keeps short text unchanged");

            // 8. PrettyJson roundtrip
            string sampleJson = "{\"name\":\"你好世界\",\"path\":\"C:\\\\Program Files\\\\ClawdPet.exe\",\"arr\":[1,true,null,\"a\\\"b\"],\"empty\":[]}";
            object parsed = PrettyJson.ParseObject(sampleJson);
            string pretty = PrettyJson.Serialize(parsed);
            Check(pretty.Contains("你好世界") && !pretty.Contains("\\u4f60"), "PrettyJson preserves UTF-8 Chinese");
            Check(pretty.Contains("\n  \"name\""), "PrettyJson formats with 2-space indentation");
            object reparsed = PrettyJson.ParseObject(pretty);
            Check(PrettyJson.Serialize(reparsed) == pretty, "PrettyJson roundtrip stable");

            // 9. Native AgentIntegrations (isolated temp dirs)
            string fakeOldExe = Path.Combine(tempDir, "old dir", "ClawdPet.exe");
            string fakeNewExe = Path.Combine(tempDir, "new dir", "ClawdPet.exe");
            AgentPaths pathsOld = new AgentPaths
            {
                PetExePath = fakeOldExe,
                AntigravityConfigDir = Path.Combine(tempDir, "ag"),
                CodexHomeDir = Path.Combine(tempDir, "codex"),
                ClaudeCodeConfigDir = Path.Combine(tempDir, "cc"),
                ClaudeDesktopConfigPath = Path.Combine(tempDir, "cd", "claude_desktop_config.json")
            };
            AgentPaths pathsNew = new AgentPaths
            {
                PetExePath = fakeNewExe,
                AntigravityConfigDir = pathsOld.AntigravityConfigDir,
                CodexHomeDir = pathsOld.CodexHomeDir,
                ClaudeCodeConfigDir = pathsOld.ClaudeCodeConfigDir,
                ClaudeDesktopConfigPath = pathsOld.ClaudeDesktopConfigPath
            };

            // Seed unrelated entries across all configs
            Directory.CreateDirectory(pathsOld.AntigravityConfigDir);
            File.WriteAllText(Path.Combine(pathsOld.AntigravityConfigDir, "mcp_config.json"),
                "{\"mcpServers\":{\"keep\":{\"command\":\"keep.exe\"}}}", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(pathsOld.AntigravityConfigDir, "hooks.json"),
                "{\"other-hook\":{\"Stop\":[]}}", new UTF8Encoding(false));

            Directory.CreateDirectory(pathsOld.ClaudeCodeConfigDir);
            File.WriteAllText(Path.Combine(pathsOld.ClaudeCodeConfigDir, "settings.json"),
                "{\"model\":\"keep-model\",\"hooks\":{\"Stop\":[{\"hooks\":[{\"type\":\"command\",\"command\":\"echo keep\"}]}]}}", new UTF8Encoding(false));

            Directory.CreateDirectory(Path.GetDirectoryName(pathsOld.ClaudeDesktopConfigPath));
            File.WriteAllText(pathsOld.ClaudeDesktopConfigPath,
                "{\"mcpServers\":{\"other\":{\"command\":\"other.exe\"}}}", new UTF8Encoding(false));

            Directory.CreateDirectory(pathsOld.CodexHomeDir);
            File.WriteAllText(Path.Combine(pathsOld.CodexHomeDir, "hooks.json"),
                "{\"description\":\"keep\",\"hooks\":{\"Stop\":[{\"matcher\":\"keep\",\"hooks\":[{\"type\":\"command\",\"command\":\"echo keep\"}]}]}}", new UTF8Encoding(false));

            // Antigravity connect -> detect connected -> detect outdated on new exe -> upgrade -> disconnect
            Check(AgentIntegrations.ConnectAntigravity(pathsOld).Ok, "Antigravity native connect");
            AgentStatus agSt1 = AgentIntegrations.DetectAntigravity(pathsOld);
            Check(agSt1.State == AgentStatusKind.Connected, "Antigravity detected Connected (got " + agSt1.State + ": " + agSt1.DetailLine + ")");
            AgentStatus agSt2 = AgentIntegrations.DetectAntigravity(pathsNew);
            Check(agSt2.State == AgentStatusKind.NeedsUpdate, "Antigravity detected NeedsUpdate for new exe (got " + agSt2.State + ")");
            Check(AgentIntegrations.ConnectAntigravity(pathsNew).Ok, "Antigravity smooth upgrade");
            AgentStatus agSt3 = AgentIntegrations.DetectAntigravity(pathsNew);
            Check(agSt3.State == AgentStatusKind.Connected, "Antigravity upgraded Connected (got " + agSt3.State + ")");
            Check(AgentIntegrations.DisconnectAntigravity(pathsNew).Ok, "Antigravity disconnect");
            string agMcpAfter = File.ReadAllText(Path.Combine(pathsNew.AntigravityConfigDir, "mcp_config.json"), Encoding.UTF8);
            string agHooksAfter = File.ReadAllText(Path.Combine(pathsNew.AntigravityConfigDir, "hooks.json"), Encoding.UTF8);
            Check(agMcpAfter.Contains("keep.exe") && !agMcpAfter.Contains("clawdpet"), "Antigravity disconnect preserves other MCP");
            Check(agHooksAfter.Contains("other-hook") && !agHooksAfter.Contains("clawdpet-lifecycle"), "Antigravity disconnect preserves other hooks");

            // Claude Code connect -> detect -> upgrade -> disconnect
            Check(AgentIntegrations.ConnectClaudeCode(pathsOld).Ok, "Claude Code native connect");
            Check(AgentIntegrations.DetectClaudeCode(pathsOld).State == AgentStatusKind.Connected, "Claude Code detected Connected");
            Check(AgentIntegrations.DetectClaudeCode(pathsNew).State == AgentStatusKind.NeedsUpdate, "Claude Code detected NeedsUpdate");
            Check(AgentIntegrations.ConnectClaudeCode(pathsNew).Ok, "Claude Code upgrade");
            Check(AgentIntegrations.DisconnectClaudeCode(pathsNew).Ok, "Claude Code disconnect");
            string ccAfter = File.ReadAllText(Path.Combine(pathsNew.ClaudeCodeConfigDir, "settings.json"), Encoding.UTF8);
            Check(ccAfter.Contains("keep-model") && ccAfter.Contains("echo keep") && !ccAfter.Contains("--claude-hook"), "Claude Code disconnect preserves model and hooks");

            // Claude Desktop connect -> detect -> conflict rejection -> disconnect
            Check(AgentIntegrations.ConnectClaudeDesktop(pathsOld).Ok, "Claude Desktop native connect");
            Check(AgentIntegrations.DetectClaudeDesktop(pathsOld).State == AgentStatusKind.Connected, "Claude Desktop detected Connected");
            Check(AgentIntegrations.DisconnectClaudeDesktop(pathsOld).Ok, "Claude Desktop disconnect");
            string cdAfter = File.ReadAllText(pathsOld.ClaudeDesktopConfigPath, Encoding.UTF8);
            Check(cdAfter.Contains("other.exe") && !cdAfter.Contains("clawdpet"), "Claude Desktop disconnect preserves other MCP");

            File.WriteAllText(pathsOld.ClaudeDesktopConfigPath,
                "{\"mcpServers\":{\"clawdpet\":{\"command\":\"foreign.exe\",\"args\":[\"--other\"]}}}", new UTF8Encoding(false));
            Check(!AgentIntegrations.ConnectClaudeDesktop(pathsOld).Ok, "Claude Desktop rejects foreign同名 clawdpet");

            // Codex Hooks direct single-file command connect -> upgrade legacy -> detect -> disconnect
            File.WriteAllText(Path.Combine(pathsOld.CodexHomeDir, "hooks.json"),
                "{\"description\":\"keep\",\"hooks\":{\"Stop\":[{\"matcher\":\"keep\",\"hooks\":[{\"type\":\"command\",\"command\":\"echo keep\"}]},{\"hooks\":[{\"type\":\"command\",\"command\":\"powershell.exe -File Invoke-CodexHook.ps1\"}]}]}}", new UTF8Encoding(false));
            Check(AgentIntegrations.ConnectCodexHooks(pathsNew).Ok, "Codex direct single-file hooks connect");
            string cxJson = File.ReadAllText(Path.Combine(pathsNew.CodexHomeDir, "hooks.json"), Encoding.UTF8);
            Check(!cxJson.Contains("Invoke-CodexHook.ps1") && cxJson.Contains("--codex-hook") && cxJson.Contains("echo keep"),
                "Codex hooks replaced legacy ps1 adapter and preserved user hooks");
            Check(cxJson.Contains("& '") && !cxJson.Contains("\"commandWindows\": \"\\\""),
                "Codex hooks with spaces use PowerShell call operator '&'");
            Check(AgentIntegrations.DetectCodex(pathsNew).HooksConnected, "Codex hooks detected Connected");
            Check(AgentIntegrations.DetectCodex(pathsNew).State == AgentStatusKind.Partial,
                "Codex hooks with valid format are not flagged NeedsUpdate (got " + AgentIntegrations.DetectCodex(pathsNew).State + ")");

            // Safe bare path (no spaces/special chars) should emit unquoted bare path
            string safeCodexDir = Path.Combine(tempDir, "codex-safe");
            AgentPaths pathsSafe = new AgentPaths
            {
                PetExePath = @"C:\ClawdPetTest\ClawdPet.exe",
                CodexHomeDir = safeCodexDir
            };
            // Seed legacy double-quoted command -> must be detected as NeedsUpdate
            Directory.CreateDirectory(safeCodexDir);
            string legacyQuoted = "\\\"C:\\\\ClawdPetTest\\\\ClawdPet.exe\\\" --codex-hook";
            StringBuilder legacySb = new StringBuilder();
            legacySb.Append("{\"hooks\":{");
            string[] cxEvs = { "SessionStart", "UserPromptSubmit", "PreToolUse", "PermissionRequest", "PostToolUse", "PreCompact", "PostCompact", "Stop", "Interrupt", "SessionEnd" };
            for (int ei = 0; ei < cxEvs.Length; ei++)
            {
                if (ei > 0) legacySb.Append(',');
                legacySb.Append("\"" + cxEvs[ei] + "\":[{\"hooks\":[{\"type\":\"command\",\"command\":\"" + legacyQuoted + "\",\"commandWindows\":\"" + legacyQuoted + "\",\"timeout\":3}]}]");
            }
            legacySb.Append("}}");
            File.WriteAllText(Path.Combine(safeCodexDir, "hooks.json"), legacySb.ToString(), new UTF8Encoding(false));
            AgentStatus cxOldQuoted = AgentIntegrations.DetectCodex(pathsSafe);
            Check(cxOldQuoted.State == AgentStatusKind.NeedsUpdate, "Legacy double-quoted Codex hook detected NeedsUpdate (got " + cxOldQuoted.State + ")");
            Check(AgentIntegrations.ConnectCodexHooks(pathsSafe).Ok, "Upgrade legacy double-quoted Codex hooks");
            string cxSafeJson = File.ReadAllText(Path.Combine(safeCodexDir, "hooks.json"), Encoding.UTF8);
            Check(cxSafeJson.Contains("\"commandWindows\": \"C:\\\\ClawdPetTest\\\\ClawdPet.exe --codex-hook\""),
                "Safe bare path emits unquoted Codex hook command");
            AgentStatus cxSafeSt = AgentIntegrations.DetectCodex(pathsSafe);
            Check(cxSafeSt.HooksConnected && cxSafeSt.State == AgentStatusKind.Partial,
                "Upgraded safe Codex hooks are current (got " + cxSafeSt.State + ")");

            Check(AgentIntegrations.DisconnectCodexHooks(pathsNew).Ok, "Codex hooks disconnect");
            string cxAfter = File.ReadAllText(Path.Combine(pathsNew.CodexHomeDir, "hooks.json"), Encoding.UTF8);
            Check(cxAfter.Contains("echo keep") && !cxAfter.Contains("--codex-hook"), "Codex hooks disconnect preserves user hooks");

            // 10. CodexSessionWatcher unit tests (zero-config read-only metadata tailer)
            string watchRoot = Path.Combine(tempDir, "codex-sessions");
            Directory.CreateDirectory(watchRoot);
            DateTime baseUtc = DateTime.UtcNow;
            string mainId = "01a2b1bb-1629-7c53-a64a-9e5ed800dc02";
            string turnA = "01a2b1bb-16b4-7c83-8e81-70dc48e129bd";
            string turnB = "01a2b1bb-16b4-7c83-8e81-70dc48e129be";
            string mainFile = Path.Combine(watchRoot, "rollout-2026-12-26T17-00-00-" + mainId + ".jsonl");
            string metaMain = "{\"timestamp\":\"2026-12-26T09:00:00Z\",\"type\":\"session_meta\",\"payload\":{\"id\":\"" + mainId + "\",\"parent_thread_id\":null,\"source\":\"vscode\"}}\n";
            string histDone = "{\"timestamp\":\"2026-12-26T09:00:01Z\",\"ordinal\":1,\"type\":\"event_msg\",\"payload\":{\"type\":\"task_started\",\"turn_id\":\"01a2b1bb-0000-0000-0000-000000000001\"}}\n";
            File.WriteAllText(mainFile, metaMain + histDone, new UTF8Encoding(false));

            CodexSessionWatcher watcher = new CodexSessionWatcher(watchRoot, baseUtc);
            System.Collections.Generic.List<ClaudeEvent> ev0 = watcher.ScanOnce(baseUtc);
            Check(ev0.Count == 0, "CodexSessionWatcher does not replay pre-existing history");

            // Append task_started
            string startA = "{\"timestamp\":\"2026-12-26T09:00:02Z\",\"ordinal\":2,\"type\":\"event_msg\",\"payload\":{\"type\":\"task_started\",\"turn_id\":\"" + turnA + "\",\"prompt\":\"PRIVATE_PROMPT\"}}\n";
            File.AppendAllText(mainFile, startA, new UTF8Encoding(false));
            System.Collections.Generic.List<ClaudeEvent> ev1 = watcher.ScanOnce(baseUtc.AddSeconds(1));
            Check(ev1.Count == 1 && ev1[0].Event == "UserPromptSubmit" && ev1[0].Turn == turnA && ev1[0].Session == "codex-hook:" + mainId,
                "CodexSessionWatcher detects task_started");

            // Append partial task_complete (no trailing newline) -> waits
            string completeA = "{\"timestamp\":\"2026-12-26T09:00:03Z\",\"ordinal\":3,\"type\":\"event_msg\",\"payload\":{\"type\":\"task_complete\",\"turn_id\":\"" + turnA + "\",\"last_agent_message\":\"PRIVATE_REPLY_" + new string('x', 5000) + "\"}}";
            File.AppendAllText(mainFile, completeA, new UTF8Encoding(false));
            Check(watcher.ScanOnce(baseUtc.AddSeconds(2)).Count == 0, "CodexSessionWatcher waits for newline on partial line");

            // Finish line with newline -> emits Stop without PRIVATE content
            File.AppendAllText(mainFile, "\n", new UTF8Encoding(false));
            System.Collections.Generic.List<ClaudeEvent> ev2 = watcher.ScanOnce(baseUtc.AddSeconds(3));
            Check(ev2.Count == 1 && ev2[0].Event == "Stop" && ev2[0].Turn == turnA, "CodexSessionWatcher emits Stop after newline");
            string serializedEv2 = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(ev2[0]);
            Check(!serializedEv2.Contains("PRIVATE_"), "CodexSessionWatcher retains no private prompt or reply");

            // Append turn_aborted -> emits Interrupt
            string abortB = "{\"timestamp\":\"2026-12-26T09:00:04Z\",\"ordinal\":4,\"type\":\"event_msg\",\"payload\":{\"type\":\"turn_aborted\",\"turn_id\":\"" + turnB + "\",\"reason\":\"interrupted\"}}\n";
            File.AppendAllText(mainFile, abortB, new UTF8Encoding(false));
            System.Collections.Generic.List<ClaudeEvent> ev3 = watcher.ScanOnce(baseUtc.AddSeconds(4));
            Check(ev3.Count == 1 && ev3[0].Event == "Interrupt" && ev3[0].Turn == turnB, "CodexSessionWatcher detects turn_aborted");

            // Subagent files must be ignored (both parent_thread_id and source.subagent)
            string subId1 = "01a2b1bc-5f6e-72d0-b8d2-15fcc7234570";
            string subFile1 = Path.Combine(watchRoot, "rollout-2026-12-26T17-01-00-" + subId1 + ".jsonl");
            File.WriteAllText(subFile1,
                "{\"type\":\"session_meta\",\"payload\":{\"id\":\"" + subId1 + "\",\"parent_thread_id\":\"" + mainId + "\"}}\n"
                + "{\"type\":\"event_msg\",\"payload\":{\"type\":\"task_started\",\"turn_id\":\"" + turnB + "\"}}\n",
                new UTF8Encoding(false));
            string subId2 = "01a2b1bc-8ce9-7bc2-a722-98f22425c1e1";
            string subFile2 = Path.Combine(watchRoot, "rollout-2026-12-26T17-02-00-" + subId2 + ".jsonl");
            File.WriteAllText(subFile2,
                "{\"type\":\"session_meta\",\"payload\":{\"id\":\"" + subId2 + "\",\"source\":{\"subagent\":{\"other\":\"guardian\"}}}}\n"
                + "{\"type\":\"event_msg\",\"payload\":{\"type\":\"task_started\",\"turn_id\":\"" + turnB + "\"}}\n",
                new UTF8Encoding(false));
            Check(watcher.ScanOnce(baseUtc.AddSeconds(5)).Count == 0, "CodexSessionWatcher ignores subagent rollouts");

            // Brand new main session created after startUtc reads from offset 0
            string mainId2 = "01a2b1bb-9999-7c53-a64a-9e5ed800dc09";
            string mainFile2 = Path.Combine(watchRoot, "rollout-2026-12-26T17-03-00-" + mainId2 + ".jsonl");
            File.WriteAllText(mainFile2,
                "{\"type\":\"session_meta\",\"payload\":{\"id\":\"" + mainId2 + "\",\"parent_thread_id\":null,\"source\":\"vscode\"}}\n"
                + "{\"type\":\"event_msg\",\"payload\":{\"type\":\"task_started\",\"turn_id\":\"" + turnB + "\"}}\n",
                new UTF8Encoding(false));
            System.Collections.Generic.List<ClaudeEvent> ev4 = watcher.ScanOnce(baseUtc.AddSeconds(6));
            Check(ev4.Count == 1 && ev4[0].Event == "UserPromptSubmit" && ev4[0].Session == "codex-hook:" + mainId2,
                "CodexSessionWatcher captures brand-new main session from offset 0");

            // Dedupe between native Hooks and CodexSessionWatcher for same turn_id
            ClaudeLink dedupeLink = new ClaudeLink(Path.Combine(tempDir, "dedupe-bridge"));
            long dt = baseUtc.Ticks;
            dedupeLink.Accept(new ClaudeEvent { Source = CodexHooks.Source, Session = "codex-hook:" + mainId, Turn = turnA, Event = "PreToolUse", Tool = "exec", Ticks = dt });
            dedupeLink.Select(new DateTime(dt));
            Check(dedupeLink.Current != null && dedupeLink.Current.Event == "PreToolUse" && dedupeLink.Current.Thinking && dedupeLink.Current.Text.StartsWith("ChatGPT · "),
                "PreToolUse with exec tool keeps active ChatGPT working state");
            dedupeLink.Accept(new ClaudeEvent { Source = CodexHooks.Source, Session = "codex-hook:" + mainId, Turn = turnA, Event = "UserPromptSubmit", Ticks = dt + 10 });
            dedupeLink.Select(new DateTime(dt + 10));
            Check(dedupeLink.Current != null && dedupeLink.Current.Event == "PreToolUse",
                "Duplicate UserPromptSubmit for same turn does not overwrite PreToolUse");
            dedupeLink.Accept(new ClaudeEvent { Source = CodexHooks.Source, Session = "codex-hook:" + mainId, Turn = turnA, Event = "PermissionRequest", Ticks = dt + 20 });
            dedupeLink.Accept(new ClaudeEvent { Source = CodexHooks.Source, Session = "codex-hook:" + mainId, Turn = turnA, Event = "UserPromptSubmit", Ticks = dt + 30 });
            dedupeLink.Select(new DateTime(dt + 30));
            Check(dedupeLink.Current != null && dedupeLink.Current.Kind == "waiting",
                "Duplicate UserPromptSubmit for same turn does not overwrite PermissionRequest");
            dedupeLink.Accept(new ClaudeEvent { Source = CodexHooks.Source, Session = "codex-hook:" + mainId, Turn = turnA, Event = "Stop", Ticks = dt + 40 });
            dedupeLink.Accept(new ClaudeEvent { Source = CodexHooks.Source, Session = "codex-hook:" + mainId, Turn = turnA, Event = "UserPromptSubmit", Ticks = dt + 50 });
            dedupeLink.Select(new DateTime(dt + 50));
            Check(dedupeLink.Current != null && dedupeLink.Current.Kind == "done",
                "Late UserPromptSubmit for same turn cannot revive completed turn");

            Console.WriteLine("SUCCESS: " + checks + " v2.1.1 feature & integration checks");
            return 0;
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch (Exception) { }
        }
    }
}
