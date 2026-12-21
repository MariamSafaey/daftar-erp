/// <reference types="vite/client" />

interface ImportMetaEnv {
  /** Absolute API root for a split deployment, e.g. https://api.example.com/api/v1 */
  readonly VITE_API_BASE?: string
  /** Absolute SignalR hub URL, e.g. https://api.example.com/hubs/notifications */
  readonly VITE_HUB_URL?: string
}

interface ImportMeta {
  readonly env: ImportMetaEnv
}
