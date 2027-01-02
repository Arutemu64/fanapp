<script setup lang="ts">
import { Bell, CalendarHeart, ChevronRight, Download, Ticket, UserPlus } from '@lucide/vue';
import { computed } from 'vue';
import { RouterLink } from 'vue-router';

import { m } from '#lib/paraglide/messages.js';
import { useInstall } from '#lib/services/install.js';

import type { ReadyStepKey } from './readySteps';
const { steps, heading } = defineProps<{ steps: ReadyStepKey[]; heading: string }>();
const { install, pushRequiresInstall } = useInstall();
const choices = {
	account: {
		to: '/login',
		icon: UserPlus,
		title: m.ready_account_title,
		description: m.ready_account_description
	},
	ticket: {
		to: '/profile/ticket',
		icon: Ticket,
		title: m.ticket_link_action,
		description: m.ready_ticket_description
	},
	subscribe: {
		to: '/schedule',
		icon: CalendarHeart,
		title: m.ready_subscribe_title,
		description: m.ready_subscribe_description
	},
	notifications: {
		to: '/profile/notifications',
		icon: Bell,
		title: m.ready_notifications_title,
		description: m.ready_notifications_description
	},
	install: {
		to: null,
		icon: Download,
		title: m.install_title,
		description: () =>
			pushRequiresInstall.value ? m.install_description_ios() : m.install_description()
	}
};
const rows = computed(() => steps.map((key) => choices[key]));
</script>

<template>
	<section aria-labelledby="ready-title" class="space-y-3">
		<h2 id="ready-title" class="text-section">{{ heading }}</h2>
		<div class="panel divide-y">
			<component
				:is="row.to ? RouterLink : 'button'"
				v-for="row in rows"
				:key="row.to ?? 'install'"
				v-bind="row.to ? { to: row.to } : { type: 'button', onClick: install }"
				class="menu-row hover:bg-accent"
			>
				<component :is="row.icon" aria-hidden="true" class="shrink-0 text-primary" />
				<span class="min-w-0 flex-1 wrap-anywhere"
					><strong>{{ row.title() }}</strong
					><span class="hint block">{{ row.description() }}</span></span
				>
				<ChevronRight aria-hidden="true" class="shrink-0" />
			</component>
		</div>
	</section>
</template>
