# P1.5 visual capture scenarios

Player: `Build/Linux/GlobalFire.x86_64` via `python3 -m tools.harness capture`.

| scene | ready | actions |
| --- | --- | --- |
| base | VISUAL_READY | select ring on owned unit |
| move | VISUAL_ACTION kind=move | order marker at ground |
| center | VISUAL_ACTION kind=map | camera Focus |
| production | VISUAL_ACTION kind=train | resource 800→740 |
| end | result panel | after-action copy |
| perf | VISUAL_PERF | poolPeak bounded |

Do not mutate sim RNG. Presentation reads PresentationFrame only.
