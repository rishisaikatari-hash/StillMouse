using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace StillMouse
{
    internal static class SessionTests
    {
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool SetThreadDesktop(IntPtr desktop);
        private sealed class Fake : IMouseHook
        {
            internal bool Fail, Click, Hold, TracePassed, Disposed;
            public bool Install(MouseFilter filter)
            {
                if (Fail) return false;
                if (Hold) TracePassed = filter(0, 0x201, 0, 0) && !filter(0, 0x200, 0, 0);
                else if (Click)
                {
                    // Run on the real worker, entirely in memory.
                    TracePassed = filter(0, 0x200, 0, 0) && !filter(0, 0x201, 1, 0, 69)
                        && filter(0, 0x200, 1, 0, 69) && !filter(0, 0x200, 1, 0)
                        && filter(0, 0x201, 0, 0) && !filter(0, 0x200, 1, 0, 69)
                        && !filter(0, 0x200, 0, 0)
                        && filter(0, 0x202, 0, 0);
                }
                return true;
            }
            public void Dispose() { Disposed = true; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MouseData
        {
            internal int x, y, mouseData, flags, time;
            internal UIntPtr extra;
        }

        // No path from the real hook to the blocking session filter.
        private sealed class PassThrough : IMouseHook
        {
            private readonly MouseHook native = new MouseHook();
            internal IntPtr Desktop;
            internal bool Decoded, Disposed;
            public bool Install(MouseFilter unused)
            {
                // Set the hook worker's desktop too, not just the window test thread.
                if (Desktop == IntPtr.Zero || !SetThreadDesktop(Desktop)) return false;
                int matches = 0;
                long tag = IntPtr.Size == 8 ? 0x100000045L : 69;
                if (!native.Install(delegate(int code, int msg, int flags, int data, long extraInfo)
                {
                    if (code == 0 && msg == 0x20B && flags == 3 && data == (2 << 16) && extraInfo == tag) matches++;
                    return false;
                })) return false;
                var sample = new MouseData { x = -8, y = 93, mouseData = 2 << 16, flags = 3,
                                             time = 44, extra = new UIntPtr((ulong)tag) };
                IntPtr memory = Marshal.AllocHGlobal(Marshal.SizeOf(sample));
                try
                {
                    Marshal.StructureToPtr(sample, memory, false);
                    IntPtr msg = new IntPtr(0x20B);
                    Decoded = !native.ShouldBlock(-1, msg, memory)
                        && !native.ShouldBlock(0, msg, IntPtr.Zero)
                        && !native.ShouldBlock(0, msg, memory) && matches == 1;
                }
                finally { Marshal.FreeHGlobal(memory); }
                return true;
            }
            public void Dispose() { native.Dispose(); Disposed = true; }
        }

        private static int checks;
        private static void Check(bool result, string subject)
        {
            checks++;
            if (!result) throw new InvalidOperationException("Session test failed for " + subject);
        }

        private static void WaitFor(Func<bool> done, string subject, int limit = 4000)
        {
            var watch = Stopwatch.StartNew();
            while (!done() && watch.ElapsedMilliseconds < limit) Thread.Sleep(15);
            Check(done(), subject);
        }

        private static void CheckCancel(IMouseHook source)
        {
            var session = new MouseSession(false, source);
            session.Start();
            try
            {
                WaitFor(() => session.State != SessionState.Starting, "worker startup");
                Check(session.State == SessionState.Paused, "hook installation (" + source.GetType().Name + ")");
            }
            finally { session.Cancel(); }
            WaitFor(() => session.Finished, "cancel cleanup");
            Check(session.State == SessionState.Cancelled, "cancel result");
        }

        public static int Run(IntPtr testDesktop)
        {
            checks = 0;
            var native = new PassThrough { Desktop = testDesktop };
            CheckCancel(native);
            Check(native.Decoded && native.Disposed, "native fields and cleanup");
            var fake = new Fake();
            CheckCancel(fake);
            Check(fake.Disposed, "fake cleanup");

            var failure = new Fake { Fail = true };
            var failed = new MouseSession(false, failure);
            failed.Start();
            WaitFor(() => failed.Finished, "install failure");
            Check(failed.State == SessionState.Failed && failure.Disposed, "failed hook cleanup");

            var click = new Fake { Click = true };
            var resumed = new MouseSession(true, click);
            resumed.Start();
            WaitFor(() => resumed.Finished, "resume guard");
            Check(resumed.State == SessionState.Resumed && resumed.SawEviacamMove &&
                  click.TracePassed && click.Disposed, "worker click trace");

            var idle = new Fake();
            var lost = new MouseSession(false, idle);
            var trial = new Fake();
            var timed = new MouseSession(true, trial);
            var held = new Fake { Hold = true };
            var guard = new MouseSession(false, held);
            lost.Start();
            timed.Start();
            guard.Start();
            try
            {
                WaitFor(() => lost.State != SessionState.Starting && timed.State != SessionState.Starting, "trial startup");
                Check(lost.State == SessionState.Paused && timed.State == SessionState.Paused && timed.Remaining > 0, "live timers");
                // Keep the trial alive while the other worker loses its UI.
                WaitFor(() => { timed.Heartbeat(); return lost.Finished; }, "heartbeat watchdog", MouseSession.Watchdog + 3000);
                Check(lost.State == SessionState.Cancelled && idle.Disposed, "watchdog release");
                WaitFor(() => { timed.Heartbeat(); return timed.Remaining <= 11; }, "three-second hold");
                Check(held.TracePassed && guard.State == SessionState.Resumed && !guard.Finished,
                    "release guard survives the end of UI heartbeats");
                WaitFor(() => { timed.Heartbeat(); return guard.Finished; }, "guard cleanup");
                Check(held.Disposed && guard.State == SessionState.Resumed, "held switch lost-up recovery");
                Check(timed.State == SessionState.Paused, "trial survived with heartbeat");
                WaitFor(() => { timed.Heartbeat(); return timed.Finished; }, "first trial timeout", PauseGate.TestDuration + 3000);
                Check(timed.State == SessionState.TimedOut && timed.Remaining == 0 && trial.Disposed, "trial release");
            }
            finally { timed.Cancel(); lost.Cancel(); guard.Cancel(); }
            return checks;
        }
    }
}
