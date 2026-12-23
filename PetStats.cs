// Persistent companionship stats and 10-level affection/XP progression.
// C# 5 / .NET Framework 4.x.
using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace ClawdPet
{
    class PetStats
    {
        public static readonly int[] LevelThresholds = new int[] { 0, 30, 80, 160, 280, 450, 680, 980, 1380, 1900 };
        public static readonly string[] LevelTitles = new string[]
        {
            "初见搭子",
            "桌面邻居",
            "摸鱼战友",
            "咖啡伙伴",
            "代码搭档",
            "默契知己",
            "深夜灯塔",
            "全栈挚友",
            "像素灵魂",
            "永恒伙伴"
        };

        readonly string filePath;
        double dirtySeconds;
        double minuteXpAccum;

        public double TotalSeconds;
        public string TodayDate = "";
        public double TodaySeconds;
        public int PetsCount;
        public int ClicksCount;
        public int CoffeeCount;
        public int ThrowsCount;
        public int BallsKicked;
        public int PomodorosDone;
        public int AiTasksDone;
        public int Xp;

        public PetStats() : this(Path.Combine(PetSettings.Dir, "stats.ini")) { }
        public PetStats(string path)
        {
            filePath = path;
            TodayDate = CurrentDate();
        }

        static string CurrentDate()
        {
            return DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        public int Level
        {
            get
            {
                int lvl = 1;
                for (int i = 0; i < LevelThresholds.Length; i++)
                    if (Xp >= LevelThresholds[i]) lvl = i + 1;
                return lvl;
            }
        }

        public string Title
        {
            get
            {
                int idx = Math.Max(0, Math.Min(LevelTitles.Length - 1, Level - 1));
                return LevelTitles[idx];
            }
        }

        public int NextLevelXp
        {
            get
            {
                int lvl = Level;
                if (lvl >= LevelThresholds.Length) return LevelThresholds[LevelThresholds.Length - 1];
                return LevelThresholds[lvl];
            }
        }

        public double Progress
        {
            get
            {
                int lvl = Level;
                if (lvl >= LevelThresholds.Length) return 1.0;
                int floor = LevelThresholds[lvl - 1];
                int ceil = LevelThresholds[lvl];
                if (ceil <= floor) return 1.0;
                double p = (Xp - floor) / (double)(ceil - floor);
                return Math.Max(0.0, Math.Min(1.0, p));
            }
        }

        public void EnsureToday()
        {
            string today = CurrentDate();
            if (TodayDate != today)
            {
                TodayDate = today;
                TodaySeconds = 0;
            }
        }

        public bool AddXp(int amount)
        {
            if (amount <= 0) return false;
            int before = Level;
            Xp += amount;
            return Level > before;
        }

        public bool RecordTick(double dt, bool idle)
        {
            if (dt <= 0) return false;
            EnsureToday();
            TotalSeconds += dt;
            if (!idle) TodaySeconds += dt;
            dirtySeconds += dt;
            bool leveled = false;
            if (!idle)
            {
                minuteXpAccum += dt;
                if (minuteXpAccum >= 180.0)   // +1 XP every 3 active minutes
                {
                    minuteXpAccum -= 180.0;
                    leveled = AddXp(1);
                }
            }
            if (dirtySeconds >= 30.0)
            {
                dirtySeconds = 0;
                Save();
            }
            return leveled;
        }

        public bool RecordPet() { PetsCount++; SaveSoon(); return AddXp(3); }
        public bool RecordClick() { ClicksCount++; SaveSoon(); return AddXp(1); }
        public bool RecordCoffee() { CoffeeCount++; SaveSoon(); return AddXp(5); }
        public bool RecordThrow() { ThrowsCount++; SaveSoon(); return AddXp(2); }
        public bool RecordBallKick() { BallsKicked++; SaveSoon(); return AddXp(2); }
        public bool RecordPomodoro() { PomodorosDone++; SaveSoon(); return AddXp(15); }
        public bool RecordAiDone() { AiTasksDone++; SaveSoon(); return AddXp(4); }

        void SaveSoon() { dirtySeconds = 25.0; }

        public static string FormatDuration(double seconds)
        {
            if (seconds < 0) seconds = 0;
            int totalMin = (int)Math.Floor(seconds / 60.0);
            int hours = totalMin / 60;
            int mins = totalMin % 60;
            if (hours > 0) return hours + "h " + mins + "m";
            return mins + "m";
        }

        public void Load()
        {
            try
            {
                if (!File.Exists(filePath)) { EnsureToday(); return; }
                string[] lines = File.ReadAllLines(filePath, Encoding.UTF8);
                foreach (string raw in lines)
                {
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = raw.Substring(0, eq).Trim();
                    string v = raw.Substring(eq + 1).Trim();
                    double d;
                    int n;
                    switch (k)
                    {
                        case "TotalSeconds":
                            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d >= 0) TotalSeconds = d;
                            break;
                        case "TodayDate":
                            TodayDate = v;
                            break;
                        case "TodaySeconds":
                            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d >= 0) TodaySeconds = d;
                            break;
                        case "PetsCount": if (int.TryParse(v, out n) && n >= 0) PetsCount = n; break;
                        case "ClicksCount": if (int.TryParse(v, out n) && n >= 0) ClicksCount = n; break;
                        case "CoffeeCount": if (int.TryParse(v, out n) && n >= 0) CoffeeCount = n; break;
                        case "ThrowsCount": if (int.TryParse(v, out n) && n >= 0) ThrowsCount = n; break;
                        case "BallsKicked": if (int.TryParse(v, out n) && n >= 0) BallsKicked = n; break;
                        case "PomodorosDone": if (int.TryParse(v, out n) && n >= 0) PomodorosDone = n; break;
                        case "AiTasksDone": if (int.TryParse(v, out n) && n >= 0) AiTasksDone = n; break;
                        case "Xp": if (int.TryParse(v, out n) && n >= 0) Xp = n; break;
                    }
                }
                EnsureToday();
            }
            catch (Exception ex) { Log.Error(ex); }
        }

        public void Save()
        {
            try
            {
                EnsureToday();
                string dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string content = string.Join(Environment.NewLine, new string[]
                {
                    "TotalSeconds=" + TotalSeconds.ToString("F1", CultureInfo.InvariantCulture),
                    "TodayDate=" + TodayDate,
                    "TodaySeconds=" + TodaySeconds.ToString("F1", CultureInfo.InvariantCulture),
                    "PetsCount=" + PetsCount,
                    "ClicksCount=" + ClicksCount,
                    "CoffeeCount=" + CoffeeCount,
                    "ThrowsCount=" + ThrowsCount,
                    "BallsKicked=" + BallsKicked,
                    "PomodorosDone=" + PomodorosDone,
                    "AiTasksDone=" + AiTasksDone,
                    "Xp=" + Xp
                });
                string temp = filePath + ".tmp";
                File.WriteAllText(temp, content, Encoding.UTF8);
                if (File.Exists(filePath)) File.Replace(temp, filePath, null);
                else File.Move(temp, filePath);
            }
            catch (Exception ex) { Log.Error(ex); }
        }
    }
}
