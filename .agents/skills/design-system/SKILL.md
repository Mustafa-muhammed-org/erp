---
name: design-system
description: Use for any visual or UI work — colors, typography, spacing, radius, shadows, icons, components (buttons, inputs, selects, dialogs, tables, badges, toasts), layout shell (sidebar rail, header, canvas), empty/error/loading states, dark mode, motion and animation — in the web dashboard, the Flutter app or printed/desktop surfaces. The ERP shares one visual identity with Inbex (Firmont product family); this skill defines that identity, its exact tokens, and how to apply it here.
---

# Firmont design system (shared with Inbex)

The ERP and Inbex are products of the same company and must look and feel like one family. **Inbex is the reference implementation.** When this skill and Inbex disagree on a token value, Inbex's current values win; update this file in the same change.

Reference files in the Inbex repository (`Firmont-Limited/Inbex`; local checkout may be at `~/Desktop/support`):
- Tokens and base styles: `frontend/src/index.css`
- Font faces: `frontend/src/fonts.css`, files in `frontend/public/fonts/thmanyah-sans-*.woff2`
- Components: `frontend/src/components/ui/*` (shadcn/ui, style `new-york`, base color `neutral`, CSS variables)
- Icons: `frontend/src/components/shared/HugeiconsAdapter.tsx` (Hugeicons behind lucide-style names)
- Motion language: `frontend/src/lib/tabMotion.ts`
- Shell: `frontend/src/components/dashboard/layout/DashboardSidebar.tsx`, `DashboardTopHeader.tsx`

## 1. Design philosophy

1. **Calm canvas, one accent.** Neutral surfaces (white / zinc in light, deep violet-black in dark) with a single brand color, Electric Indigo `#6000FF`. The accent marks what matters: the primary action, the active place, focus, selection. Everything else is neutral.
2. **One typeface.** Thmanyah Sans for Arabic, Latin and digits, everywhere: UI, tables, receipts, emails. No second font for headings or numbers.
3. **Quiet density.** Work tools show a lot of information calmly: small, confident type (`text-xs` for most UI, 10–11 px for meta labels), generous spacing between groups, little decoration inside them.
4. **Soft geometry.** Rounded surfaces (`rounded-xl` controls, `rounded-2xl` panels, `rounded-full` chips and avatars), hairline borders, almost no shadow. Depth comes from surface color and borders, not heavy shadows.
5. **Status by tint, not by paint.** States use a tinted background, a matching border and colored text (`bg-emerald-500/10 border-emerald-500/20 text-emerald-600`), never solid saturated blocks.
6. **Glass only where something floats.** Blur and translucency for overlays, popovers, splash and floating panels — not for ordinary content cards.
7. **Short, soft motion.** ~140–250 ms, eased or tightly sprung, only `transform` and `opacity`, always respecting reduced motion. Motion explains a change; it never decorates.
8. **RTL-first, both themes equal.** Every screen is designed for Arabic (RTL) and English (LTR), light and dark, with the same care. A screen that only works in one is unfinished.
9. **Components, not one-offs.** Every button, input, select, dialog, tooltip and table comes from the shared component set. Visual consistency is enforced by reuse, not by copying class strings.

## 2. Tokens (copy exactly)

Light (`:root`):

| Token | Value |
|---|---|
| `--background` | `#EFF0EB` |
| `--canvas-gradient` | `linear-gradient(180deg, #E8E3FB 0%, #EFEBF7 40%, #EFF0EB 100%)` |
| `--foreground` | `oklch(0.145 0 0)` |
| `--card`, `--popover` | `oklch(1 0 0)` |
| `--card-foreground`, `--popover-foreground` | `oklch(0.145 0 0)` |
| `--primary` | `oklch(0.51 0.31 282.5)` (= `#6000FF`) |
| `--primary-foreground` | `oklch(0.985 0 0)` |
| `--secondary` / `--secondary-foreground` | `oklch(0.967 0.001 286.375)` / `oklch(0.21 0.006 285.885)` |
| `--muted` / `--muted-foreground` | `oklch(0.97 0 0)` / `oklch(0.556 0 0)` |
| `--accent` / `--accent-foreground` | `oklch(0.97 0 0)` / `oklch(0.205 0 0)` |
| `--destructive` / `--destructive-foreground` | `oklch(0.577 0.245 27.325)` / `oklch(0.985 0 0)` |
| `--border`, `--input` | `oklch(0.922 0 0)` |
| `--ring` | `oklch(0.51 0.31 282.5 / 50%)` |
| `--chart-1…5` | `oklch(0.75 0.15 282.5)`, `oklch(0.63 0.25 282.5)`, `oklch(0.51 0.31 282.5)`, `oklch(0.42 0.25 282.5)`, `oklch(0.35 0.18 282.5)` |
| `--radius` | `0.625rem` |
| `--sidebar-gradient` | `linear-gradient(180deg, var(--primary) 0%, #5b00f5 40%, #8741f7 65%, #EFF0EB 100%)` |

Dark (`.dark`):

| Token | Value |
|---|---|
| `--background` | `#282237` |
| `--canvas-gradient` | `linear-gradient(180deg, #312742 0%, #1c152a 35%, #0d0915 68%, #000000 100%)` |
| `--foreground` | `oklch(0.985 0 0)` |
| `--card`, `--popover` | `oklch(0.205 0 0)` |
| `--primary` | `oklch(0.51 0.31 282.5)` |
| `--secondary` | `oklch(0.274 0.006 286.033)` |
| `--muted` / `--muted-foreground` | `oklch(0.269 0 0)` / `oklch(0.708 0 0)` |
| `--accent` | `oklch(0.269 0 0)` |
| `--destructive` | `oklch(0.704 0.191 22.216)` |
| `--border` / `--input` | `oklch(1 0 0 / 10%)` / `oklch(1 0 0 / 15%)` |
| `--ring` | `oklch(0.51 0.31 282.5)` |
| `--sidebar-gradient` | `linear-gradient(180deg, oklch(0.36 0.20 282.5) 0%, #15111e 50%, #000000 100%)` |

Brand indigo scale (overrides Tailwind's default `indigo`, which is a **different** color): `50 #f5f0ff`, `100 #ece2ff`, `200 #dac4ff`, `300 #c19aff`, `400 #a269ff`, `500 #8138ff`, `600 #6000FF`, `700 #5200db`, `800 #4300b3`, `900 #36008f`, `950 #1a0044`. Amber accent `#F59E0B`.

Base styles: selection `rgba(96,0,255,0.25)` with `#6000FF` text (dark: `0.4` / `#dac4ff`); headings and bold text `letter-spacing: -0.01em`; thin scrollbars (5 px, thumb `rgba(9,9,11,0.18)`, dark `rgba(255,255,255,0.08)`); body background `var(--canvas-gradient)` fixed; antialiased text.

## 3. Typography

- Family: `'Thmanyah Sans', sans-serif` for sans, serif **and** mono. Weights 300, 400, 500, 600–700 (bold file), 800–900 (black file), `font-display: swap`.
- Scale in use: meta labels and chips `text-[10px]`–`text-[11px]` (bold), body and controls `text-xs` (12 px), emphasized body `text-[13px]`/`text-sm`, section titles `text-sm`/`text-base` bold, page titles `text-lg`–`text-xl` bold. Avoid sizes above `text-2xl` inside the app (marketing pages excepted).
- Weights: 400 body, 600–700 labels and buttons, 800 for small uppercase/emphasis chips. Never 300 for small text.
- Numbers: same family. Amount columns use `tabular-nums`; verify digits align with Thmanyah Sans in the real table, and if they don't, align amounts in fixed-width end-aligned cells.
- Codes (SKU, barcode, invoice no., phone): `dir="ltr"`, same family (not a monospace font), optionally `tracking-wide`.

## 4. Shape, borders, elevation

| Element | Radius | Border | Shadow |
|---|---|---|---|
| Buttons, inputs, selects, segmented controls | `rounded-xl` (dense: `rounded-lg`) | `border-input` | none / `shadow-2xs` |
| Panels, cards, table containers, alerts | `rounded-2xl` | `border-zinc-200/80` · dark `border-white/[0.06]` (or `border-border`) | `shadow-2xs` |
| Dialogs, large floating panels | `rounded-[22px]`–`rounded-3xl` | same hairline | `shadow-2xl` only for floating |
| Chips, badges, avatars, toggles | `rounded-full` (avatars in rails `rounded-[10px]`) | tinted `…-500/20` | none |

Dividers inside panels: `divide-y divide-zinc-200/70 dark:divide-white/[0.06]`. Panel header strip: `bg-zinc-50/50 dark:bg-zinc-800/30`. Prefer the semantic tokens (`border-border`, `bg-card`, `bg-muted`) over raw zinc where a token exists.

## 5. Color usage

- **Primary (`bg-primary`, `text-primary`, brand indigo scale):** primary button, active nav item, selected tab/segment, focus ring, links, key highlights in charts. One primary button per view region.
- **Neutrals:** text `foreground` / `muted-foreground`; surfaces `card`, `muted`, `secondary`.
- **Status tints:** success `emerald`, warning `amber`, danger `rose`/`destructive`, info `sky` or brand `indigo`. Pattern: `bg-{c}-500/10 border border-{c}-500/20 text-{c}-600 dark:text-{c}-400`.
- **Money (ERP addition):** incoming/positive amounts `text-emerald-600 dark:text-emerald-400`, outgoing/negative `text-rose-600 dark:text-rose-400`, neutral totals in `foreground`. Never rely on color alone: keep the sign or a label.
- **Charts:** `--chart-1…5` (indigo ramp) for series; status colors only for status.
- **Never** hardcode hex in components (`bg-[#6000FF]`, `text-[#5200db]`) — Inbex still has some of these; do not copy them. Use `bg-primary`, `hover:bg-primary/90`, or the `indigo-*` brand scale.

## 6. Components

The component set is **shadcn/ui (new-york, neutral, CSS variables)** with Radix primitives, `class-variance-authority`, `clsx` + `tailwind-merge` (`cn()`), exactly as in Inbex `frontend/src/components/ui/`.

Rules once the set exists in this app:
- No raw `<button>`, `<input>`, `<select>`, `<textarea>`, or hand-built modals/tooltips/dropdowns with ad-hoc classes. Import from `@/components/ui/*`.
- Need a variant? Add it to the component's `cva` variants, not as a one-off class string.
- Keep the Inbex component APIs and variant names (`default`, `destructive`, `outline`, `secondary`, `ghost`, `link`; sizes `default`, `sm`, `lg`, `icon`) so code and muscle memory transfer between products.

Recurring patterns (build them once as components):
- **Page/section header:** icon (brand color) + bold title + optional count chip + one-line muted description; actions at the inline end.
- **Toolbar:** search input (`rounded-xl text-xs` with icon at inline start), filters, view toggle as a segmented control (`bg-zinc-200/70 dark:bg-zinc-800 p-0.5 rounded-xl`, active item `bg-card shadow-2xs text-primary`).
- **Data panel:** `rounded-2xl` card, header strip, divided rows, empty state inside.
- **Empty state:** centered muted icon (`w-8 h-8 opacity-60`), bold `text-xs` title, `text-[11px]` muted hint, one primary action.
- **Alert:** tinted status pattern, `rounded-2xl p-3.5 text-xs font-semibold`, icon at inline start.
- **Loading:** skeletons matching the final layout (Inbex `Skeleton`), not spinners for whole screens.
- **Error:** inline error with retry inside the failed widget (error boundary per widget), never a blank screen.

## 7. Icons

- **Hugeicons** (`@hugeicons/react` `HugeiconsIcon` + `@hugeicons/core-free-icons`). Default size 16, stroke width **1.8**; 18–20 in rails and headers. No lucide, heroicons or emoji icons in new code.
- Icons inherit text color; brand-colored icons only to mark a section title or active state.
- Directional icons (arrows, chevrons, back) flip in RTL; non-directional ones don't.

## 8. Layout shell

- Full-viewport app with the **canvas gradient** behind everything (`workspace-canvas-bg`).
- **Slim icon rail** on the inline-start edge (Inbex: 54 px), brand gradient (`sidebar-brand-gradient`), module icons with tooltips, active indicator that glides between items; workspace/tenant switcher at the top, profile/theme menu at the bottom.
- **Top header** inside the content area: page title/breadcrumb, search, notifications, profile on small screens.
- Content sits in cards on the canvas. Maximum readable widths for forms; tables may use full width.
- Responsive: phone (drawer navigation, 44×44 px touch targets), tablet (split views/drawers), 13–14" laptops (no hidden primary actions), wide screens.
- ERP note: the ERP has many more modules than Inbex. Use the rail for top-level modules (Sales, Inventory, Purchasing, Finance, Reports, Settings) and a secondary sub-navigation inside each module, rather than a long text sidebar.

## 9. Motion

- **View/tab switch:** soft zoom — fade in while scaling 0.98 → 1, ~200 ms, ease-out-quint `cubic-bezier(0.22, 1, 0.36, 1)`. No direction travel, no blur.
- **Active indicators** (rail tile, segmented control, tabs): glide between items (Inbex `glideSpring`: stiffness 520, damping 42, mass 0.9).
- **Content settle:** stiffness 380, damping 36, mass 0.85.
- **Tooltips/popovers:** 140 ms lift-in (`opacity 0 → 1`, `translateY(-3px) scale(0.96) → none`).
- Only `transform` and `opacity`. Never animate width, height, top/left or margin.
- `prefers-reduced-motion: reduce` → short opacity fade only.
- Horizontal offsets multiply by `+1` (LTR) / `-1` (RTL).
- In this dashboard, use CSS transitions/keyframes with these curves unless the `motion` library has been approved and added.

## 10. Dark mode

`class="dark"` on `<html>` (Tailwind `darkMode: 'class'`), with a light/dark/system choice. Every new surface, border, chip and chart must be checked in both. Dark surfaces use the tokens above, not `bg-black` / `bg-gray-900`.

## 11. Applying this to the ERP (current gap and migration)

Current ERP dashboard: Tailwind 3 with the **same token names** (`--background`, `--primary`, `--card`, `--sidebar-*` in `web-dashboard/src/index.css`, mapped in `web-dashboard/tailwind.config.ts`) but different values: primary `#4f46e5` (Tailwind indigo, not brand indigo), slate neutrals, `lucide-react` icons, no shadcn/Radix, no motion library. **Font is already done:** Thmanyah Sans is self-hosted from `web-dashboard/src/assets/fonts/` through `src/fonts.css` (imported first in `src/main.tsx`) and is the `sans` family. JetBrains Mono, loaded from Google Fonts, is still the `mono` family and is used in `App.css` and in inline `fontFamily: 'monospace'` styles; moving those to Thmanyah Sans is a separate step.

Migration is a series of separate, confirmed tasks, in this order. Each one is verified with screenshots in light/dark × Arabic/English next to the matching Inbex screen:

1. **Tokens:** replace the token values in `src/index.css` with §2 (light and dark), and add the brand `indigo` scale plus `--canvas-gradient`/`--sidebar-gradient`. This changes only how things look; no layout edits. (The font part of this step is done; only the `mono` family is left.)
2. **Icons:** add `@hugeicons/react` and `@hugeicons/core-free-icons`, copy Inbex `HugeiconsAdapter.tsx`, and point existing `lucide-react` imports at the adapter (alias or import change) so every icon switches at once; extend the adapter for any missing names.
3. **Components:** add `@radix-ui/*`, `class-variance-authority`, `clsx`, `tailwind-merge`, a `cn()` helper and the `@/` path alias; copy the needed `components/ui/*` files from Inbex unchanged.
4. **Shell:** rail + header + canvas as in §8.
5. **Screens:** convert screen by screen when they are touched for other reasons or in planned UI passes; never mass-restyle unrelated screens inside a feature change.

New dependencies in steps 2–3 need the owner's approval (rule 22 in `AGENTS.md`).

## 12. Other surfaces

- **Flutter app:** `ThemeData` with the same palette (primary `#6000FF`, light background `#EFF0EB`, card white; dark background `#282237`, card `#171717` = `oklch(0.205 0 0)`, muted `#262626` = `oklch(0.269 0 0)`), Thmanyah Sans bundled as an asset font family, radii 10/12/16, Hugeicons Flutter package if adopted, same status tint pattern.
- **Receipts and labels (`desktop-host`):** monochrome. Render Arabic lines as raster images using Thmanyah Sans so shaping and identity match; company name bold, totals larger, hairline separators.
- **Emails/PDFs** generated by the ERP follow Inbex's email family (same font, indigo accent, neutral layout).

## 13. Review checklist

- [ ] Only tokens / brand scale; no hex in components; no Tailwind default `indigo`/`violet` standing in for the brand color.
- [ ] Thmanyah Sans everywhere; no other font loaded.
- [ ] Shared components used; no raw controls with ad-hoc classes (once the set exists).
- [ ] Hugeicons at stroke 1.8; directional icons flip in RTL.
- [ ] Radii/borders/shadows per §4; status uses tints.
- [ ] Looks right in light and dark, Arabic and English, phone and laptop.
- [ ] Motion is transform/opacity only, ≤ 250 ms, reduced-motion respected.
- [ ] Side-by-side with a comparable Inbex screen, it reads as the same product family.
