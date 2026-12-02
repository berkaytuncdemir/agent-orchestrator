import { defineConfig, loadEnv } from 'vite';
import react from '@vitejs/plugin-react';

// The dev server proxies REST and SignalR traffic to the ASP.NET Core API, so the browser talks
// to a single origin. VITE_API_PROXY_TARGET overrides the backend address (default: port 5080).
export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), '');
  const target = env.VITE_API_PROXY_TARGET || 'http://localhost:5080';

  return {
    plugins: [react()],
    server: {
      port: 5173,
      strictPort: true,
      proxy: {
        '/api': { target, changeOrigin: true },
        '/health': { target, changeOrigin: true },
        '/hubs': { target, changeOrigin: true, ws: true },
      },
    },
    build: {
      sourcemap: true,
      rollupOptions: {
        onwarn(warning, warn) {
          // @microsoft/signalr ships /*#__PURE__*/ comments in positions Rollup ignores; harmless.
          if (warning.code === 'INVALID_ANNOTATION' && warning.id?.includes('@microsoft/signalr')) {
            return;
          }
          warn(warning);
        },
        output: {
          manualChunks(id) {
            if (!id.includes('node_modules')) {
              return undefined;
            }
            if (/[\\/]node_modules[\\/](react|react-dom|scheduler)[\\/]/.test(id)) {
              return 'react';
            }
            if (id.includes('@xyflow') || id.includes('d3-')) {
              return 'flow';
            }
            if (/recharts|victory-vendor|react-smooth|decimal\.js|lodash|eventemitter3/.test(id)) {
              return 'charts';
            }
            if (id.includes('@microsoft/signalr')) {
              return 'signalr';
            }
            if (/react-markdown|remark|rehype|micromark|mdast|hast|unified|unist|vfile/.test(id)) {
              return 'markdown';
            }
            return 'vendor';
          },
        },
      },
    },
  };
});
