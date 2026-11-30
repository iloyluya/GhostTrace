import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// Geliştirme sırasında /api ve /hubs istekleri ASP.NET Core backend'ine yönlendirilir.
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: {
      '/api': { target: 'http://localhost:5080', changeOrigin: true },
      '/hubs': { target: 'http://localhost:5080', changeOrigin: true, ws: true },
    },
  },
  build: {
    outDir: 'dist',
    chunkSizeWarningLimit: 1200,
  },
});
