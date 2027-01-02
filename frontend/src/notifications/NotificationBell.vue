<script setup lang="ts">
import { Bell } from '@lucide/vue';
import { useQuery } from '@tanstack/vue-query';
import { computed, watch } from 'vue';

import { countUnreadNotificationsOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { NOTIFICATION_BADGE_MAX } from '#lib/constants/notifications.js';
import { m } from '#lib/paraglide/messages.js';

const { data } = useQuery(countUnreadNotificationsOptions());
const count = computed(() => data.value?.count ?? 0);
watch(
	count,
	(value) => {
		if (value && 'setAppBadge' in navigator) void navigator.setAppBadge(value).catch(() => {});
		else if (!value && 'clearAppBadge' in navigator) void navigator.clearAppBadge().catch(() => {});
	},
	{ immediate: true }
);
</script>

<template>
	<RouterLink
		to="/notifications"
		class="relative grid size-11 place-items-center rounded-full hover:bg-accent"
		:aria-label="count ? m.bell_label_unread({ count }) : m.bell_label()"
	>
		<Bell aria-hidden="true" class="size-5" />
		<span
			v-if="count"
			aria-hidden="true"
			class="absolute top-0 right-0 min-w-4 rounded-full bg-primary px-1 text-center text-xs text-primary-foreground"
			>{{ count > NOTIFICATION_BADGE_MAX ? NOTIFICATION_BADGE_MAX + '+' : count }}</span
		>
	</RouterLink>
</template>
