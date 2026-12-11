---
name: Cinematic Noir
colors:
  surface: '#131313'
  surface-dim: '#131313'
  surface-bright: '#393939'
  surface-container-lowest: '#0e0e0e'
  surface-container-low: '#1b1b1b'
  surface-container: '#1f1f1f'
  surface-container-high: '#2a2a2a'
  surface-container-highest: '#353535'
  on-surface: '#e2e2e2'
  on-surface-variant: '#d3c5ac'
  inverse-surface: '#e2e2e2'
  inverse-on-surface: '#303030'
  outline: '#9b8f79'
  outline-variant: '#4f4633'
  surface-tint: '#f7be1d'
  primary: '#ffd165'
  on-primary: '#3f2e00'
  primary-container: '#eab308'
  on-primary-container: '#604700'
  inverse-primary: '#785a00'
  secondary: '#c8c6c5'
  on-secondary: '#313030'
  secondary-container: '#474746'
  on-secondary-container: '#b7b5b4'
  tertiary: '#d6d7d7'
  on-tertiary: '#2f3131'
  tertiary-container: '#babbbb'
  on-tertiary-container: '#494b4b'
  error: '#ffb4ab'
  on-error: '#690005'
  error-container: '#93000a'
  on-error-container: '#ffdad6'
  primary-fixed: '#ffdf9a'
  primary-fixed-dim: '#f7be1d'
  on-primary-fixed: '#251a00'
  on-primary-fixed-variant: '#5a4300'
  secondary-fixed: '#e5e2e1'
  secondary-fixed-dim: '#c8c6c5'
  on-secondary-fixed: '#1c1b1b'
  on-secondary-fixed-variant: '#474746'
  tertiary-fixed: '#e2e2e2'
  tertiary-fixed-dim: '#c6c6c7'
  on-tertiary-fixed: '#1a1c1c'
  on-tertiary-fixed-variant: '#454747'
  background: '#131313'
  on-background: '#e2e2e2'
  surface-variant: '#353535'
typography:
  display-lg:
    fontFamily: Sora
    fontSize: 48px
    fontWeight: '700'
    lineHeight: 56px
    letterSpacing: -0.02em
  headline-lg:
    fontFamily: Sora
    fontSize: 32px
    fontWeight: '600'
    lineHeight: 40px
    letterSpacing: -0.01em
  headline-lg-mobile:
    fontFamily: Sora
    fontSize: 24px
    fontWeight: '600'
    lineHeight: 32px
  headline-md:
    fontFamily: Sora
    fontSize: 24px
    fontWeight: '600'
    lineHeight: 32px
  body-lg:
    fontFamily: Sora
    fontSize: 18px
    fontWeight: '400'
    lineHeight: 28px
  body-md:
    fontFamily: Sora
    fontSize: 16px
    fontWeight: '400'
    lineHeight: 24px
  label-md:
    fontFamily: Sora
    fontSize: 14px
    fontWeight: '600'
    lineHeight: 20px
    letterSpacing: 0.05em
  label-sm:
    fontFamily: Sora
    fontSize: 12px
    fontWeight: '500'
    lineHeight: 16px
    letterSpacing: 0.02em
rounded:
  sm: 0.125rem
  DEFAULT: 0.25rem
  md: 0.375rem
  lg: 0.5rem
  xl: 0.75rem
  full: 9999px
spacing:
  base: 8px
  container-max: 1440px
  gutter: 24px
  margin-desktop: 64px
  margin-mobile: 20px
  section-gap: 80px
---

## Brand & Style

The design system embodies a premium, "Cinematic Noir" aesthetic tailored for a high-end Director's Suite. The brand personality is authoritative, sophisticated, and focused, intentionally minimizing interface noise to let the creative content take center stage. 

The visual style is a fusion of **Extreme Minimalism** and **High-Contrast Modernism**. By utilizing a "True Black" foundation, the UI creates an infinite sense of depth where the boundaries of the screen disappear. The emotional response should be one of exclusivity and precision—evoking the feeling of a professional color grading suite or a luxury private screening room. High-contrast accents are used sparingly to guide the eye to critical actions without disrupting the immersive dark environment.

## Colors

The palette is strictly curated to emphasize luxury and focus.

- **Primary (#eab308):** A cinematic gold used exclusively for primary actions, active states, and critical highlights. It provides a sharp, energetic contrast against the void.
- **Neutral/Surface (#000000):** The bedrock of the system. True black is used for the main background to maximize OLED efficiency and visual depth.
- **Secondary/Container (#1a1a1a):** A slightly elevated charcoal grey used for structural elements, cards, and input backgrounds to create subtle separation from the true black base.
- **Tertiary/Text (#ffffff):** Pure white used for high-level headings and critical information to ensure maximum legibility.
- **Muted/Support (#71717a):** A neutral zinc used for secondary text and borders to maintain a low-profile hierarchy.

## Typography

The system utilizes **Sora** across all levels to leverage its geometric clarity and modern technical feel. 

- **Headlines:** Set with tight letter-spacing and bold weights to command attention. For the "Director" feel, use `display-lg` sparingly for section titles.
- **Body:** Prioritize legibility with ample line-height (`1.5x`). Standard body text should use the Zinc/Muted color to avoid "vibrating" against the pure black background, switching to White only for emphasis.
- **Labels:** Always uppercase or capitalized with increased letter-spacing to distinguish them from body content, appearing as metadata or navigational cues.

## Layout & Spacing

This design system employs a **Fixed Grid** philosophy for desktop to maintain the composed, intentional feel of a cinematic frame, while transitioning to a fluid model for mobile.

- **Desktop (1440px+):** A 12-column grid with generous 64px margins. Content is often centered or offset to create an editorial feel.
- **Tablet (768px - 1439px):** An 8-column grid with 40px margins.
- **Mobile (<767px):** A 4-column fluid grid. Margins shrink to 20px, and vertical stack spacing is tightened.
- **Spacing Rhythm:** Based on an 8px linear scale. Large "Negative Space" is a functional component of the brand, used to separate distinct workflow phases without the need for heavy borders.

## Elevation & Depth

In a "True Black" environment, traditional shadows are ineffective. Elevation is conveyed through **Tonal Layers** and **Sharp Outlines**:

- **Level 0 (Base):** #000000. For the main background canvas.
- **Level 1 (Surface):** #1a1a1a. For cards, sidebars, and navigation bars.
- **Level 2 (Floating):** #262626. For tooltips, dropdowns, and modals. These elements should also use a subtle 1px border (#3f3f46) to ensure definition against Level 1 surfaces.
- **Interactions:** Use the Primary Gold (#eab308) as a "Glow" or high-contrast border rather than a shadow to indicate focus or selection.

## Shapes

The shape language is **Soft (0.25rem)**, leaning towards a sharp, professional industrial look. 

- **Buttons & Inputs:** Use the base 4px (0.25rem) radius. This provides just enough softness to feel modern without losing the precision of a professional tool.
- **Media Containers:** Large video thumbnails or image previews may use `rounded-lg` (8px) to frame the content elegantly.
- **Avatars:** Strictly circular to contrast against the predominantly rectangular grid.

## Components

- **Buttons:** 
    - *Primary:* Solid Gold (#eab308) with Black text. No shadow, 4px radius.
    - *Secondary:* Ghost style with White text and a 1px Zinc border.
- **Input Fields:** Background #1a1a1a, 1px Zinc border. On focus, the border transitions to Gold with a subtle 2px outer glow.
- **Chips/Badges:** Small, uppercase labels with a #262626 background. For "Live" or "Active" status, use a Gold dot indicator.
- **Cards:** No shadows. Use #1a1a1a background with 0px or 1px Zinc border. Internal padding should be generous (24px+).
- **Progress Bars / Timeline:** Use a #262626 track with a Gold fill. The "Playhead" should be a sharp white vertical line for maximum precision.
- **Navigation:** Top-tier navigation should be minimal, using text labels in `label-md` with Gold underlines only for the active state.