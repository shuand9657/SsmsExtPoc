using System;
using System.Diagnostics;

namespace SsmsExtPoc.Diagnostics
{
    /// <summary>
    /// 記錄目前在 UI 執行緒與補完引擎上正在做的事，供 UiStallMonitor 在凍結時取樣；
    /// UI 執行緒上的 PoC 工作超過門檻時直接寫 log。
    /// </summary>
    internal static class Activity
    {
        private const long SlowUiMs = 100;

        private static volatile string _ui;
        private static volatile string _engine;

        public static string Ui => _ui;
        public static string Engine => _engine;

        public static Scope OnUi(string name, bool isPoc = true) => new Scope(name, isPoc);

        public static void SetEngine(string phase) => _engine = phase;

        internal struct Scope : IDisposable
        {
            private readonly string _previous;
            private readonly string _name;
            private readonly bool _isPoc;
            private readonly long _start;

            public Scope(string name, bool isPoc)
            {
                _previous = _ui;
                _name = name;
                _isPoc = isPoc;
                _start = Stopwatch.GetTimestamp();
                _ui = name;
            }

            public void Dispose()
            {
                _ui = _previous;
                long ms = (Stopwatch.GetTimestamp() - _start) * 1000 / Stopwatch.Frequency;
                if (ms >= SlowUiMs)
                    Log.Write($"[Perf] {(_isPoc ? "PoC" : "SSMS")} UI work '{_name}' took {ms} ms.");
            }
        }
    }
}
