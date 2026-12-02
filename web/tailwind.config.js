import typography from '@tailwindcss/typography';

/** @type {import('tailwindcss').Config} */
export default {
  content: ['./index.html', './src/**/*.{ts,tsx}'],
  darkMode: 'class',
  theme: {
    extend: {
      fontFamily: {
        sans: ['Inter', 'ui-sans-serif', 'system-ui', 'sans-serif'],
        mono: ['"JetBrains Mono"', 'ui-monospace', 'SFMono-Regular', 'Menlo', 'monospace'],
      },
      colors: {
        surface: {
          950: '#07090d',
          900: '#0b0e14',
          850: '#10141c',
          800: '#151a24',
          700: '#1e2531',
          600: '#2a3342',
        },
      },
      keyframes: {
        'node-glow': {
          '0%, 100%': { boxShadow: '0 0 0 1px var(--glow), 0 0 12px 0 var(--glow-soft)' },
          '50%': { boxShadow: '0 0 0 1px var(--glow), 0 0 28px 4px var(--glow-soft)' },
        },
        'slide-in': {
          from: { transform: 'translateX(100%)' },
          to: { transform: 'translateX(0)' },
        },
        'slide-in-left': {
          from: { transform: 'translateX(-100%)' },
          to: { transform: 'translateX(0)' },
        },
        'fade-in': {
          from: { opacity: '0', transform: 'scale(0.98)' },
          to: { opacity: '1', transform: 'scale(1)' },
        },
      },
      animation: {
        'node-glow': 'node-glow 1.8s ease-in-out infinite',
        'slide-in': 'slide-in 180ms ease-out',
        'slide-in-left': 'slide-in-left 180ms ease-out',
        'fade-in': 'fade-in 140ms ease-out',
      },
    },
  },
  plugins: [typography],
};
