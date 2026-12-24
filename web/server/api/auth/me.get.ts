/** Who is signed in, from the session. 401 when nobody is (or the token ran out). */
export default defineEventHandler(async (event) => {
  const signedIn = await getSignedInSession(event)
  if (!signedIn) {
    throw createError({ statusCode: 401, statusMessage: 'Not signed in' })
  }
  return signedIn.user
})
