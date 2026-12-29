# DAFE Productions brand assets

Official mark and lockup for **DAFE Productions**, used by Headroom and in its documentation.

| File | Format | Use |
| --- | --- | --- |
| `dafe-mark.svg` | Vector mark, 256 × 256 viewBox | **Primary mark.** Works on light and dark surfaces because the gradient "D" and play symbol sit inside a dark rounded tile. `build.cmd` copies this file to `dist/ui/assets/dafe-mark.svg` for the app title bar, boot screen, and Settings About card. |
| `dafe-mark.png` | PNG, 512 × 512, transparent corners | Raster version of the primary mark for store listings, avatars, and documents. |
| `dafe-lockup.svg` | Vector lockup, 420 × 176 viewBox | Horizontal mark plus "DAFE / PRODUCTIONS" wordmark. Uses a light wordmark and is intended for **dark backgrounds**. |
| `dafe-lockup.png` | PNG, 840 × 352, transparent background | Raster lockup for **dark backgrounds** only. The "DAFE" wordmark is near-white and will not be readable on light surfaces. Use `dafe-mark.svg` or `dafe-mark.png` there. |

## Colours

| Role | Value |
| --- | --- |
| Background ink | `#0D1214` → `#121C16` |
| Primary accent (lime) | `#CDF564` |
| Secondary accent (mint) | `#6FE3C0` |
| Accent gradient | `#ECFFAA` → `#6FE3C0` |
| Light text | `#F6F9F2` |

## Usage notes

- Keep clear space around the mark equal to at least one quarter of its height.
- Do not stretch, rotate, recolor, or add effects to the mark or wordmark.
- Use the SVG files where possible; the PNG exports are for places that do not accept SVG.
- The lockup's light wordmark needs a dark background (for example `#090C0E`).
- Game names and logos shown inside Headroom belong to their respective owners and are not part of the DAFE Productions brand.
