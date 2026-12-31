using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace StillMouse
{
    internal delegate bool MouseFilter(int code, int message, int flags, int data, long extraInfo = 0);

    internal interface IMouseHook : IDisposable
    {
        bool Install(MouseFilter filter);
    }

    // Only present for a pause and the short release guard. There is no driver,
    // cursor clipping, polling of pointer coordinates, or keyboard hook.
    internal sealed class MouseHook : IMouseHook
    {
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        delegate IntPtr Procedure(int code, IntPtr message, IntPtr data);
        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr SetWindowsHookExW(int kind, Procedure callback, IntPtr module, uint thread);
        [DllImport("user32.dll")]
        static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")]
        static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr GetModuleHandle(string name);

        Procedure callback;
        IntPtr handle;
        MouseFilter filter;
        public bool Install(MouseFilter match)
        {
            filter = match;
            callback = Dispatch;
            const int WH_MOUSE_LL = 14;
            handle = SetWindowsHookExW(WH_MOUSE_LL, callback, GetModuleHandle(null), 0);
            return handle != IntPtr.Zero;
        }

        internal bool ShouldBlock(int code, IntPtr message, IntPtr data)
        {
            if (code != 0 || data == IntPtr.Zero) return false;
            // MSLLHOOKSTRUCT has five DWORDs followed by pointer-aligned
            // dwExtraInfo. Compare the entire value even for a 32-bit sender.
            return filter(code, message.ToInt32(), Marshal.ReadInt32(data, 12),
                          Marshal.ReadInt32(data, 8),
                          Marshal.ReadIntPtr(data, IntPtr.Size == 8 ? 24 : 20).ToInt64());
        }

        IntPtr Dispatch(int code, IntPtr message, IntPtr data)
        {
            try
            {
                if (ShouldBlock(code, message, data)) return new IntPtr(1);
            }
            catch { /* Never trap input if an unexpected message is malformed. */ }
            return CallNextHookEx(IntPtr.Zero, code, message, data);
        }

        public void Dispose()
        {
            if (handle != IntPtr.Zero) UnhookWindowsHookEx(handle);
            handle = IntPtr.Zero;
            GC.KeepAlive(callback);
        }
    }

    internal enum SessionState { Starting, Paused, Resumed, TimedOut, Cancelled, Failed }

    // A separate, short-lived message pump keeps all UI work off the input path.
    internal sealed class MouseSession
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Msg
        {
            internal IntPtr window;
            internal uint message;
            internal UIntPtr wParam;
            internal IntPtr lParam;
            internal uint time;
            internal int x, y;
            internal uint extra;
        }
        [DllImport("user32.dll")]
        static extern UIntPtr SetTimer(IntPtr window, UIntPtr id, uint ms, IntPtr callback);
        [DllImport("user32.dll")]
        static extern bool KillTimer(IntPtr window, UIntPtr id);
        [DllImport("user32.dll")]
        static extern int GetMessageW(out Msg msg, IntPtr window, uint min, uint max);
        [DllImport("user32.dll")]
        static extern IntPtr DispatchMessageW(ref Msg msg);

        internal const int Watchdog = 2500;
        internal readonly bool Trial;
        readonly IMouseHook hook;
        volatile int lastUi, lastWorker, started;
        volatile bool cancelled, finished;
        volatile SessionState state;
        PauseGate gate;

        internal MouseSession(bool trial, IMouseHook source)
        {
            Trial = trial;
            hook = source;
            lastWorker = lastUi = Environment.TickCount;
        }

        internal SessionState State { get { return state; } }
        internal bool Finished { get { return finished; } }
        internal bool SawEviacamMove { get { return gate != null && gate.SawEviacamMove; } }
        internal int Remaining
        {
            get
            {
                uint elapsed = PauseGate.Elapsed(Environment.TickCount, started);
                return elapsed >= PauseGate.TestDuration ? 0 :
                    (PauseGate.TestDuration - (int)elapsed + 999) / 1000;
            }
        }

        internal void Start()
        {
            var t = new Thread(Run) { IsBackground = true, Name = "StillMouse pause" };
            t.Start();
        }

        internal void Cancel() { cancelled = true; }

        // The other thread can publish a newer timestamp between our clock
        // read and the volatile read. A small negative delta is healthy.
        static bool Overdue(int now, int beat)
        {
            return unchecked(now - beat) > Watchdog;
        }

        internal bool Heartbeat()
        {
            int now = Environment.TickCount;
            if (Overdue(now, lastUi) || Overdue(now, lastWorker))
            {
                Cancel();
                return false;
            }
            lastUi = now;
            return true;
        }

        bool Filter(int code, int message, int flags, int data, long extraInfo)
        {
            int now = Environment.TickCount;
            try
            {
                if (cancelled || (gate.Paused && Overdue(now, lastUi)))
                {
                    gate.Cancel();
                    return false;
                }
                bool block = gate.Block(code, message, flags, data, now, extraInfo);
                if (!gate.Paused) PublishResult();
                return block;
            }
            catch
            {
                gate.Cancel();
                state = SessionState.Failed;
                return false;
            }
        }

        void PublishResult()
        {
            if (state == SessionState.Failed) return;
            state = gate.ResumedByClick ? SessionState.Resumed :
                    gate.Expired ? SessionState.TimedOut : SessionState.Cancelled;
        }

        void Run()
        {
            UIntPtr timer = UIntPtr.Zero;
            try
            {
                // SetTimer creates the thread queue before installing the hook.
                timer = SetTimer(IntPtr.Zero, UIntPtr.Zero, 40, IntPtr.Zero);
                started = Environment.TickCount;
                gate = new PauseGate(started, Trial);
                if (cancelled || Overdue(started, lastUi))
                {
                    state = SessionState.Cancelled;
                    return;
                }
                if (timer == UIntPtr.Zero || !hook.Install(Filter))
                {
                    state = SessionState.Failed;
                    return;
                }
                if (gate.Paused) state = SessionState.Paused;
                while (!gate.Done)
                {
                    Msg msg;
                    int result = GetMessageW(out msg, IntPtr.Zero, 0, 0);
                    if (result <= 0) { gate.Cancel(); break; }
                    int now = Environment.TickCount;
                    // Also expire on a stalled worker (e.g. a suspended PC).
                    if (cancelled || (gate.Paused && Overdue(now, lastUi)) ||
                        Overdue(now, lastWorker)) gate.Cancel();
                    lastWorker = now;
                    gate.Tick(now);
                    if (msg.message != 0x0113) DispatchMessageW(ref msg);
                }
                PublishResult();
            }
            catch { state = SessionState.Failed; }
            finally
            {
                cancelled = true;
                try { hook.Dispose(); }
                finally
                {
                    if (timer != UIntPtr.Zero) KillTimer(IntPtr.Zero, timer);
                    finished = true;
                }
            }
        }
    }
}
