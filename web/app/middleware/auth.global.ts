/** Every page except sign-in needs a signed-in person; others are sent to /login and brought back afterwards. */
export default defineNuxtRouteMiddleware(async (to) => {
  const { user, loaded, refresh } = useAuth()
  if (!loaded.value) {
    await refresh()
  }

  if (to.path === '/login') {
    return user.value ? navigateTo(typeof to.query.redirect === 'string' ? to.query.redirect : '/') : undefined
  }

  if (!user.value) {
    return navigateTo({ path: '/login', query: to.fullPath === '/' ? undefined : { redirect: to.fullPath } })
  }
})
