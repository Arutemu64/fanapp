<script setup lang="ts">
import { ArrowLeft, RotateCcwClock } from '@lucide/vue';
import { useQuery } from '@tanstack/vue-query';
import { useColorMode, useEventListener, useWindowScroll } from '@vueuse/core';
import { storeToRefs } from 'pinia';
import { computed, useTemplateRef, watch, watchEffect } from 'vue';
import { RouterLink, RouterView, useRoute, useRouter } from 'vue-router';
import { Toaster } from 'vue-sonner';

import { getDeployment } from '#lib/api/deployment.js';
import { validateFestivalDates } from '#lib/api/festivalDates.js';
import { getPublicConfigOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { m } from '#lib/paraglide/messages.js';
import { useEvents } from '#lib/services/events.js';
import { setEventTimeZone } from '#lib/services/eventZone.js';
import { provideInstall } from '#lib/services/install.js';
import { provideUpdates } from '#lib/services/updates.js';
import { useConnectionMonitor } from '#lib/services/useConnectionMonitor.js';
import { loginTarget, useSessionStore } from '#lib/stores/session.js';
import 'vue-sonner/style.css';

import { useTabMemoryStore } from '#lib/stores/tabMemory.js';
import { canManageSchedule } from '#lib/utils/permissions.js';

import AppNavigation from './components/AppNavigation.vue';
import ConnectionBanner from './components/ConnectionBanner.vue';
import NotificationBell from './notifications/NotificationBell.vue';
const { user, reachable } = storeToRefs(useSessionStore());
const { headerBack: back } = storeToRefs(useTabMemoryStore());
useConnectionMonitor();
provideInstall();
const updates = provideUpdates();
const announcement = useEvents();
const { data: config } = useQuery({
	...getPublicConfigOptions({ responseValidator: validateFestivalDates }),
	retry: false,
	retryOnMount: false
});
watchEffect(() => {
	setEventTimeZone(getDeployment(config.value)?.timezone);
});
function pageLink(event: MouseEvent) {
	const link = event.target instanceof Element ? event.target.closest('a') : null;
	if (!link || link.target || link.hasAttribute('download')) return;
	if (
		link.origin !== location.origin ||
		link.pathname === location.pathname ||
		link.pathname.startsWith('/api/')
	)
		return;
	return link;
}
function handleLink(event: MouseEvent) {
	if (!updates.available.value || event.defaultPrevented || event.button !== 0) return;
	if (event.metaKey || event.ctrlKey || event.altKey || event.shiftKey) return;
	const link = pageLink(event);
	if (!link) return;
	event.preventDefault();
	updates.apply(link.href);
}
useEventListener(document, 'click', handleLink, { capture: true });

const theme = useColorMode({ storageKey: 'fanfan-vue:theme' });
const route = useRoute();
const router = useRouter();
// A failed initial identity check leaves login mounted until connectivity returns.
watch(reachable, (ok) => {
	if (ok && route.name === 'login' && user.value)
		void router.replace(loginTarget(route.query.next));
});
const { y } = useWindowScroll();
const main = useTemplateRef<HTMLElement>('main');
watch(
	() => route.path,
	() => main.value?.focus({ preventScroll: true }),
	{ flush: 'post' }
);
const tabTitle = computed(() => {
	switch (route.name) {
		case 'home':
			return m.app_name();
		case 'schedule':
			return m.nav_schedule();
		case 'map':
			return m.nav_map();
		case 'voting':
			return m.nav_voting();
		case 'profile':
			return m.nav_profile();
		default:
			return null;
	}
});
</script>

<template>
	<a
		href="#main-content"
		class="sr-only focus:not-sr-only focus:fixed focus:top-2 focus:left-2 focus:z-50 focus:rounded-lg focus:bg-primary focus:p-3 focus:text-primary-foreground"
		>{{ m.skip_link_label() }}</a
	>
	<div class="flex min-h-dvh pr-[env(safe-area-inset-right)] pl-[env(safe-area-inset-left)]">
		<AppNavigation v-if="route.matched.length && route.name !== 'login'" />
		<div class="mx-auto w-full max-w-5xl min-w-0 md:px-6 lg:px-8">
			<header
				v-if="route.matched.length && route.name !== 'login'"
				class="sticky top-0 z-(--z-chrome) flex items-center justify-between gap-2 bg-background/80 px-4 py-2.5 pt-[calc(0.625rem+env(safe-area-inset-top))] backdrop-blur-md md:border-b md:px-0 reduced-transparency:bg-background"
				:class="{ 'border-transparent': !y }"
			>
				<div class="flex min-h-11 min-w-0 flex-1 items-center gap-1">
					<h1
						v-if="tabTitle"
						class="text-headline wrap-anywhere text-primary-600 dark:text-primary-200"
						:class="{ 'flex items-center gap-2': route.name === 'home' }"
					>
						<img
							v-if="route.name === 'home'"
							src="/icons/wordmark.svg"
							alt=""
							width="32"
							height="32"
							class="size-8 shrink-0 object-cover object-left"
						/>
						{{ tabTitle }}
					</h1>
					<RouterLink
						v-else-if="back"
						:to="back.to"
						:aria-label="back.label"
						class="-ml-2 grid size-11 place-items-center rounded-full hover:bg-accent"
						><ArrowLeft class="size-5" aria-hidden="true"
					/></RouterLink>
				</div>

				<div class="flex items-center gap-1">
					<RouterLink
						v-if="route.name === 'schedule' && canManageSchedule(user)"
						to="/schedule/changes"
						:aria-label="m.schedule_changes_title()"
						class="grid size-11 place-items-center rounded-full hover:bg-accent"
					>
						<RotateCcwClock class="size-5" aria-hidden="true" />
					</RouterLink>
					<NotificationBell v-if="user" v-show="route.name !== 'notifications'" :key="user.id" />
				</div>
			</header>
			<ConnectionBanner />
			<p class="sr-only" aria-live="polite">{{ announcement }}</p>
			<main
				id="main-content"
				ref="main"
				tabindex="-1"
				class="p-4 pb-[calc(var(--bottom-nav-clearance)+1rem)] outline-none md:px-0 md:pb-6"
			>
				<div
					v-if="
						(route.meta.protected || route.name === 'login') && user === undefined && !reachable
					"
					role="alert"
					class="form-stack items-center"
				>
					<p>{{ m.error_identity_check_failed() }}</p>
				</div>
				<RouterView v-else :key="user?.id" />
				<Toaster
					:container-aria-label="m.notifications_title()"
					:theme="theme === 'auto' ? 'system' : theme"
					position="top-center"
				/>
			</main>
		</div>
	</div>
</template>
