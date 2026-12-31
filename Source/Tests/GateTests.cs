using System;

namespace StillMouse
{
    // Pure event traces. No Windows hooks, clicks or cursor movement.
    internal static class GateTests
    {
        private const int Move = 0x200, LeftDown = 0x201, LeftUp = 0x202;
        private const int RightDown = 0x204, RightUp = 0x205, MiddleDown = 0x207, MiddleUp = 0x208;
        private const int Wheel = 0x20A, XDown = 0x20B, XUp = 0x20C, HWheel = 0x20E;
        private const int X1 = 1 << 16, X2 = 2 << 16;
        private static int checks;

        private static void Check(bool ok, string description)
        {
            checks++;
            if (!ok) throw new InvalidOperationException("PauseGate failed " + description);
        }

        private static void ResumeWith(int down, int up, int data, string button)
        {
            var gate = new PauseGate(0, true);
            Check(!gate.Block(0, up, 0, data, 1), button + " initiating release passes");
            Check(gate.Block(0, down, 0, data, 10), button + " resume press consumed");
            Check(!gate.Paused && gate.ResumedByClick && !gate.Done, button + " resumes on press");
            Check(!gate.Block(0, Move, 0, 0, 11), button + " motion restored before release");
            Check(!gate.Block(0, up, 1, data, 12), button + " synthetic release passes");
            if (down == XDown)
                Check(!gate.Block(0, XUp, 0, data == X1 ? X2 : X1, 13), button + " other X release passes");
            gate.Tick(500);
            Check(!gate.Done, button + " still awaits physical release");
            Check(gate.Block(0, up, 0, data, 501), button + " release consumed");
            gate.Tick(502);
            Check(gate.Done && gate.ResumedByClick && !gate.Expired, button + " clean finish");
            Check(!gate.Block(0, down, 0, data, 503), button + " next press passes");
        }

        private static void Eviacam()
        {
            var gate = new PauseGate(0, true);
            Check(!gate.Block(0, LeftUp, 0, 0, 1), "initiating LipSwitch release passes");
            Check(!gate.Block(-1, Move, 1, 0, 2, 69), "non-action eViacam move passes");
            Check(!gate.Block(0, Move, 1, 0, 3, 0x100000045L), "full-width tag match required");
            Check(!gate.Block(0, Move, 1, 0, 4, 68), "other software movement passes");
            Check(!gate.Block(0, Move, 1, 69, 5), "mouseData cannot identify eViacam");
            foreach (int message in new[] { LeftDown, LeftUp, RightDown, RightUp, Wheel, HWheel })
                Check(!gate.Block(0, message, 1, 0, 6, 69), "tagged non-motion passes " + message);
            Check(!gate.SawEviacamMove && gate.Paused && !gate.ResumedByClick, "no false detection or resume");
            foreach (int flags in new[] { 1, 2, 3 })
                Check(gate.Block(0, Move, flags, 0, 7, 69), "tagged movement blocked " + flags);
            Check(gate.SawEviacamMove && gate.Paused, "detect motion during trial");
            Check(gate.Block(0, LeftDown, 0, 0, 10, 69) && gate.ResumedByClick, "physical switch wins regardless of tag");
            Check(!gate.Block(0, Move, 1, 0, 11, 69), "head movement resumes while switch held");
            Check(!gate.Block(0, LeftUp, 1, 0, 12, 69), "software release cannot end switch hold");
            Check(gate.Block(0, LeftUp, 0, 0, 13), "switch release consumed");
            Check(!gate.Block(0, LeftDown, 0, 0, 250), "next ordinary click passes");

            gate = new PauseGate(0, true);
            Check(gate.Block(0, Move, 1, 0, 14999, 69), "last trial movement blocked");
            Check(!gate.Block(0, Move, 1, 0, 15000, 69) && gate.Expired, "timeout restores head movement");
            gate = new PauseGate(0, false);
            Check(gate.Block(0, Move, 1, 0, 20000, 69), "ordinary pause holds past trial duration");
            gate.Cancel();
            Check(!gate.Block(0, Move, 1, 0, 20001, 69), "cancel restores head movement");
        }

        public static int Run()
        {
            checks = 0;
            Eviacam();
            var gate = new PauseGate(0, false);
            Check(gate.Paused && !gate.Done && !gate.ResumedByClick && !gate.Expired, "initial state");
            foreach (int message in new[] { Move, Wheel, HWheel })
                Check(gate.Block(0, message, 0, 0, 1), "physical movement or scroll " + message);
            foreach (int flags in new[] { 1, 2, 3 })
                foreach (int message in new[] { Move, Wheel, HWheel, LeftDown, LeftUp, RightDown, XDown })
                    Check(!gate.Block(0, message, flags, X1, 2), "software input " + message + " flags " + flags);
            foreach (int code in new[] { -1, 1 })
            {
                Check(!gate.Block(code, Move, 0, 0, 3), "non-action movement passes");
                Check(!gate.Block(code, LeftDown, 0, 0, 4), "non-action click passes");
            }
            Check(!gate.Block(0, 0x777, 0, 0, 5), "unknown message passes");
            gate.Tick(86400000);
            Check(gate.Paused && gate.Block(0, Move, 0, 0, 86400001), "normal pause stays active after a day");
            gate.Cancel();
            Check(!gate.Paused && gate.Done && !gate.ResumedByClick, "cancel releases without proving switch");
            Check(!gate.Block(0, Move, 0, 0, 86400002), "cancel restores motion");
            Check(!gate.Block(0, LeftDown, 0, 0, 86400003), "cancel restores clicks");

            ResumeWith(LeftDown, LeftUp, 0, "left");
            ResumeWith(RightDown, RightUp, 0, "right");
            ResumeWith(MiddleDown, MiddleUp, 0, "middle");
            ResumeWith(XDown, XUp, X1, "X1");
            ResumeWith(XDown, XUp, X2, "X2");

            gate = new PauseGate(0, false);
            Check(gate.Block(0, LeftDown, 0, 0, 100), "bounce trace starts");
            Check(gate.Block(0, LeftUp, 0, 0, 110), "first release consumed");
            Check(!gate.Block(0, LeftDown, 1, 0, 111), "software click passes during guard");
            Check(gate.Block(0, LeftDown, 0, 0, 319), "bounce consumed at 219 ms");
            Check(gate.Block(0, RightDown, 0, 0, 319), "second physical button consumed during guard");
            Check(gate.Block(0, LeftUp, 0, 0, 320), "bounced release consumed");
            gate.Tick(321);
            Check(!gate.Done, "remaining button keeps release guard alive");
            Check(gate.Block(0, RightUp, 0, 0, 322), "remaining release consumed");
            gate.Tick(323);
            Check(gate.Done, "bounce did not extend guard");

            gate = new PauseGate(0, false);
            gate.Block(0, LeftDown, 0, 0, 5);
            gate.Block(0, LeftUp, 0, 0, 6);
            gate.Tick(224);
            Check(!gate.Done, "guard active at 219 ms");
            Check(!gate.Block(0, LeftDown, 0, 0, 225) && gate.Done, "ordinary click passes at 220 ms");

            int start = int.MaxValue - 80;
            unchecked
            {
                gate = new PauseGate(start, true);
                Check(gate.Block(0, Move, 0, 0, start + 14999), "trial active over signed tick wrap");
                gate.Tick(start + 15000);
                Check(gate.Done && gate.Expired && !gate.Paused && !gate.ResumedByClick, "trial timer expires at 15 s");

                gate = new PauseGate(start, true);
                Check(!gate.Block(0, LeftDown, 0, 0, start + 15000), "deadline click passes without a timer tick");
                Check(gate.Expired && !gate.ResumedByClick, "late click cannot prove switch");

                gate = new PauseGate(start, false);
                gate.Block(0, LeftDown, 0, 0, start + 50);
                gate.Tick(start + 5049);
                Check(!gate.Done && !gate.Paused, "lost release does not block motion");
                gate.Tick(start + 5050);
                Check(gate.Done && gate.ResumedByClick, "lost release ends guard at five seconds");
            }
            return checks;
        }
    }
}
