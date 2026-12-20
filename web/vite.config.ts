import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

// Dev: the SPA and the API share one origin through the proxy, so the HttpOnly refresh cookie
// (Path=/api/auth, SameSite=Strict) works without CORS. Production serves both behind one host (S12).
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    strictPort: true,
    proxy: { '/api': { target: process.env.API_URL ?? 'http://127.0.0.1:5103', changeOrigin: false } },
  },
  build: { sourcemap: false, target: 'es2022', cssCodeSplit: true },
});
