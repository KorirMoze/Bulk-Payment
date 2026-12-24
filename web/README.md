# PayRail web

Nuxt 4 front end for PayRail: payouts overview, CSV upload and batch detail.

```bash
cp .env.example .env    # API base URL and NUXT_SESSION_PASSWORD (openssl rand -base64 32)
npm install
npm run dev             # http://localhost:3000 (needs PayRail.Api and PayRail.Worker running)
npx nuxt typecheck
```

People sign in at `/login` (`server/api/auth/*`). The access token is kept in an encrypted httpOnly cookie, and the
browser only calls `/api/payrail/*` on this server: `server/api/payrail/[...path].ts` forwards an allowlist of routes to
the API with the person's bearer token, which never reaches page JavaScript.
More in [docs/ARCHITECTURE.md §11](../docs/ARCHITECTURE.md#11-web-app-web).
