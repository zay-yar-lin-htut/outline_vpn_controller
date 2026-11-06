# Central VPN Vue Client

Vue 3 + TypeScript control panel for the Central VPN Controller. The browser communicates only with the Central API; it never calls an Outline Management API.

## Requirements and development
Node.js 20+ and npm.

```sh
npm install
npm run dev
```

Vite listens at `http://localhost:5173`. Configure the exact origin using Central API `Client:AllowedOrigins` (default: `http://localhost:5173` and `http://127.0.0.1:5173`). Do not use wildcard CORS.

## Configuration
In Settings enter the Central API base URL (for example `http://localhost:8080`) and a Central Management API Key. The URL is retained in browser local storage; the key is retained in session storage for the current tab, so a page reload does not log the client out while closing the tab clears the credential. No credential is committed or sent to Outline from the browser.

## Checks and production build
```sh
npm run typecheck
npm test
npm run build
```

The production bundle is written to `dist/`.
