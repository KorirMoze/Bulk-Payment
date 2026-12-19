# PayRail web

Nuxt 4 front end for PayRail: payouts overview, CSV upload and batch detail.

```bash
cp .env.example .env    # API base URL and tenant API key
npm install
npm run dev             # http://localhost:3000 (needs PayRail.Api and PayRail.Worker running)
npx nuxt typecheck
```

The browser only calls `/api/payrail/*` on this server. `server/api/payrail/[...path].ts` forwards an allowlist of
routes to the API and adds the key, which never reaches the browser. There is no sign-in yet: keep it on localhost.
More in [docs/ARCHITECTURE.md §11](../docs/ARCHITECTURE.md#11-web-app-web).
