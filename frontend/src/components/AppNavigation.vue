<script setup lang="ts">
import { Calendar, CircleUser, House, Map as MapIcon, Vote } from '@lucide/vue';
import { useCssVar, useElementSize } from '@vueuse/core';
import { computed, useTemplateRef, watchEffect } from 'vue';
import { RouterLink, useRoute } from 'vue-router';

import { m } from '#lib/paraglide/messages.js';
import { useUpdates } from '#lib/services/updates.js';
import { useTabMemoryStore } from '#lib/stores/tabMemory.js';
const { available } = useUpdates();
const { tabHref } = useTabMemoryStore();
const links = [
	{ to: '/', label: m.nav_home, icon: House },
	{ to: '/schedule', label: m.nav_schedule, icon: Calendar },
	{ to: '/map', label: m.nav_map, icon: MapIcon },
	{ to: '/voting', label: m.nav_voting, icon: Vote },
	{ to: '/profile', label: m.nav_profile, icon: CircleUser }
];
const route = useRoute();
const navItems = computed(() =>
	links.map((item) => ({
		...item,
		href: tabHref(item.to),
		current: route.meta.tab === item.to,
		showUpdate: available.value && item.to === '/profile'
	}))
);
function reselect(event: MouseEvent, path: string) {
	if (
		route.path !== path ||
		event.button !== 0 ||
		event.metaKey ||
		event.ctrlKey ||
		event.shiftKey ||
		event.altKey
	)
		return;
	window.scrollTo({ top: 0 });
}
const dock = useTemplateRef('dock');
const { height } = useElementSize(dock, undefined, { box: 'border-box' });
const navHeight = useCssVar('--bottom-nav-height');
watchEffect(() => {
	if (height.value) navHeight.value = `${height.value}px`;
});
</script>

<template>
	<nav
		data-bottom-nav
		:aria-label="m.nav_aria_label()"
		class="fixed inset-x-0 bottom-(--bottom-nav-gap) z-(--z-chrome) bottom-nav-insets select-none md:sticky md:top-4 md:mt-4 md:ml-2 md:w-30 md:shrink-0 md:self-start md:px-0"
	>
		<div
			ref="dock"
			class="mx-auto grid min-h-16 max-w-md grid-cols-[repeat(5,minmax(min(2.75rem,20%),auto))] rounded-full border bg-background/85 p-1 shadow-lg shadow-black/5 backdrop-blur-lg md:max-h-[calc(100dvh-2rem)] md:grid-cols-1 md:gap-1 md:overflow-auto md:rounded-2xl md:bg-card md:shadow-none reduced-transparency:bg-background"
		>
			<RouterLink
				v-for="item in navItems"
				:key="item.to"
				:to="item.href"
				:aria-label="item.showUpdate ? m.nav_profile() + m.nav_update_available() : undefined"
				:aria-current="route.path === item.to ? 'page' : item.current ? 'location' : undefined"
				class="flex min-h-11 min-w-0 flex-col items-center justify-center gap-0.5 rounded-full py-1 text-center text-nav-label wrap-anywhere md:min-h-15 md:rounded-lg"
				:class="
					item.current
						? 'bg-primary/12 px-1 font-semibold text-primary-800 dark:bg-primary/20 dark:text-primary-300'
						: 'font-medium text-muted-foreground hover:bg-accent'
				"
				@click="reselect($event, item.to)"
			>
				<span class="relative"
					><component :is="item.icon" aria-hidden="true" /><span
						v-if="item.showUpdate"
						class="absolute -top-0.5 -right-1.5 size-2.5 rounded-full bg-primary ring-2 ring-background"
						><span class="sr-only">{{ m.nav_update_available() }}</span></span
					></span
				>
				<span class="w-full hyphens-auto">{{ item.label() }}</span>
			</RouterLink>
		</div>
	</nav>
</template>
