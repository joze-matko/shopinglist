import path from 'node:path'
import { defineConfig } from 'vitest/config'

const testsDir = path.resolve(import.meta.dirname, '../../tests/frontend')

export default defineConfig({
  resolve: { alias: { '@': path.resolve(import.meta.dirname, './src') } },
  define: { __APP_VERSION__: '"test"' },
  server: { fs: { allow: [path.resolve(import.meta.dirname, '../..')] } },
  test: {
    root: import.meta.dirname,
    dir: testsDir,
    environment: 'jsdom',
    include: ['**/*.test.ts'],
    setupFiles: ['fake-indexeddb/auto'],
  },
})
