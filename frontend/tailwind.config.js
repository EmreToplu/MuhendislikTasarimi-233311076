/** @type {import('tailwindcss').Config} */
export default {
  content: ["./index.html", "./src/**/*.{ts,tsx}"],
  theme: {
    extend: {
      colors: {
        // Ana renk beyaz, vurgu rengi turuncu
        brand: {
          dark: "#1c1917",     // metin / koyu öğeler
          gold: "#f97316",     // vurgu (turuncu)
          goldDark: "#ea580c", // vurgu - koyu
          goldSoft: "#fff7ed", // vurgu - çok açık zemin
        },
      },
      keyframes: {
        toastIn: { "0%": { opacity: "0", transform: "translateY(-8px)" }, "100%": { opacity: "1", transform: "translateY(0)" } },
      },
      fontFamily: {
        sans: ["Inter", "system-ui", "Segoe UI", "Roboto", "sans-serif"],
      },
    },
  },
  plugins: [],
};
