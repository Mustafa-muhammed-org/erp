import colors from 'tailwindcss/colors';

/* Firmont / Inbex Electric Indigo scale (#6000FF at 600). Overrides Tailwind's default
   indigo, which is a different colour. `blue` points at the same scale so the legacy
   blue accents across screens render as the one brand accent; `slate` points at zinc
   so neutrals match Inbex's neutral canvas. See .agents/skills/design-system §2. */
const brandIndigo = {
  50: '#f5f0ff',
  100: '#ece2ff',
  200: '#dac4ff',
  300: '#c19aff',
  400: '#a269ff',
  500: '#8138ff',
  600: '#6000FF',
  700: '#5200db',
  800: '#4300b3',
  900: '#36008f',
  950: '#1a0044',
};

/* Token colours are CSS variables (oklch / hex), which Tailwind 3 cannot split into
   channels, so modifiers like `bg-primary/10` used to generate no CSS at all. Each token
   is a function that applies the opacity with color-mix instead. */
const token = (name: string) => ({ opacityValue }: { opacityValue?: string }) =>
  opacityValue === undefined || opacityValue === '1'
    ? `var(--${name})`
    : `color-mix(in oklch, var(--${name}) calc(${opacityValue} * 100%), transparent)`;

/** @type {import('tailwindcss').Config} */
export default {
  darkMode: ['class'],
  content: [
    './index.html',
    './src/**/*.{js,ts,jsx,tsx}',
    './app/**/*.{ts,tsx}',
    './components/**/*.{ts,tsx}'
  ],
  theme: {
    extend: {
      fontFamily: {
        sans: ['"Thmanyah Sans"', 'sans-serif'],
        arabic: ['"Thmanyah Sans"', 'sans-serif'],
        mono: ['"Thmanyah Sans"', 'sans-serif'],
      },
      colors: {
        indigo: brandIndigo,
        blue: brandIndigo,
        slate: colors.zinc,
        brand: { ...brandIndigo, DEFAULT: brandIndigo[600], amber: '#F59E0B' },
        chart: {
          1: token('chart-1'),
          2: token('chart-2'),
          3: token('chart-3'),
          4: token('chart-4'),
          5: token('chart-5'),
        },
        border: token('border'),
        input: token('input'),
        ring: token('ring'),
        background: token('background'),
        foreground: token('foreground'),
        primary: {
          DEFAULT: token('primary'),
          foreground: token('primary-foreground'),
        },
        secondary: {
          DEFAULT: token('secondary'),
          foreground: token('secondary-foreground'),
        },
        destructive: {
          DEFAULT: token('destructive'),
          foreground: token('destructive-foreground'),
        },
        muted: {
          DEFAULT: token('muted'),
          foreground: token('muted-foreground'),
        },
        accent: {
          DEFAULT: token('accent'),
          foreground: token('accent-foreground'),
        },
        popover: {
          DEFAULT: token('popover'),
          foreground: token('popover-foreground'),
        },
        card: {
          DEFAULT: token('card'),
          foreground: token('card-foreground'),
        },
        sidebar: {
          DEFAULT: token('sidebar'),
          foreground: token('sidebar-foreground'),
          primary: token('sidebar-primary'),
          'primary-foreground': token('sidebar-primary-foreground'),
          accent: token('sidebar-accent'),
          'accent-foreground': token('sidebar-accent-foreground'),
          border: token('sidebar-border'),
        },
      },
      borderRadius: {
        xl: 'calc(var(--radius) + 4px)',
        lg: 'var(--radius)',
        md: 'calc(var(--radius) - 2px)',
        sm: 'calc(var(--radius) - 4px)',
      },
      boxShadow: {
        '2xs': '0 1px 0 0 rgb(0 0 0 / 0.04)',
        xs: '0 1px 2px 0 rgb(0 0 0 / 0.05)',
        card: 'var(--shadow-card)',
        hover: 'var(--shadow-hover)',
        elevated: 'var(--shadow-elevated)',
      },
      transitionTimingFunction: {
        'out-quint': 'cubic-bezier(0.22, 1, 0.36, 1)',
      },
      keyframes: {
        'soft-zoom': {
          from: { opacity: '0', transform: 'scale(0.98)' },
          to: { opacity: '1', transform: 'none' },
        },
        'lift-in': {
          from: { opacity: '0', transform: 'translateY(-3px) scale(0.96)' },
          to: { opacity: '1', transform: 'none' },
        },
      },
      animation: {
        'soft-zoom': 'soft-zoom 200ms cubic-bezier(0.22, 1, 0.36, 1) both',
        'lift-in': 'lift-in 140ms cubic-bezier(0.22, 1, 0.36, 1) both',
      },
    },
  },
  plugins: [],
};
