import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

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
  test: {
    environment: 'jsdom',
    testTimeout: 15_000, // must exceed asyncUtilTimeout (src/test/setup.ts)
    environmentOptions: { jsdom: { url: 'http://localhost:3000' } },
    setupFiles: ['src/test/setup.ts'],
    include: ['src/**/*.test.{ts,tsx}'],
    restoreMocks: true,
    coverage: {
      provider: 'v8',
      include: ['src/**/*.{ts,tsx}'],
      exclude: ['src/**/*.test.{ts,tsx}', 'src/test/**', 'src/api/schema.d.ts', 'src/main.tsx'],
      reporter: ['text', 'lcov'],
      reportsDirectory: 'coverage',
      thresholds: { lines: 85, branches: 75 },
    },
  },
});
