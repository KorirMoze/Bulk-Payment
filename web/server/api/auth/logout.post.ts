export default defineEventHandler(async (event) => {
  const session = await usePayRailSession(event)
  await session.clear()
  return { signedOut: true }
})
