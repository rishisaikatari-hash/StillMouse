# StillMouse

**Pause GlassOuse and eViacam together with one button. Press your switch once to resume.**

StillMouse is a small Windows utility for people who use a head mouse. It works with GlassOuse on its own, eViacam with a mouse switch, or both at once. You can leave GlassOuse on the table and use it just for the switch. No mode selection is needed.

## Get StillMouse

Download **StillMouse.exe** from the assets of a [GitHub release](https://github.com/rishisaikatari-hash/StillMouse/releases) that supports your setup. Version 1.1 adds eViacam support. If a release is unavailable, [build from source](Source/README.md#rebuild). GitHub’s source archives contain the code only.

Run the executable on Windows 10 or 11 with .NET Framework 4.8. No installer or administrator access is required. Close any older copy before opening a new version.

## Pause and resume

1. Start your usual head control. If you use a physical switch for clicks, keep automatic clicking off in eViacam under **Configuration → Options → Click → Enable dwell click**.
2. Open StillMouse. Press and release your switch over **Test pause**. Move your head and check that the pointer stays still. The first test ends automatically after 15 seconds.
3. Press the switch again before the timer expires. This press restores movement without clicking the item under the pointer. Wait for the green bar before clicking normally.
4. Use **Pause mouse** for subsequent pauses. Both movement sources stay paused until you resume. The camera can keep tracking.

During the test, **eViacam blocked** means StillMouse has detected eViacam movement. A physical mouse button press completes the test whether or not eViacam is running. If you already passed the test in StillMouse 1.0, your settings carry over.

**To recover control**, press a button on another mouse, reopen StillMouse.exe, or press **Ctrl+Alt+U** if available.

## Compatibility

- GlassOuse or a USB HID switch interface can send the physical mouse button press. A keyboard key or software-generated click alone cannot resume movement.
- The pause covers ordinary physical mouse movement and scrolling plus eViacam’s tagged movement. Other software can still move the pointer and click. This lets you use voice control while paused.
- StillMouse does not access the webcam or microphone. It stores only the switch test result and bar position locally.

See the [build, test and release instructions](Source/README.md) for details.
