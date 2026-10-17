/** @type {import('tailwindcss').Config} */
export default {
  content: ["./index.html", "./src/**/*.{ts,tsx}"],
  theme: {
    extend: {
      colors: {
        // Selçuk Üniversitesi logosundan alınan renkler
        brand: {
          dark: "#2b2a29",
          gold: "#f9c71c",
          goldDark: "#c99a06",
          goldSoft: "#fef6d6",
        },
      },
      fontFamily: {
        sans: ["Inter", "system-ui", "Segoe UI", "Roboto", "sans-serif"],
      },
    },
  },
  plugins: [],
};
