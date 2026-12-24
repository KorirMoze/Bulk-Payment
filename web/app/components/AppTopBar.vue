<script setup lang="ts">
const route = useRoute()
const { user, can, signOut } = useAuth()
</script>

<template>
  <header class="sticky top-0 z-20 border-b border-outline-variant bg-surface-container-lowest">
    <div class="mx-auto flex h-16 max-w-[1360px] items-center justify-between gap-gutter-lg px-page-margin">
      <div class="flex items-center gap-gutter-xl">
        <NuxtLink to="/" class="flex items-center gap-2.5 text-primary">
          <span class="flex h-8 w-8 items-center justify-center rounded-sm bg-primary font-headline text-label-lg font-bold text-on-primary">P</span>
          <span class="font-headline text-headline-md font-semibold tracking-tight">PayRail</span>
        </NuxtLink>
        <nav aria-label="Primary" class="flex items-center gap-1">
          <NuxtLink
            to="/"
            class="rounded-sm px-3 py-2 text-label-lg font-semibold"
            :class="route.path === '/' ? 'bg-surface-container-low text-primary' : 'text-on-surface-variant hover:bg-surface-container-low hover:text-primary'"
          >
            Overview
          </NuxtLink>
        </nav>
      </div>
      <div class="flex items-center gap-gutter-md">
        <NuxtLink
          v-if="can('CreateBatches')"
          to="/batches/new"
          class="rounded-sm bg-primary px-4 py-2.5 text-label-lg font-semibold text-on-primary transition-colors duration-100 hover:bg-primary-container"
        >
          Upload CSV
        </NuxtLink>
        <div v-if="user" class="flex items-center gap-gutter-sm border-l border-outline-variant pl-gutter-md">
          <div class="flex flex-col text-right">
            <span class="text-label-lg font-semibold text-primary">{{ user.name }}</span>
            <span class="text-label-sm text-on-surface-variant">{{ user.roles.join(' · ') }}</span>
          </div>
          <button
            type="button"
            class="rounded-sm px-3 py-2 text-label-lg font-semibold text-on-surface-variant hover:bg-surface-container-low hover:text-primary"
            @click="signOut"
          >
            Sign out
          </button>
        </div>
      </div>
    </div>
  </header>
</template>
