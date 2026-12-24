import type { CurrentUser, Permission } from '~/types/api'

/**
 * The signed-in person, shared across the app. The session itself lives in an httpOnly cookie on the web server;
 * this only holds who they are, to show their name and hide actions their roles don't allow.
 */
export function useAuth() {
  const user = useState<CurrentUser | null>('auth-user', () => null)
  const loaded = useState<boolean>('auth-loaded', () => false)

  async function refresh() {
    try {
      user.value = await useRequestFetch()<CurrentUser>('/api/auth/me')
    }
    catch {
      user.value = null
    }
    loaded.value = true
    return user.value
  }

  async function signIn(email: string, password: string) {
    user.value = await $fetch<CurrentUser>('/api/auth/login', { method: 'POST', body: { email, password } })
    loaded.value = true
  }

  async function signOut() {
    await $fetch('/api/auth/logout', { method: 'POST' })
    user.value = null
    await navigateTo('/login')
  }

  const can = (permission: Permission) => user.value?.permissions.includes(permission) ?? false

  return { user, loaded, refresh, signIn, signOut, can }
}
