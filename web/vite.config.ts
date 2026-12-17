/// <reference types="vitest" />
import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";
import tailwindcss from "@tailwindcss/vite";
import path from "path";
import { readFileSync } from "fs";

const pkg = JSON.parse(readFileSync(path.resolve(__dirname, "package.json"), "utf-8")) as {
  version: string;
};
// Release builds set APP_VERSION (see build/build.ps1); dev falls back to package.json.
const appVersion = process.env.APP_VERSION ?? pkg.version;

const apiTarget = process.env.API_PROXY_TARGET ?? "http://localhost:5155";

export default defineConfig({
  plugins: [react(), tailwindcss()],
  resolve: {
    alias: {
      "@": path.resolve(__dirname, "src"),
    },
  },
  define: {
    __APP_VERSION__: JSON.stringify(appVersion),
  },
  server: {
    port: 5175,
    // The API serves its routes at its own root ("/auth/session"). "/api" is the mount point
    // the web app addresses it through, so the proxy strips it before forwarding: the same job
    // IIS does as the PathBase of a child application.
    proxy: {
      "/api": {
        target: apiTarget,
        changeOrigin: false,
        rewrite: (p) => p.replace(/^\/api/, ""),
      },
    },
  },
  test: {
    globals: true,
    environment: "jsdom",
    setupFiles: ["./src/test/setup.ts"],
    css: false,
  },
});
