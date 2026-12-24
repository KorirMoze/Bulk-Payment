<script setup lang="ts">
useHead({ title: 'Sign in — PayRail' })

const route = useRoute()
const { signIn } = useAuth()

const email = ref('')
const password = ref('')
const busy = ref(false)
const problem = ref<string | null>(null)

/** Only same-site paths, so a crafted link can't send someone elsewhere after they sign in. */
const redirectTo = computed(() => {
  const target = route.query.redirect
  return typeof target === 'string' && target.startsWith('/') && !target.startsWith('//') ? target : '/'
})

async function submit() {
  if (busy.value) {
    return
  }
  busy.value = true
  problem.value = null
  try {
    await signIn(email.value, password.value)
    await navigateTo(redirectTo.value)
  }
  catch (error: unknown) {
    const statusMessage = (error as { data?: { statusMessage?: string }, statusMessage?: string })
    problem.value = statusMessage.data?.statusMessage ?? statusMessage.statusMessage ?? 'Sign-in failed.'
    password.value = ''
  }
  finally {
    busy.value = false
  }
}
</script>

<template>
  <section class="flex flex-1 items-center justify-center py-gutter-xl">
    <form
      class="flex w-full max-w-[400px] flex-col gap-gutter-md rounded-[6px] border border-outline-variant bg-surface-container-lowest p-gutter-lg"
      novalidate
      @submit.prevent="submit"
    >
      <div class="flex items-center gap-2.5 text-primary">
        <span class="flex h-8 w-8 items-center justify-center rounded-sm bg-primary font-headline text-label-lg font-bold text-on-primary">P</span>
        <span class="font-headline text-headline-md font-semibold tracking-tight">PayRail</span>
      </div>
      <h1 class="font-headline text-headline-lg font-semibold text-primary">
        Sign in
      </h1>

      <label class="flex flex-col gap-gutter-xs">
        <span class="text-label-lg font-semibold text-on-surface-variant">Email</span>
        <input
          v-model="email"
          type="email"
          autocomplete="username"
          required
          class="rounded-sm border border-outline-variant bg-surface-container-lowest px-3 py-2 text-body-md text-primary"
        >
      </label>
      <label class="flex flex-col gap-gutter-xs">
        <span class="text-label-lg font-semibold text-on-surface-variant">Password</span>
        <input
          v-model="password"
          type="password"
          autocomplete="current-password"
          required
          class="rounded-sm border border-outline-variant bg-surface-container-lowest px-3 py-2 text-body-md text-primary"
        >
      </label>

      <p v-if="problem" role="alert" class="rounded-sm bg-error-container px-3 py-2 text-body-sm text-on-error-container">
        {{ problem }}
      </p>

      <button
        type="submit"
        :disabled="busy || !email || !password"
        class="rounded-sm bg-primary px-4 py-2.5 text-label-lg font-semibold text-on-primary transition-colors duration-100 hover:bg-primary-container disabled:cursor-not-allowed disabled:opacity-60"
      >
        {{ busy ? 'Signing in…' : 'Sign in' }}
      </button>
    </form>
  </section>
</template>
