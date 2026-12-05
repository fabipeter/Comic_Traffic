import { defineConfig } from "vitest/config";
import react from "@vitejs/plugin-react";

const publicSiteUrlOverride = (process.env.VITE_PUBLIC_SITE_URL || "")
  .trim()
  .replace(/\/+$/, "");

const socialMetaUrlPlugin = {
  name: "comic-traffic-social-meta-url",
  transformIndexHtml(html: string) {
    if (!publicSiteUrlOverride) return html;
    return html.replaceAll("https://comictraffic.com", publicSiteUrlOverride);
  },
};

export default defineConfig({
  plugins: [react(), socialMetaUrlPlugin],
  server: {
    port: 3000,
    ...(publicSiteUrlOverride ? { allowedHosts: true as const } : {}),
    proxy: {
      "/api": {
        target: "http://127.0.0.1:5120",
        changeOrigin: true,
      },
    },
    headers: {
      "Permissions-Policy": "camera=(), microphone=(), geolocation=(), payment=(), usb=(), unload=*",
    },
  },
  preview: {
    port: 3000,
    ...(publicSiteUrlOverride ? { allowedHosts: true as const } : {}),
    headers: {
      "Permissions-Policy": "camera=(), microphone=(), geolocation=(), payment=(), usb=(), unload=*",
    },
  },
  build: {
    outDir: "build",
  },
  test: {
    environment: "jsdom",
    globals: true,
    setupFiles: "./src/setupTests.ts",
  },
});
