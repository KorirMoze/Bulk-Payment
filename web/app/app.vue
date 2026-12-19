<template>
  <div class="flex min-h-screen flex-col">
    <NuxtRouteAnnouncer />
    <AppTopBar />
    <main class="mx-auto flex w-full max-w-[1360px] flex-1 flex-col gap-gutter-xl px-page-margin py-gutter-xl">
      <NuxtPage />
    </main>
  </div>
</template>
