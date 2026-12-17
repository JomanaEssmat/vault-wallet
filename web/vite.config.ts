import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

const api = 'http://localhost:5119';

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    strictPort: true,
    // The browser only ever talks to this origin; Vite forwards API calls to ASP.NET.
    // Same origin means no CORS configuration on the API, and the auth cookie just works.
    proxy: {
      '/api': api,
      '/health': api,
    },
  },
});
