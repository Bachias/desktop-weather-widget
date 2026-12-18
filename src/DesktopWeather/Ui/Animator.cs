using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Media;

namespace DesktopWeather.Ui
{
    /// <summary>
    /// One shared clock for every animation in the widget (icons, scene particles, lights, radar loop).
    /// Animations run for a set time after start or a click, then pause so the widget uses no CPU.
    /// </summary>
    public static class Animator
    {
        static readonly Dictionary<string, List<Action<double>>> groups = new();
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static bool hooked;
        static double lastFrame = -1;
        static DateTime runUntil = DateTime.MinValue;

        /// <summary>Frames per second used while animating; WPF otherwise renders at the monitor rate.</summary>
        public const double Fps = 30;

        public static bool Enabled { get; private set; } = true;
        public static int RunMinutes { get; private set; } = 5;
        public static bool WindowVisible { get; set; } = true;
        public static bool IsRunning => hooked;
        public static double Now => clock.Elapsed.TotalSeconds;

        /// <summary>Raised every animation frame with the time in seconds.</summary>
        public static event Action<double> Tick;
        /// <summary>Raised when animations start or pause.</summary>
        public static event Action StateChanged;

        public static void Configure(bool enabled, int runMinutes)
        {
            Enabled = enabled;
            RunMinutes = runMinutes;
            if (!enabled) Stop(); else Kick();
        }

        public static void Register(string group, Action<double> step)
        {
            if (!groups.TryGetValue(group, out var list)) groups[group] = list = new List<Action<double>>();
            list.Add(step);
            step(Now); // draw the first frame right away so paused icons still look right
        }

        public static void Clear(string group)
        {
            if (groups.TryGetValue(group, out var list)) list.Clear();
        }

        /// <summary>Start (or extend) animations for another RunMinutes.</summary>
        public static void Kick()
        {
            if (!Enabled) return;
            runUntil = RunMinutes <= 0 ? DateTime.MaxValue : DateTime.Now.AddMinutes(RunMinutes);
            if (!hooked && WindowVisible)
            {
                hooked = true;
                CompositionTarget.Rendering += OnRendering;
                StateChanged?.Invoke();
            }
        }

        public static void Stop()
        {
            if (!hooked) return;
            hooked = false;
            CompositionTarget.Rendering -= OnRendering;
            StateChanged?.Invoke();
        }

        /// <summary>Pause while hidden; resume (if time is left) when shown again.</summary>
        public static void SetVisible(bool visible)
        {
            WindowVisible = visible;
            if (!visible) { if (hooked) { hooked = false; CompositionTarget.Rendering -= OnRendering; StateChanged?.Invoke(); } }
            else if (Enabled && DateTime.Now < runUntil && !hooked) { hooked = true; CompositionTarget.Rendering += OnRendering; StateChanged?.Invoke(); }
        }

        static void OnRendering(object sender, EventArgs e)
        {
            var t = Now;
            if (t - lastFrame < 1 / Fps - 0.002) return;
            lastFrame = t;
            if (DateTime.Now >= runUntil) { Stop(); return; }
            foreach (var list in groups.Values)
                for (int i = 0; i < list.Count; i++) list[i](t);
            Tick?.Invoke(t);
        }
    }
}
