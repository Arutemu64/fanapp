<script setup lang="ts">
import { computed } from 'vue';

import type { GetVotingStatusResponse } from '#lib/api/generated/index.js';

import { m } from '#lib/paraglide/messages.js';
import { isVotingOpenNow } from '#lib/utils/votingStatus.js';
const { now, status } = defineProps<{ now: number; status: GetVotingStatusResponse | undefined }>();
const action = computed(() => {
	switch (status?.status) {
		case 'not_authenticated':
			return {
				to: '/login?next=/voting',
				label: m.common_login(),
				description: m.voting_card_login_and_ticket()
			};
		case 'no_ticket':
			return {
				to: '/profile/ticket',
				label: m.ticket_link_action(),
				description: m.voting_card_link_ticket()
			};
		default:
			return { to: '/voting', label: m.voting_action(), description: m.voting_card_ready() };
	}
});
</script>

<template>
	<section v-if="isVotingOpenNow(status, now)" class="panel space-y-3 p-4">
		<h2 class="text-section">{{ m.voting_open_title() }}</h2>
		<p>{{ action.description }}</p>
		<RouterLink :to="action.to" class="action">{{ action.label }}</RouterLink>
	</section>
</template>
