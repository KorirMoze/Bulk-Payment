import tailwindcss from '@tailwindcss/vite'

// https://nuxt.com/docs/api/configuration/nuxt-config
export default defineNuxtConfig({
  compatibilityDate: '2025-07-15',
  devtools: { enabled: true },
  typescript: { strict: true },
  css: ['~/assets/css/main.css'],
  vite: { plugins: [tailwindcss()] },

  // Server-only settings. The browser never sees them: people sign in through server/api/auth, and every API call goes
  // through server/api/payrail with their access token from the encrypted session cookie.
  // Override with NUXT_PAYRAIL_API_BASE / NUXT_SESSION_PASSWORD (see .env.example).
  runtimeConfig: {
    payrailApiBase: 'http://localhost:5080',
    sessionPassword: '',
  },

  app: {
    head: {
      title: 'PayRail',
      htmlAttrs: { lang: 'en' },
      link: [
        { rel: 'preconnect', href: 'https://fonts.googleapis.com' },
        { rel: 'preconnect', href: 'https://fonts.gstatic.com', crossorigin: '' },
        {
          rel: 'stylesheet',
          href: 'https://fonts.googleapis.com/css2?family=Instrument+Sans:wght@400;500;600;700&family=Plus+Jakarta+Sans:wght@500;600;700&family=Spline+Sans+Mono:wght@400;500&display=swap',
        },
      ],
    },
  },
})
