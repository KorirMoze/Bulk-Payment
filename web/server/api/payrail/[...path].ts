/**
 * Server-side proxy to the PayRail API. It sends the signed-in person's access token (kept in the encrypted session
 * cookie, never in the browser) and forwards only the calls the screens use. Bodies stream through in both directions
 * (CSV upload, CSV export). The API checks the person's roles on every call; this allowlist only narrows what the
 * browser can reach.
 */
const guid = '[0-9a-fA-F-]{36}'

const allowed: Array<{ method: string, path: RegExp }> = [
  { method: 'GET', path: /^payout-batches$/ },
  { method: 'GET', path: /^payout-batches\/template$/ },
  { method: 'GET', path: new RegExp(`^payout-batches/${guid}$`) },
  { method: 'GET', path: new RegExp(`^payout-batches/${guid}/(status-history|ledger-summary|items|items/export)$`) },
  { method: 'GET', path: /^accounts$/ },
  { method: 'GET', path: new RegExp(`^accounts/${guid}$`) },
  { method: 'GET', path: /^ops\/summary$/ },
  { method: 'GET', path: /^me$/ },
  { method: 'POST', path: /^payout-batches\/upload$/ },
]

// Headers from the browser that the API should see. Everything else (cookies, any X-Api-Key or Authorization) is dropped.
const forwardedRequestHeaders = ['accept', 'content-type', 'content-length', 'idempotency-key', 'x-correlation-id']

export default defineEventHandler(async (event) => {
  const path = getRouterParam(event, 'path') ?? ''
  const method = event.method.toUpperCase()
  if (!allowed.some(rule => rule.method === method && rule.path.test(path))) {
    throw createError({ statusCode: 404, statusMessage: 'Not found' })
  }

  const signedIn = await getSignedInSession(event)
  if (!signedIn) {
    throw createError({ statusCode: 401, statusMessage: 'Not signed in' })
  }

  const config = useRuntimeConfig(event)
  const incoming = getRequestHeaders(event)
  const headers: Record<string, string> = {
    'Authorization': `Bearer ${signedIn.accessToken}`,
    'X-Forwarded-For': clientAddress(event),
  }
  for (const name of forwardedRequestHeaders) {
    const value = incoming[name]
    if (value) {
      headers[name] = value
    }
  }

  const query = getRequestURL(event).search
  const target = `${config.payrailApiBase.replace(/\/$/, '')}/api/v1/${path}${query}`
  // sendProxy (not proxyRequest) so only the headers above reach the API; proxyRequest would copy the browser's own.
  return sendProxy(event, target, {
    fetchOptions: {
      method,
      headers,
      body: method === 'GET' ? undefined : getRequestWebStream(event),
      duplex: 'half',
      redirect: 'manual',
    },
    // The API refused the token (user deactivated, token expired early): forget it so the app sends them to sign in.
    onResponse: async (_event, response) => {
      if (response.status === 401) {
        await signedIn.session.clear()
      }
    },
  })
})
