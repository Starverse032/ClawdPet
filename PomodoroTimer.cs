// Built-in Pomodoro focus & break timer engine.
// C# 5 / .NET Framework 4.x.
using System;

namespace ClawdPet
{
    enum PomoState
    {
        Idle,
        Focus,
        Break,
        Paused
    }

    enum PomoEvent
    {
        None,
        FiveMinLeft,
        FocusCompleted,
        BreakCompleted
    }

    class PomodoroTimer
    {
        PomoState state = PomoState.Idle;
        PomoState resumeState = PomoState.Focus;
        double totalSeconds;
        double remainingSeconds;
        bool warnedFiveMin;
        public int DefaultFocusMinutes = 25;
        public int DefaultBreakMinutes = 5;

        public PomoState State { get { return state; } }
        public PomoState ActiveMode { get { return state == PomoState.Paused ? resumeState : state; } }
        public double TotalSeconds { get { return totalSeconds; } }
        public double RemainingSeconds { get { return remainingSeconds; } }
        public bool IsRunning { get { return state == PomoState.Focus || state == PomoState.Break; } }
        public bool IsActive { get { return state != PomoState.Idle; } }

        public double Progress
        {
            get
            {
                if (totalSeconds <= 0.001) return 0.0;
                double p = 1.0 - (remainingSeconds / totalSeconds);
                return Math.Max(0.0, Math.Min(1.0, p));
            }
        }

        public void StartFocus(int minutes)
        {
            int m = Math.Max(1, Math.Min(180, minutes));
            DefaultFocusMinutes = m;
            totalSeconds = m * 60.0;
            remainingSeconds = totalSeconds;
            state = PomoState.Focus;
            resumeState = PomoState.Focus;
            warnedFiveMin = m <= 5;
        }

        public void StartBreak(int minutes)
        {
            int m = Math.Max(1, Math.Min(60, minutes));
            DefaultBreakMinutes = m;
            totalSeconds = m * 60.0;
            remainingSeconds = totalSeconds;
            state = PomoState.Break;
            resumeState = PomoState.Break;
            warnedFiveMin = true;
        }

        public void TogglePause()
        {
            if (state == PomoState.Focus || state == PomoState.Break)
            {
                resumeState = state;
                state = PomoState.Paused;
            }
            else if (state == PomoState.Paused)
            {
                state = resumeState;
            }
        }

        public void Reset()
        {
            state = PomoState.Idle;
            totalSeconds = 0;
            remainingSeconds = 0;
            warnedFiveMin = false;
        }

        public PomoEvent Tick(double dt)
        {
            if (!IsRunning || dt <= 0) return PomoEvent.None;
            remainingSeconds -= dt;
            if (state == PomoState.Focus && !warnedFiveMin && remainingSeconds <= 300.0 && remainingSeconds > 0.0)
            {
                warnedFiveMin = true;
                return PomoEvent.FiveMinLeft;
            }
            if (remainingSeconds <= 0.0)
            {
                PomoState finished = state;
                remainingSeconds = 0.0;
                state = PomoState.Idle;
                return finished == PomoState.Focus ? PomoEvent.FocusCompleted : PomoEvent.BreakCompleted;
            }
            return PomoEvent.None;
        }

        public string FormatRemaining()
        {
            int sec = state == PomoState.Idle ? DefaultFocusMinutes * 60 : Math.Max(0, (int)Math.Ceiling(remainingSeconds));
            int m = sec / 60;
            int s = sec % 60;
            return m.ToString("00") + ":" + s.ToString("00");
        }

        public string LabelText()
        {
            switch (state)
            {
                case PomoState.Focus: return "专注 " + FormatRemaining();
                case PomoState.Break: return "休息 " + FormatRemaining();
                case PomoState.Paused: return "暂停 " + FormatRemaining();
                default: return "待机";
            }
        }
    }
}
