# StillMouse 1.1

The app runs as the current user on Windows 10 or 11 with .NET Framework 4.8. The executable contains its own UI and icon. There are no external packages, services or device drivers. For everyday use, open the desktop shortcut or the executable in the parent folder.

## Rebuild

From this directory in PowerShell, run `./Build.ps1`. This invokes the Windows .NET Framework C# compiler and copies the standalone executable to the parent folder. The script leaves the installed copy in LocalAppData alone.

For a tested build, use `./Build.ps1 -Test` in a normal Windows desktop session. Run `./MakeGuide.ps1` after successful tests to embed the screenshots into the standalone guide. The test suite requires access to create a private, invisible Windows desktop. It never switches the visible desktop. A restricted sandbox may deny that operation.

## Publish a release

1. Start from the exact commit to release. Confirm the version in `Program.cs` and `StillMouse.manifest`. Run both commands above from `Source` and check that each succeeded.
2. Test the resulting executable with a physical switch. Check GlassOuse movement, eViacam movement and both together where available. Confirm the resume press restores movement without activating the item underneath.
3. Once the commit is on GitHub, open **Releases → Draft a new release**. Select or create a version tag such as `v1.1.0` targeting the tested commit. Attach `StillMouse.exe` and `How to use StillMouse.html` from the repository root. Describe the tested setups and limitations in the release notes. Review the draft before publishing.

Git ignores these generated files and `Source/Build/`. Keep the source, tests and guide template in Git. [GitHub release instructions](https://docs.github.com/en/repositories/releasing-projects-on-github/managing-releases-in-a-repository)

## Size and position

StillMouse starts compact on every launch. Plus enlarges the bar and minus makes it compact. The chosen size stays active through pauses until the app closes. The corner picker and first-use countdown keep their original size.

Drag the four-arrow control to place either green layout, or tap it to choose a corner. A drag starts after eight logical pixels of movement. During an ordinary pause, hold Ctrl+Alt+Shift with an arrow key to move the bar by 64 logical pixels per step. With the same modifiers, P centers the bar on the current pointer and M toggles its size. These shortcuts are registered only while the indicator is click-through and only when available. The app limits the bar to the primary screen's working area, leaving space for the taskbar.

## Release verification

The suite checks compact startup and restart, both sizes, dragging, corner selection, shortcut movement, window bounds, click-through, injected mouse events, resume clicks, recovery and the original input logic. A smoke build runs on the private desktop with its own reopen signal and an in-memory verified profile. An existing copy can already own the M shortcut. In that case, the suite reports the conflict and sends the command directly to its own test window.

Input traces use in-memory events. Windows hit-testing identifies a receiver window beneath the bar, then the test sends simulated messages directly to that receiver. Both native hook tests run on the invisible test desktop. These checks cannot verify an individual switch configuration or how a running copy of Skydive handles voice commands or movement.

## Input handling

- The pause button activates on mouse down to tolerate movement before release. The initiating release passes through. In normal use the button retains the chosen size during the initial hold.
- Each pause starts a dedicated message pump with a fresh Windows low-level mouse hook. It blocks physical movement and wheel events and eViacam movement simultaneously. It consumes the next physical button press and its release. Movement resumes on the press. A 220 ms guard suppresses switch bounce. A lost button-up expires after five seconds with movement already available.
- Windows eViacam sets `MOUSE_EXTRA_INFO` to decimal 69 in `wxutil/mousecontrol.cpp` and calls `SendInput`. Among injected events, only `WM_MOUSEMOVE` with that exact pointer-sized `dwExtraInfo` is blocked. Software clicks pass and cannot resume movement. The marker is a convention. A different app using the same marker may also pause, and a future eViacam release could change it.
- The first-use countdown reports tagged movement when detected. This is informational. Both GlassOuse alone and eViacam with a physical switch use the same test and saved profile.
- The 15-second trial is required until a physical button-down reaches the filter. A timer releases the hook if UI heartbeats stop. Locking Windows, suspending the PC, closing the window, or opening a second copy also requests release. Ctrl+Alt+U is registered during a pause when available.
- The switch test proves a mouse click reached the filter. It cannot identify which physical mouse produced it. The mechanism applies to the current desktop and may not cover raw device input, elevated applications, or software that positions the cursor directly.
- The only preference file is `%LOCALAPPDATA%\StillMouse\settings.txt`. The first two lines hold the corner and the switch test result. The optional next two lines store a custom position in millionths of the available travel on each axis. Selecting a corner clears the custom position. To repeat the first test, close the app and rename that file. To uninstall the local copy, close it, remove the StillMouse desktop shortcut and remove `%LOCALAPPDATA%\Programs\StillMouse\StillMouse.exe`.

## References

[GlassOuse switches](https://glassouse.com/faq/) · [Skydive controls and usage](https://help.openai.com/en/articles/20001745-using-skydive-on-mac-and-windows) · [Windows low-level mouse hook](https://learn.microsoft.com/en-us/windows/win32/winmsg/lowlevelmouseproc) · [Windows mouse input flags](https://learn.microsoft.com/en-us/windows/win32/api/winuser/ns-winuser-msllhookstruct)
