using System;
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

            Console.WriteLine("SUCCESS: " + checks + " v2 feature checks");
            return 0;
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch (Exception) { }
        }
    }
}
