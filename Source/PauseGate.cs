// All decisions run on the thread that owns the low-level hook.
// No screen coordinates are needed, and no input is replayed.
namespace StillMouse
{
    internal sealed class PauseGate
    {
        internal const int TestDuration = 15000;
        internal const int Bounce = 220;
        internal const int MissingUp = 5000;
        // wxutil/mousecontrol.cpp sets MOUSE_EXTRA_INFO on Windows SendInput.
        // This is a convention, not a unique process or device ID.
        const long EviacamExtraInfo = 69;
        readonly int start;
        readonly bool trial;
        int resumeAt;
        int buttons;

        internal bool Paused { get; private set; }
        internal bool ResumedByClick { get; private set; }
        internal bool Expired { get; private set; }
        internal bool Done { get; private set; }
        internal volatile bool SawEviacamMove;

        internal PauseGate(int startTick, bool firstTest)
        {
            start = startTick;
            trial = firstTest;
            Paused = true;
        }

        internal static uint Elapsed(int now, int then)
        {
            return unchecked((uint)(now - then));
        }

        internal void Tick(int now)
        {
            if (Done) return;
            if (Paused)
            {
                if (trial && Elapsed(now, start) >= TestDuration)
                {
                    Expired = true;
                    Cancel();
                }
            }
            else
            {
                uint elapsed = Elapsed(now, resumeAt);
                if (elapsed >= MissingUp || (buttons == 0 && elapsed >= Bounce))
                    Done = true;
            }
        }

        internal void Cancel()
        {
            Paused = false;
            Done = true;
            buttons = 0;
        }

        internal bool Block(int code, int message, int flags, int mouseData, int now, long extraInfo = 0)
        {
            Tick(now);
            if (Done || code != 0) return false;
            // Swallow only tagged WM_MOUSEMOVE among injected messages. Never
            // let a software button event wake the mouse or prove the switch.
            if ((flags & 3) != 0)
            {
                if (!Paused || message != 0x200 || extraInfo != EviacamExtraInfo) return false;
                SawEviacamMove = true;
                return true;
            }
            int mask;
            bool down;
            switch (message)
            {
                case 0x200: // move
                case 0x20A: // wheel
                case 0x20E: // horizontal wheel
                    return Paused;
                case 0x201: case 0x202: mask = 1; down = message == 0x201; break;
                case 0x204: case 0x205: mask = 2; down = message == 0x204; break;
                case 0x207: case 0x208: mask = 4; down = message == 0x207; break;
                case 0x20B: case 0x20C:
                    mask = ((mouseData >> 16) & 3) << 3;
                    if (mask == 0) return false;
                    down = message == 0x20B;
                    break;
                default: return false;
            }

            if (!down)
            {
                if ((buttons & mask) == 0) return false;
                buttons &= ~mask;
                Tick(now);
                return true;
            }

            if (Paused)
            {
                Paused = false; // restore movement on the press, even if held
                ResumedByClick = true;
                resumeAt = now;
            }
            else if (Elapsed(now, resumeAt) >= Bounce)
            {
                // A new press after a lost release must be an ordinary click.
                buttons &= ~mask;
                Tick(now);
                return false;
            }
            buttons |= mask;
            return true;
        }
    }
}
