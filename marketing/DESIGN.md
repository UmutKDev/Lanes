# Lanes web design

Direction for the website (`site/`), the demo video and other marketing images. It follows the app: macOS 26 Liquid Glass, system type, calm light surfaces, and the three account colors from the app icon.

## Color

| Role | Light | Dark |
| ---- | ----- | ---- |
| Background | `#f4f4f7` | `#0f1116` |
| Surface (cards) | `#ffffff` | `#171a21` |
| Text | `#16181d` | `#eef0f4` |
| Secondary text | `#545a68` | `#b2b8c4` |
| Hairline | `rgba(20,24,33,.10)` | `rgba(255,255,255,.10)` |
| Link, focus ring | `#2f62d8` | `#6f9bff` |
| Code block | `#15171d` on `#e6e8ee` | same |

Account colors, used for gradients, icons and window accents only, never for body text: orange `#e2662a` (Work), purple `#8f3fd0` (Personal), blue `#2f62d8` (Client). The headline gradient runs orange, purple, blue, like the icon's three glass cards.

Primary buttons are ink on background (black in light mode, white in dark mode). Secondary buttons are a surface with a hairline.

## Type

System font first (`-apple-system`, SF Pro), Inter as the fallback and in the rendered video. Headlines are bold with tight tracking (`-0.025em`). Body 17 px, line height 1.6. Monospace: SF Mono, then JetBrains Mono.

## Shape and depth

Radius 10 (small), 16 (FAQ rows), 24 (cards, media). Cards have no border, a soft two-layer shadow and sit on the grey background. Glass blur only on the sticky header and on floating panels in the video.

## Rules

- Placeholder accounts are always "Work", "Personal" and "Client" with `example.com` addresses. Never show real names or emails.
- Do not use Anthropic's or Apple's logos. Claude windows in mockups are generic: a sidebar, a greeting and an input box.
- Every page works at 390 px wide, by keyboard alone, and in dark mode. Motion stops for `prefers-reduced-motion`.
- Always say Lanes is independent and not affiliated with Anthropic.
