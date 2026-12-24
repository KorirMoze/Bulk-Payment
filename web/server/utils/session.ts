import type { H3Event } from 'h3'
import type { CurrentUser } from '~~/app/types/api'

/**
 * What the web server remembers about a signed-in person, in an encrypted, httpOnly cookie. The browser can't read it:
 * the PayRail access token never reaches page JavaScript. NUXT_SESSION_PASSWORD (32+ characters) encrypts it.
 */
export interface PayRailSession {
  accessToken?: string
  expiresOnUtc?: string
  user?: CurrentUser
}

export function usePayRailSession(event: H3Event) {
  const config = useRuntimeConfig(event)
  if (!config.sessionPassword || config.sessionPassword.length < 32) {
    throw createError({ statusCode: 500, statusMessage: 'NUXT_SESSION_PASSWORD (32+ characters) is not set on the web server.' })
  }

  return useSession<PayRailSession>(event, {
    name: 'payrail_session',
    password: config.sessionPassword,
    maxAge: 60 * 60 * 8,
    cookie: { httpOnly: true, sameSite: 'lax', secure: !import.meta.dev, path: '/' },
  })
}

/** The signed-in session, or null when there is none or the access token has run out (the session is then cleared). */
export async function getSignedInSession(event: H3Event) {
  const session = await usePayRailSession(event)
  const { accessToken, expiresOnUtc, user } = session.data
  if (!accessToken || !user || !expiresOnUtc || Date.parse(expiresOnUtc) <= Date.now()) {
    if (accessToken) {
      await session.clear()
    }
    return null
  }
  return { session, accessToken, user }
}

/** The browser's address, passed to the API so its sign-in limit and audit log see the person, not this server. */
export function clientAddress(event: H3Event) {
  return getRequestIP(event, { xForwardedFor: false }) ?? ''
}
