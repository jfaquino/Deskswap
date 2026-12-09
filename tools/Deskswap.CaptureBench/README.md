# Deskswap.CaptureBench

A developer tool, not part of the shipped app. It measures what the slide animation (design §6.2) costs right
before a switch, and checks what screen captures see, without running Deskswap or hiding anyone's windows. Run it
from the repository root:

```powershell
dotnet run -c Release --project tools/Deskswap.CaptureBench -- all 60
```

Modes (the number is how many runs per measurement, default 60):

| Mode | What it does |
|---|---|
| `check` | Puts five small colored squares at the top left of the first monitor for a moment and reports whether a capture sees them: plain, layered and per-pixel layered windows must be seen; windows left out of captures (`WDA_EXCLUDEFROMCAPTURE`) must not. |
| `capture [n]` | Captures each monitor's work area full size: Deskswap's own `ScreenImage.Capture`, and plain GDI with and without `CAPTUREBLT`, into a new or a reused buffer. |
| `slide [n]` | Deskswap's own path before a switch: the pictures, then the covers through the slide thread (`SlideAnimator.Cover`), for one monitor and for a swap of the first two. The covers show exactly what is under them and go within milliseconds. |
| `immediate [n]` | Whether a GDI capture taken at once (no wait for the compositor) already reflects a window just left out of captures, hidden or destroyed. |
| `dxgi [n]` | DXGI Desktop Duplication: cold start, warm reads, and whether its picture matches GDI's. |
| `fresh [n]` | How far behind the screen a Desktop Duplication frame is (a small window changes color; how long until the duplication shows it). |
| `probe [n]`, `coverprobe [n]` | Where GDI's capture time goes, and what each step of putting up a cover costs. |
| `all [n]` | `check`, `capture`, `dxgi` and `slide`. |

To compare with an earlier version, check that version out and run the same command; `capture` and `slide` call the
product code (`Deskswap.Platform`, `Deskswap.Ui`) of whatever is checked out.
