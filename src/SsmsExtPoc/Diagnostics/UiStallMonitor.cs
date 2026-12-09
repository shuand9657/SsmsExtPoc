using System;
using System.Diagnostics;
using System.Threading;
using Microsoft.VisualStudio.Shell;
using SsmsExtPoc.Settings;

namespace SsmsExtPoc.Diagnostics
{
    /// <summary>
    /// 偵測 UI 執行緒凍結：UI 端計時器每 100 ms 更新心跳；背景執行緒發現心跳停超過 1 秒時，
    /// 取樣當下 PoC／引擎在做什麼和記憶體；UI 恢復後寫一筆 log。
    /// </summary>
    internal sealed class UiStallMonitor : IDisposable
    {
        private const int TickMs = 100;
        private const long StallMs = 1000;

        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly System.Windows.Forms.Timer _timer;
        private readonly Thread _watcher;
        private volatile bool _stopped;

        private long _lastBeat;
        private int _gen2AtBeat;
        private volatile Snapshot _snapshot;

        private sealed class Snapshot
        {
            public string Ui, Engine;
            public long PrivateMb, ManagedMb;
        }

        public UiStallMonitor()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _lastBeat = _clock.ElapsedMilliseconds;
            _gen2AtBeat = GC.CollectionCount(2);

            _timer = new System.Windows.Forms.Timer { Interval = TickMs };
            _timer.Tick += (s, e) => OnBeat();
            _timer.Start();

            _watcher = new Thread(Watch) { IsBackground = true, Name = "SsmsExtPoc UI stall watcher", Priority = ThreadPriority.AboveNormal };
            _watcher.Start();
            Log.Write("UI stall monitor started (threshold 1000 ms).");
        }

        private void OnBeat()
        {
            long now = _clock.ElapsedMilliseconds;
            long gap = now - Interlocked.Read(ref _lastBeat);
            int gen2 = GC.CollectionCount(2);

            if (gap >= StallMs)
            {
                var snap = _snapshot;
                string during = snap == null
                    ? "no sample"
                    : $"UI: {snap.Ui ?? "(SSMS / idle)"}; engine: {snap.Engine ?? "idle"}; private {snap.PrivateMb} MB, managed {snap.ManagedMb} MB";
                Log.Write($"[Perf] UI thread stalled ~{gap} ms. During stall -> {during}. " +
                          $"Gen2 GCs: {gen2 - _gen2AtBeat}. PoC completion: {(PocSettings.CompletionEnabled ? "on" : "off")}.");
            }

            _snapshot = null;
            _gen2AtBeat = gen2;
            Interlocked.Exchange(ref _lastBeat, now);
        }

        private void Watch()
        {
            while (!_stopped)
            {
                Thread.Sleep(250);
                long gap = _clock.ElapsedMilliseconds - Interlocked.Read(ref _lastBeat);
                if (gap < StallMs || _snapshot != null)
                    continue;

                try
                {
                    using (var p = Process.GetCurrentProcess())
                    {
                        _snapshot = new Snapshot
                        {
                            Ui = Activity.Ui,
                            Engine = Activity.Engine,
                            PrivateMb = p.PrivateMemorySize64 / (1024 * 1024),
                            ManagedMb = GC.GetTotalMemory(false) / (1024 * 1024),
                        };
                    }
                }
                catch
                {
                    _snapshot = new Snapshot { Ui = Activity.Ui, Engine = Activity.Engine };
                }
            }
        }

        public void Dispose()
        {
            _stopped = true;
            _timer.Dispose();
        }
    }
}
