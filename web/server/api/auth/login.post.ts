import type { CurrentUser, SignInResponse } from '~~/app/types/api'

/**
 * Signs in against the PayRail API and keeps the access token in the encrypted session cookie. The browser gets back
 * only who they are and what they may do.
 */
export default defineEventHandler(async (event) => {
  const body = await readBody<{ email?: string, password?: string }>(event)
  const config = useRuntimeConfig(event)
  const base = config.payrailApiBase.replace(/\/$/, '')
  const forwarded = { 'X-Forwarded-For': clientAddress(event) }

  const signIn = await $fetch.raw<SignInResponse>(`${base}/api/v1/auth/login`, {
    method: 'POST',
    body: { email: body?.email ?? '', password: body?.password ?? '' },
    headers: forwarded,
    ignoreResponseError: true,
  })
  if (!signIn.ok || !signIn._data) {
    const problem = signIn._data as unknown as { detail?: string } | undefined
    throw createError({
      statusCode: signIn.status === 429 ? 429 : 401,
      statusMessage: signIn.status === 429 ? 'Too many sign-in attempts. Wait a minute and try again.' : (problem?.detail ?? 'Sign-in failed.'),
    })
  }

  const user = await $fetch<CurrentUser>(`${base}/api/v1/me`, {
    headers: { ...forwarded, Authorization: `Bearer ${signIn._data.accessToken}` },
  })

  const session = await usePayRailSession(event)
  await session.update({ accessToken: signIn._data.accessToken, expiresOnUtc: signIn._data.expiresOnUtc, user })
  return user
})
