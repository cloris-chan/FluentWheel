# Fluent Wheel

Fluent Wheel adds smooth scrolling and zooming to the text editor in Visual Studio 2022 (17.14+) and Visual Studio 2026.

## Precision touchpads

Version 3.1.0 adds support for Windows Precision Touchpads. Place the pointer over the editor and use these gestures without holding a modifier key.

| Gesture | Action |
| --- | --- |
| Slide two fingers | Scroll vertically, horizontally, or diagonally |
| Flick and lift | Keep scrolling with inertia |
| Pinch or spread two fingers | Zoom out or in when the editor supports zoom |

In a split editor, scrolling stays with the pane where the gesture began. If Windows only provides wheel events, Fluent Wheel uses the mouse wheel settings.

## Mouse wheel

| Input | Action |
| --- | --- |
| Wheel | Scroll vertically |
| Horizontal wheel or `Shift + Wheel` | Scroll horizontally |
| `Alt + Wheel` | Scroll faster using Visual Studio's fast scroll multiplier |
| `Ctrl + Wheel` | Zoom in or out |
| `Ctrl + Alt + Wheel` | Move to the next or previous preset zoom level |

## Settings

Open **Tools > Options > All Settings > Fluent Wheel**.

| Setting | Default | Range |
| --- | --- | --- |
| Scroll Duration | 200 ms | 0 to 1000 ms |
| Zoom Duration | 200 ms | 0 to 1000 ms |
| Vertical Scroll Rate | 100% | −400% to 400% |
| Horizontal Scroll Rate | 100% | −400% to 400% |

Set a duration to `0` to turn off that wheel animation. Native touchpad gestures follow your fingers directly and use Windows inertia.

Scroll rates apply to both the wheel and the touchpad. At `100%`, the wheel follows Visual Studio's lines and characters per scroll, and the touchpad uses the gesture distance. Set a rate to `0` to disable that direction or use a negative value to reverse it.
